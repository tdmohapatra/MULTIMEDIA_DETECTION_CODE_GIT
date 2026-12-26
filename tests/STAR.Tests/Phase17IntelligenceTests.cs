using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ImgToText.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using STAR.AI.Safety;
using STAR.Domain.Geometry;
using STAR.Domain.Vision;
using STAR.Infrastructure.Caching;
using STAR.Infrastructure.Security;
using STAR.Infrastructure.Storage;
using STAR_MUTIMEDIA.Controllers;
using STAR_MUTIMEDIA.Services;
using STAR_MUTIMEDIA.Services.Observability;
using Xunit;

namespace STAR.Tests;

[Collection("CwdSequential")]
public class Phase17IntelligenceTests
{
    [Fact]
    public void SafetyZoneEvaluator_UsesBottomCenterPersonAnchor_ConsecutiveConfirmation_AndDwell()
    {
        var evaluator = new SafetyZoneEvaluator(TimeSpan.FromSeconds(1));
        var zone = new DetectionZone(Guid.NewGuid(), "DockA", "Restricted", new[] { (0.0, 100.0), (200.0, 100.0), (200.0, 200.0), (0.0, 200.0) }, true);
        // Box center is y=80 (outside zone), but bottom-center is (100, 120) (inside zone).
        var person = new DetectedEntity("Human", "person", 0.85, new Box2D(80, 40, 40, 80), "yolo", 12);
        var cfg = new ZoneRuleConfig(MinConfidence: 0.65, ConfirmationFrames: 3, CooldownSeconds: 1, DwellThresholdSeconds: 10);

        var t0 = DateTime.UtcNow;
        Assert.Empty(evaluator.Evaluate(new[] { zone }, new[] { person }, nowUtc: t0, config: cfg));
        Assert.Empty(evaluator.Evaluate(new[] { zone }, new[] { person }, nowUtc: t0.AddSeconds(1), config: cfg));

        var third = evaluator.Evaluate(new[] { zone }, new[] { person }, nowUtc: t0.AddSeconds(2), config: cfg);
        Assert.Single(third);
        Assert.Equal("zone_entry", third[0].EventType);

        var dwell = evaluator.Evaluate(new[] { zone }, new[] { person }, nowUtc: t0.AddSeconds(12), config: cfg);
        Assert.Single(dwell);
        Assert.Equal("extended_dwell", dwell[0].EventType);
        Assert.True(dwell[0].DwellSeconds >= 12.0);
    }

    [Fact]
    public void PlatformRuntimeStore_DeduplicatesOngoingIncidents_AndSupportsLifecycle()
    {
        var store = new PlatformRuntimeStore();
        var zoneId = Guid.NewGuid();
        var candidate = new ZoneAlertCandidate(zoneId, "Gate1", "person", 42, 0.88, "Restricted", "Critical", true, "zone_entry", 2.0);

        var first = store.UpsertIncident(candidate);
        var second = store.UpsertIncident(candidate with { DwellSeconds = 16.5 });

        Assert.Equal(first.Id, second.Id);
        Assert.Single(store.Incidents);
        Assert.Equal(16.5, second.DwellSeconds);

        Assert.True(store.AcknowledgeIncident(first.Id, "op@example.com"));
        Assert.Equal(IncidentStatus.Acknowledged, store.Incidents[first.Id].Status);

        Assert.True(store.ResolveIncident(first.Id, "Verified delivery"));
        Assert.Equal(IncidentStatus.Resolved, store.Incidents[first.Id].Status);
    }

    [Fact]
    public async Task PlatformV2Controller_ServesEventCenter_Copilot_AndReports()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "TDM_MULTIMEDIA DOTNET CORE", "ImgToText")))
            dir = dir.Parent;
        var apiRoot = Path.Combine(dir!.FullName, "TDM_MULTIMEDIA DOTNET CORE", "ImgToText");
        var tessPath = Path.Combine(apiRoot, "Uploads", "tessdata");

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Security:RequireAuth"] = "false" }).Build();
        var store = new PlatformRuntimeStore();
        var incident = store.UpsertIncident(new ZoneAlertCandidate(Guid.NewGuid(), "RestrictedBay", "person", 9, 0.91, "Restricted", "Critical"));

        using var pool = new TesseractEnginePool(tessPath, 1);
        using var ocr = new ImageTextService(tessPath, pool);
        using var logs = new ApplicationLoggingService(NullLogger<ApplicationLoggingService>.Instance);
        var mem = new MemoryMonitoringService();
        var cache = new MemoryCacheService(new MemoryCache(new MemoryCacheOptions()), Options.Create(new CacheOptions()));
        var storage = new LocalFileStorageService(Path.Combine(Path.GetTempPath(), $"star-p17-{Guid.NewGuid():N}"));
        var auth = new AuthTokenService("unit-test-signing-key-at-least-32-chars-long!", 60);
        using var detection = new RealTimeDetectionService(tessPath, "ort-cpu", null, store);

        var controller = new PlatformV2Controller(store, detection, ocr, storage, cache, mem, logs, auth, config, pool);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        Assert.IsType<OkObjectResult>(controller.ListIncidents(status: "Open"));
        Assert.IsType<OkObjectResult>(await controller.AcknowledgeIncident(incident.Id, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await controller.ResolveIncident(incident.Id, new ResolveIncidentRequest("Cleared"), CancellationToken.None));
        Assert.IsType<OkObjectResult>(controller.AskCopilot(new CopilotAskRequest("What cameras are registered?")));
        Assert.IsType<FileContentResult>(controller.ExportOperationsReport("csv"));
    }
}
