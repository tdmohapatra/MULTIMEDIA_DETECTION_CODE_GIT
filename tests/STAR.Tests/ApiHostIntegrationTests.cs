using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace STAR.Tests;

public class ApiHostIntegrationTests
{
    private static WebApplicationFactory<Program> CreateFactory(string environment, Dictionary<string, string?>? overrides = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            if (overrides != null)
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(overrides);
                });
            }
        });
    }

    [Fact]
    public async Task Production_ExcludesTestController_AndFallsBackWhenRedisUnreachable()
    {
        await using var factory = CreateFactory("Production", new Dictionary<string, string?>
        {
            ["Session:UseRedis"] = "true",
            ["ConnectionStrings:Redis"] = "127.0.0.1:6399,abortConnect=false",
            ["Security:EnableHttpsRedirection"] = "false"
        });

        using var client = factory.CreateClient();

        var sw = Stopwatch.StartNew();
        var health = await client.GetAsync("/api/detection/health");
        sw.Stop();

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.True(sw.ElapsedMilliseconds < 2500, $"Expected fast InMemory fallback, got {sw.ElapsedMilliseconds}ms");

        var testCtrl = await client.GetAsync("/api/DetectionController_test/stats/abc");
        Assert.Equal(HttpStatusCode.NotFound, testCtrl.StatusCode);
    }

    [Fact]
    public async Task Development_MemoryEndpoint_LatestMatchesRecentNewest()
    {
        await using var factory = CreateFactory("Development");
        using var client = factory.CreateClient();

        var capture = await client.PostAsync("/api/system/memory/capture", null);
        Assert.Equal(HttpStatusCode.OK, capture.StatusCode);

        var payload = await client.GetFromJsonAsync<JsonElement>("/api/system/memory?count=5");
        var latestSource = payload.GetProperty("latest").GetProperty("source").GetString();
        var recentFirstSource = payload.GetProperty("recent")[0].GetProperty("source").GetString();

        Assert.Equal("manual", latestSource);
        Assert.Equal(recentFirstSource, latestSource);
    }
}
