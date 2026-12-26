using System;
using System.Collections.Concurrent;
using System.IO;
using Tesseract;

namespace ImgToText.Services
{
    /// <summary>
    /// Thread-safe bounded pool of native TesseractEngine instances keyed by language and engine mode.
    /// Avoids reloading traineddata (~100 ms+ native init) on every OCR call while keeping memory bounded.
    /// </summary>
    public sealed class TesseractEnginePool : IDisposable
    {
        private readonly string _tessDataPath;
        private readonly int _maxPerKey;
        private readonly ConcurrentDictionary<(string Language, EngineMode Mode), ConcurrentBag<TesseractEngine>> _pools = new();
        private long _createdCount;
        private long _rentCount;
        private bool _disposed;

        public TesseractEnginePool(string tessDataPath, int maxPerKey = 4)
        {
            _tessDataPath = tessDataPath ?? throw new ArgumentNullException(nameof(tessDataPath));
            _maxPerKey = Math.Max(1, maxPerKey);
            Environment.SetEnvironmentVariable("TESSDATA_PREFIX", _tessDataPath);
        }

        public long CreatedCount => Interlocked.Read(ref _createdCount);
        public long RentCount => Interlocked.Read(ref _rentCount);

        public PooledEngine Lease(string language = "eng", EngineMode mode = EngineMode.Default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var key = (language, mode);
            var bag = _pools.GetOrAdd(key, _ => new ConcurrentBag<TesseractEngine>());
            Interlocked.Increment(ref _rentCount);

            if (bag.TryTake(out var engine))
            {
                return new PooledEngine(this, key, engine);
            }

            if (!Directory.Exists(_tessDataPath))
                throw new DirectoryNotFoundException($"Tessdata directory not found: {_tessDataPath}");

            var created = new TesseractEngine(_tessDataPath, language, mode);
            Interlocked.Increment(ref _createdCount);
            return new PooledEngine(this, key, created);
        }

        private void Return((string Language, EngineMode Mode) key, TesseractEngine engine)
        {
            if (_disposed)
            {
                engine.Dispose();
                return;
            }

            var bag = _pools.GetOrAdd(key, _ => new ConcurrentBag<TesseractEngine>());
            if (bag.Count < _maxPerKey)
            {
                // Reset mutable variables back to safe defaults before reuse.
                try
                {
                    engine.SetVariable("tessedit_char_whitelist", string.Empty);
                    engine.SetVariable("preserve_interword_spaces", "0");
                    engine.SetVariable("textord_heavy_nr", "0");
                }
                catch { }
                bag.Add(engine);
            }
            else
            {
                engine.Dispose();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var bag in _pools.Values)
            {
                while (bag.TryTake(out var engine))
                {
                    try { engine.Dispose(); } catch { }
                }
            }
        }

        public readonly struct PooledEngine : IDisposable
        {
            private readonly TesseractEnginePool _pool;
            private readonly (string Language, EngineMode Mode) _key;
            public TesseractEngine Engine { get; }

            internal PooledEngine(TesseractEnginePool pool, (string Language, EngineMode Mode) key, TesseractEngine engine)
            {
                _pool = pool;
                _key = key;
                Engine = engine;
            }

            public void Dispose() => _pool.Return(_key, Engine);
        }
    }
}
