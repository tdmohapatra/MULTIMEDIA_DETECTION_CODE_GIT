using System.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using System.Text.Json;
using STAR.Application.Abstractions;

namespace STAR.Infrastructure.Caching;

public sealed class CacheOptions
{
    public const string SectionName = "Cache";

    public bool UseRedis { get; set; } = false;
    public string ConnectionString { get; set; } = string.Empty;
    public string InstanceName { get; set; } = "STAR:";
    public int DefaultTtlSeconds { get; set; } = 300;
    public int ConnectTimeoutMs { get; set; } = 1000;
    public int OperationTimeoutMs { get; set; } = 500;
    public int CircuitFailureThreshold { get; set; } = 3;
    public int CircuitBreakSeconds { get; set; } = 30;
}

public sealed class MemoryCacheService : ICacheService
{
    private readonly IMemoryCache _cache;
    private readonly TimeSpan _defaultTtl;
    private long _hits;
    private long _misses;
    private long _sets;
    private long _removes;
    private double _lastLatencyMs;

    public MemoryCacheService(IMemoryCache cache, IOptions<CacheOptions> options)
    {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        var ttlSeconds = Math.Max(1, options?.Value?.DefaultTtlSeconds ?? 300);
        _defaultTtl = TimeSpan.FromSeconds(ttlSeconds);
    }

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (_cache.TryGetValue(key, out T? value))
        {
            Interlocked.Increment(ref _hits);
            Volatile.Write(ref _lastLatencyMs, sw.Elapsed.TotalMilliseconds);
            return Task.FromResult(value);
        }

        Interlocked.Increment(ref _misses);
        Volatile.Write(ref _lastLatencyMs, sw.Elapsed.TotalMilliseconds);
        return Task.FromResult<T?>(default);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        _cache.Set(key, value, ttl ?? _defaultTtl);
        Interlocked.Increment(ref _sets);
        Volatile.Write(ref _lastLatencyMs, sw.Elapsed.TotalMilliseconds);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        _cache.Remove(key);
        Interlocked.Increment(ref _removes);
        Volatile.Write(ref _lastLatencyMs, sw.Elapsed.TotalMilliseconds);
        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
    {
        return Task.FromResult(_cache.TryGetValue(key, out _));
    }

    public async Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(key, out T? existing) && existing is not null)
        {
            Interlocked.Increment(ref _hits);
            return existing;
        }

        Interlocked.Increment(ref _misses);
        var created = await factory(ct).ConfigureAwait(false);
        await SetAsync(key, created, ttl, ct).ConfigureAwait(false);
        return created;
    }

    public CacheMetrics GetMetrics() => new(
        Provider: "memory",
        Hits: Interlocked.Read(ref _hits),
        Misses: Interlocked.Read(ref _misses),
        Sets: Interlocked.Read(ref _sets),
        Removes: Interlocked.Read(ref _removes),
        Fallbacks: 0,
        Errors: 0,
        CircuitOpen: false,
        LastLatencyMs: Volatile.Read(ref _lastLatencyMs));
}

/// <summary>
/// Redis-backed distributed cache with connection reuse, TTL, timeouts, circuit breaker,
/// and automatic fallback to MemoryCacheService so Redis outages never block API/inference.
/// </summary>
public sealed class ResilientRedisCacheService : ICacheService, IDisposable
{
    private readonly MemoryCacheService _fallback;
    private readonly CacheOptions _options;
    private readonly ILogger<ResilientRedisCacheService> _logger;
    private readonly Lazy<IConnectionMultiplexer?> _mux;
    private readonly TimeSpan _defaultTtl;

    private long _hits;
    private long _misses;
    private long _sets;
    private long _removes;
    private long _fallbacks;
    private long _errors;
    private int _consecutiveFailures;
    private long _circuitOpenUntilTicks;
    private double _lastLatencyMs;

