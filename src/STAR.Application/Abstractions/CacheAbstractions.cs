namespace STAR.Application.Abstractions;

public sealed record CacheMetrics(
    string Provider,
    long Hits,
    long Misses,
    long Sets,
    long Removes,
    long Fallbacks,
    long Errors,
    bool CircuitOpen,
    double LastLatencyMs)
{
    public double HitRate => (Hits + Misses) == 0 ? 0.0 : (double)Hits / (Hits + Misses);
}

public interface ICacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);
    Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default);
    Task RemoveAsync(string key, CancellationToken ct = default);
    Task<bool> ExistsAsync(string key, CancellationToken ct = default);
    Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan? ttl = null, CancellationToken ct = default);
    CacheMetrics GetMetrics();
}
