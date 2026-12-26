using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using STAR_MUTIMEDIA.Services;
using Xunit;

namespace STAR.Tests;

public class Phase16HardeningTests : IClassFixture<SqlServerTestDatabaseFixture>
{
    private readonly SqlServerTestDatabaseFixture _fixture;

    public Phase16HardeningTests(SqlServerTestDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task PlatformPersistenceBridge_RoundTripsCamerasZonesDocsAndBenchmarks()
    {
        var factory = _fixture.CreateFactory();
        var bridge = new PlatformPersistenceBridge(factory);
        Assert.True(bridge.IsEnabled);

        // Cameras
        var camId = Guid.NewGuid();
        var cam = new CameraRecord(camId, "Bridge Cam", "Webcam", false, DateTime.UtcNow);
        await bridge.SaveCameraAsync(cam, CancellationToken.None);
        Assert.True(await bridge.SetCameraRecordingAsync(camId, true, CancellationToken.None));
        var cams = await bridge.GetCamerasAsync(CancellationToken.None);
        Assert.NotNull(cams);
        Assert.Contains(cams!, c => c.Id == camId && c.RecordingEnabled);

        // Zones
        var zoneId = Guid.NewGuid();
        await bridge.SaveZoneAsync(new SafetyZoneRecord(
            zoneId,
            camId,
            "Bridge Zone",
            "Restricted",
            new List<ZonePointDto> { new(0, 0), new(100, 0), new(100, 100) },
            true), CancellationToken.None);
        await bridge.ToggleZoneAsync(zoneId, false, CancellationToken.None);
        var zones = await bridge.GetZonesAsync(CancellationToken.None);
        Assert.Contains(zones!, z => z.Id == zoneId && !z.IsEnabled);
        await bridge.DeleteZoneAsync(zoneId, CancellationToken.None);
        var zonesAfter = await bridge.GetZonesAsync(CancellationToken.None);
        Assert.DoesNotContain(zonesAfter!, z => z.Id == zoneId);

        // Vision sessions
        await bridge.SaveVisionSessionAsync(
            new VisionSessionSummaryRecord($"bridge-sess-{Guid.NewGuid():N}", "Image", 1, new() { ["person"] = 1 }, 42.5, DateTime.UtcNow, DateTime.UtcNow),
            CancellationToken.None);

        // Document jobs + OCR text update
        var docId = Guid.NewGuid();
        var doc = new DocumentJobRecord(docId, "invoice.png", "Completed", "Invoice", 91.2, "TOTAL $50", new(), DateTime.UtcNow, 120.5);
        await bridge.SaveDocumentJobAsync(doc, "image/png", 1024, "documents/invoice.png", "abc", "balanced", CancellationToken.None);
        await bridge.UpdateDocumentTextAsync(doc with { ExtractedText = "TOTAL $75" }, CancellationToken.None);
        var docs = await bridge.GetDocumentJobsAsync("invoice", CancellationToken.None);
        Assert.Contains(docs!, d => d.Id == docId && d.ExtractedText == "TOTAL $75");

        // Custom model + benchmark
        var modelKey = $"custom-{Guid.NewGuid():N}"[..16];
        await bridge.SaveCustomModelAsync(
            new RegisteredModelRecord(modelKey, "1.0.0", "ObjectDetection", "ONNX", "ort-cpu", "[1,3,640,640]", "custom.onnx", true),
            CancellationToken.None);
        var benchId = Guid.NewGuid();
        await bridge.SaveBenchmarkAsync(
            new BenchmarkRecord(benchId, modelKey, "ort-cpu", 640, 10, 80, 79, 95, 99, 12.5, DateTime.UtcNow),
            CancellationToken.None);
        var benches = await bridge.GetBenchmarksAsync(CancellationToken.None);
        Assert.Contains(benches!, b => b.Id == benchId && b.ModelKey == modelKey);
    }

    [Fact]
    public async Task RequireAuthMiddleware_ProtectsLegacyRoutes_AllowsHealthAndLogin()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Security:RequireAuth"] = "true",
                    ["Security:EnableHttpsRedirection"] = "false",
                    ["Security:JwtSigningKey"] = "integration-test-signing-key-at-least-32-chars!",
                    ["Database:Enabled"] = "false",
                    ["Session:UseRedis"] = "false"
                });
            });
        });

        using var client = factory.CreateClient();
        // Public liveness remains accessible.
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/api/system/health")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/api/detection/health")).StatusCode);
        // Legacy protected endpoints return 401 without Bearer token.
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/api/system/memory")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v2/vision/cameras")).StatusCode);
    }
}