    public ResilientRedisCacheService(
        MemoryCacheService fallback,
        IOptions<CacheOptions> options,
        ILogger<ResilientRedisCacheService> logger)
    {
        _fallback = fallback ?? throw new ArgumentNullException(nameof(fallback));
        _options = options?.Value ?? new CacheOptions();
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _defaultTtl = TimeSpan.FromSeconds(Math.Max(1, _options.DefaultTtlSeconds));
        _mux = new Lazy<IConnectionMultiplexer?>(Connect, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    private string FullKey(string key) => $"{_options.InstanceName}{key}";

    private bool IsCircuitOpen()
    {
        var openUntil = Interlocked.Read(ref _circuitOpenUntilTicks);
        if (openUntil == 0) return false;
        if (Stopwatch.GetTimestamp() < openUntil) return true;
        Interlocked.Exchange(ref _circuitOpenUntilTicks, 0);
        return false;
    }

    private void RecordSuccess()
    {
        Interlocked.Exchange(ref _consecutiveFailures, 0);
        Interlocked.Exchange(ref _circuitOpenUntilTicks, 0);
    }

    private void RecordFailure(Exception? ex)
    {
        Interlocked.Increment(ref _errors);
        var failures = Interlocked.Increment(ref _consecutiveFailures);
        if (failures >= Math.Max(1, _options.CircuitFailureThreshold))
        {
            var breakTicks = (long)(Math.Max(1, _options.CircuitBreakSeconds) * Stopwatch.Frequency);
            Interlocked.Exchange(ref _circuitOpenUntilTicks, Stopwatch.GetTimestamp() + breakTicks);
            _logger.LogWarning(ex, "Redis circuit breaker OPEN for {Seconds}s after {Failures} consecutive failures.",
                _options.CircuitBreakSeconds, failures);
        }
    }

    private IConnectionMultiplexer? Connect()
    {
        if (string.IsNullOrWhiteSpace(_options.ConnectionString))
            return null;

        try
        {
            var cfg = ConfigurationOptions.Parse(_options.ConnectionString);
            cfg.AbortOnConnectFail = false;
            cfg.ConnectTimeout = Math.Max(200, _options.ConnectTimeoutMs);
            cfg.SyncTimeout = Math.Max(200, _options.OperationTimeoutMs);
            cfg.AsyncTimeout = Math.Max(200, _options.OperationTimeoutMs);
            return ConnectionMultiplexer.Connect(cfg);
        }
        catch (Exception ex)
        {
            RecordFailure(ex);
            return null;
        }
    }

    private IDatabase? TryGetDatabase()
    {
        if (IsCircuitOpen()) return null;
        var mux = _mux.Value;
        if (mux == null || !mux.IsConnected)
        {
            RecordFailure(null);
            return null;
        }
        return mux.GetDatabase();
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var db = TryGetDatabase();
        if (db == null)
        {
            Interlocked.Increment(ref _fallbacks);
            return await _fallback.GetAsync<T>(key, ct).ConfigureAwait(false);
        }

        try
        {
            var raw = await db.StringGetAsync(FullKey(key)).ConfigureAwait(false);
            RecordSuccess();
            Volatile.Write(ref _lastLatencyMs, sw.Elapsed.TotalMilliseconds);
            if (!raw.HasValue)
            {
                Interlocked.Increment(ref _misses);
                return default;
            }

            Interlocked.Increment(ref _hits);
            return JsonSerializer.Deserialize<T>(raw.ToString());
        }
        catch (Exception ex)
        {
            RecordFailure(ex);
            Interlocked.Increment(ref _fallbacks);
            Volatile.Write(ref _lastLatencyMs, sw.Elapsed.TotalMilliseconds);
            return await _fallback.GetAsync<T>(key, ct).ConfigureAwait(false);
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        var effectiveTtl = ttl ?? _defaultTtl;
        await _fallback.SetAsync(key, value, effectiveTtl, ct).ConfigureAwait(false);

        var sw = Stopwatch.StartNew();
        var db = TryGetDatabase();
        if (db == null)
        {
            Interlocked.Increment(ref _fallbacks);
            return;
        }

        try
        {
            var json = JsonSerializer.Serialize(value);
            await db.StringSetAsync(FullKey(key), json, effectiveTtl).ConfigureAwait(false);
            RecordSuccess();
            Interlocked.Increment(ref _sets);
            Volatile.Write(ref _lastLatencyMs, sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex)
        {
            RecordFailure(ex);
            Interlocked.Increment(ref _fallbacks);
            Volatile.Write(ref _lastLatencyMs, sw.Elapsed.TotalMilliseconds);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
    {
        await _fallback.RemoveAsync(key, ct).ConfigureAwait(false);
        var db = TryGetDatabase();
        if (db == null)
        {
            Interlocked.Increment(ref _fallbacks);
            return;
        }

        try
        {
            await db.KeyDeleteAsync(FullKey(key)).ConfigureAwait(false);
            RecordSuccess();
            Interlocked.Increment(ref _removes);
        }
        catch (Exception ex)
        {
            RecordFailure(ex);
            Interlocked.Increment(ref _fallbacks);
        }
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken ct = default)
    {
        var db = TryGetDatabase();
        if (db == null)
        {
            Interlocked.Increment(ref _fallbacks);
            return await _fallback.ExistsAsync(key, ct).ConfigureAwait(false);
        }

        try
        {
            var exists = await db.KeyExistsAsync(FullKey(key)).ConfigureAwait(false);
            RecordSuccess();
            return exists;
        }
        catch (Exception ex)
        {
            RecordFailure(ex);
            Interlocked.Increment(ref _fallbacks);
            return await _fallback.ExistsAsync(key, ct).ConfigureAwait(false);
        }
    }

    public async Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        var cached = await GetAsync<T>(key, ct).ConfigureAwait(false);
        if (cached is not null)
            return cached;

        var created = await factory(ct).ConfigureAwait(false);
        await SetAsync(key, created, ttl, ct).ConfigureAwait(false);
        return created;
    }

    public CacheMetrics GetMetrics() => new(
        Provider: IsCircuitOpen() ? "redis-circuit-open(memory)" : "redis",
        Hits: Interlocked.Read(ref _hits),
        Misses: Interlocked.Read(ref _misses),
        Sets: Interlocked.Read(ref _sets),
        Removes: Interlocked.Read(ref _removes),
        Fallbacks: Interlocked.Read(ref _fallbacks),
        Errors: Interlocked.Read(ref _errors),
        CircuitOpen: IsCircuitOpen(),
        LastLatencyMs: Volatile.Read(ref _lastLatencyMs));

    public void Dispose()
    {
        if (_mux.IsValueCreated)
        {
            _mux.Value?.Dispose();
        }
    }
}
