using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using STAR_MUTIMEDIA.Models.Observability;

namespace STAR_MUTIMEDIA.Services.Observability
{
    public class ApplicationLoggingService : IApplicationLoggingService, IDisposable
    {
        private const int MaxInMemoryEntries = 2000;
        private const int DiskChannelCapacity = 4096;
        private readonly ConcurrentQueue<ApplicationLogEntry> _entries = new();
        private readonly Channel<string> _diskQueue;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _writerTask;
        private readonly string _logDirectory;
        private readonly ILogger<ApplicationLoggingService> _logger;
        private long _droppedDiskLines;
        private bool _disposed;

        public ApplicationLoggingService(ILogger<ApplicationLoggingService> logger)
        {
            _logger = logger;
            _logDirectory = Path.Combine(Directory.GetCurrentDirectory(), "logs", "observability");
            Directory.CreateDirectory(_logDirectory);
            _diskQueue = Channel.CreateBounded<string>(new BoundedChannelOptions(DiskChannelCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });
            _writerTask = Task.Run(FlushLoopAsync);
        }

        public long DroppedDiskLines => Interlocked.Read(ref _droppedDiskLines);

        public void LogEvent(string category, string message, LogLevel level = LogLevel.Information, Dictionary<string, object>? metadata = null)
        {
            var entry = new ApplicationLogEntry
            {
                TimestampUtc = DateTime.UtcNow,
                Category = category ?? "General",
                Message = message ?? string.Empty,
                Level = level.ToString(),
                Metadata = metadata ?? new Dictionary<string, object>()
            };

            _entries.Enqueue(entry);
            while (_entries.Count > MaxInMemoryEntries && _entries.TryDequeue(out _))
            {
                // keep bounded memory
            }

            _logger.Log(level, "[{Category}] {Message}", entry.Category, entry.Message);

            // Non-blocking enqueue to background disk writer (never blocks request thread).
            try
            {
                var line = JsonSerializer.Serialize(entry);
                if (!_diskQueue.Writer.TryWrite(line))
                {
                    Interlocked.Increment(ref _droppedDiskLines);
                }
            }
            catch
            {
                Interlocked.Increment(ref _droppedDiskLines);
            }
        }

        public IReadOnlyList<ApplicationLogEntry> GetRecent(int count = 100)
        {
            if (count <= 0) count = 1;
            return _entries.Reverse().Take(count).ToList();
        }

        private async Task FlushLoopAsync()
        {
            var batch = new List<string>(64);
            try
            {
                while (await _diskQueue.Reader.WaitToReadAsync(_cts.Token).ConfigureAwait(false))
                {
                    while (batch.Count < 64 && _diskQueue.Reader.TryRead(out var line))
                    {
                        batch.Add(line);
                    }
                    if (batch.Count == 0) continue;

                    try
                    {
                        var path = Path.Combine(_logDirectory, $"app-events-{DateTime.UtcNow:yyyyMMdd}.jsonl");
                        var sb = new StringBuilder(batch.Count * 180);
                        foreach (var l in batch) sb.AppendLine(l);
                        await File.AppendAllTextAsync(path, sb.ToString()).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to persist observability log batch.");
                    }
                    finally
                    {
                        batch.Clear();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Drain remaining buffered lines briefly on shutdown.
            }
            finally
            {
                var remaining = new List<string>();
                while (_diskQueue.Reader.TryRead(out var line)) remaining.Add(line);
                if (remaining.Count > 0)
                {
                    try
                    {
                        var path = Path.Combine(_logDirectory, $"app-events-{DateTime.UtcNow:yyyyMMdd}.jsonl");
                        await File.AppendAllLinesAsync(path, remaining).ConfigureAwait(false);
                    }
                    catch { }
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _diskQueue.Writer.TryComplete();
            _cts.Cancel();
            try { _writerTask.Wait(TimeSpan.FromSeconds(2)); } catch { }
            _cts.Dispose();
        }
    }
}
