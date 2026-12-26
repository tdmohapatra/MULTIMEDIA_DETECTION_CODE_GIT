using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using STAR.Infrastructure.Caching;
using Xunit;

namespace STAR.Tests;

public class Phase4CacheTests
{
    [Fact]
    public async Task MemoryCacheService_TracksHitsMissesTtlAndInvalidation()
    {
        using var mc = new MemoryCache(new MemoryCacheOptions());
        var svc = new MemoryCacheService(mc, Options.Create(new CacheOptions { DefaultTtlSeconds = 60 }));

        Assert.Null(await svc.GetAsync<string>("missing"));
        await svc.SetAsync("k1", "value1");
        Assert.Equal("value1", await svc.GetAsync<string>("k1"));
        Assert.True(await svc.ExistsAsync("k1"));

        var created = await svc.GetOrCreateAsync("k2", _ => Task.FromResult(42));
        Assert.Equal(42, created);
        Assert.Equal(42, await svc.GetOrCreateAsync("k2", _ => Task.FromResult(99)));

        await svc.RemoveAsync("k1");
        Assert.False(await svc.ExistsAsync("k1"));

        await svc.SetAsync("exp", "soon", TimeSpan.FromMilliseconds(40));
        await Task.Delay(80);
        Assert.Null(await svc.GetAsync<string>("exp"));

        var m = svc.GetMetrics();
        Assert.Equal("memory", m.Provider);
        Assert.True(m.Hits >= 2);
        Assert.True(m.Misses >= 3);
        Assert.True(m.Sets >= 3);
        Assert.Equal(1, m.Removes);
        Assert.InRange(m.HitRate, 0.0, 1.0);
    }

    [Fact]
    public async Task ResilientRedisCacheService_FallsBackToMemory_AndOpensCircuitBreaker()
    {
        using var mc = new MemoryCache(new MemoryCacheOptions());
        var opts = Options.Create(new CacheOptions
        {
            UseRedis = true,
            ConnectionString = "127.0.0.1:6398",
            ConnectTimeoutMs = 250,
            OperationTimeoutMs = 250,
            CircuitFailureThreshold = 2,
            CircuitBreakSeconds = 30
        });
        var fallback = new MemoryCacheService(mc, opts);
        using var redis = new ResilientRedisCacheService(fallback, opts, NullLogger<ResilientRedisCacheService>.Instance);

        await redis.SetAsync("cfg:theme", "dark");
        Assert.Equal("dark", await redis.GetAsync<string>("cfg:theme"));
        Assert.Equal("dark", await redis.GetAsync<string>("cfg:theme"));

        var m = redis.GetMetrics();
        Assert.True(m.CircuitOpen);
        Assert.True(m.Fallbacks >= 2);
        Assert.True(m.Errors >= 2);
        Assert.Contains("circuit-open", m.Provider);
    }
}
