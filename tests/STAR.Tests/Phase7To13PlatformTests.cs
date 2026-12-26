using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ImgToText.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using OpenCvSharp;
using STAR.AI.Ocr;
using STAR.AI.Safety;
using STAR.Application.Abstractions;
using STAR.Domain.Geometry;
using STAR.Domain.Vision;
using STAR.Infrastructure.Caching;
using STAR.Infrastructure.Security;
using STAR.Infrastructure.Storage;
using STAR_MUTIMEDIA.Controllers;
using STAR_MUTIMEDIA.Models;
using STAR_MUTIMEDIA.Services;
using STAR_MUTIMEDIA.Services.Observability;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace STAR.Tests;

[Collection("CwdSequential")]
public class Phase7To13PlatformTests
{
    private static string ResolveApiRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "TDM_MULTIMEDIA DOTNET CORE", "ImgToText");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate TDM_MULTIMEDIA DOTNET CORE/ImgToText.");
    }

    [Fact]
    public void OpenCvOcrPreprocessor_OutputsValidPngBytes()
    {
        using var mat = new Mat(120, 320, MatType.CV_8UC3, new Scalar(255, 255, 255));
        Cv2.PutText(mat, "INVOICE 1234", new Point(15, 70), HersheyFonts.HersheySimplex, 1.0, new Scalar(0, 0, 0), 2);
        var inputBytes = mat.ToBytes(".png");

        var outputBytes = OpenCvOcrPreprocessor.PreprocessToPngBytes(inputBytes);
        Assert.NotNull(outputBytes);
        Assert.True(outputBytes.Length > 8);
        Assert.Equal(0x89, outputBytes[0]);
        Assert.Equal(0x50, outputBytes[1]);
        Assert.Equal(0x4E, outputBytes[2]);
        Assert.Equal(0x47, outputBytes[3]);
    }

    [Fact]
    public void DocumentFieldExtractor_ClassifiesAndExtractsDeterministically()
    {
        var sample = "INVOICE #INV-42\nDate: 2026-12-26\nContact: billing@example.com\nTotal: $149.50";
        var analysis = DocumentFieldExtractor.Analyze(sample);

        Assert.Equal("Invoice", analysis.DocumentClass);
        Assert.True(analysis.ExtractedFields.ContainsKey("emails"));
        Assert.Contains("billing@example.com", analysis.ExtractedFields["emails"]);
        Assert.True(analysis.ExtractedFields.ContainsKey("dates"));
        Assert.True(analysis.ExtractedFields.ContainsKey("amounts"));
    }

    [Fact]
    public void SafetyZoneEvaluator_DetectsIntrusionAndHonorsCooldown()
    {
        var evaluator = new SafetyZoneEvaluator(TimeSpan.FromSeconds(10));
        var zone = new DetectionZone(Guid.NewGuid(), "RestrictedA", "Restricted", new[] { (0.0, 0.0), (100.0, 0.0), (100.0, 100.0), (0.0, 100.0) }, true);
        var inside = new DetectedEntity("Human", "person", 0.91, new Box2D(20, 20, 20, 20), "yolo", 7);

        var first = evaluator.Evaluate(new[] { zone }, new[] { inside });
        Assert.Single(first);
        Assert.Equal("person", first[0].Label);

        // Immediate second frame suppressed by cooldown.
        var second = evaluator.Evaluate(new[] { zone }, new[] { inside });
        Assert.Empty(second);
    }

    [Fact]
    public void GestureCommandDebouncer_RequiresConsecutiveFramesAndCooldown()
    {
        var debouncer = new GestureCommandDebouncer(requiredConsecutiveFrames: 3, cooldown: TimeSpan.FromSeconds(5));
        Assert.Null(debouncer.Process("OpenPalm", 0.9));
        Assert.Null(debouncer.Process("OpenPalm", 0.9));
        Assert.Equal("OpenPalm", debouncer.Process("OpenPalm", 0.9));
        // Cooldown prevents accidental re-trigger.
        Assert.Null(debouncer.Process("OpenPalm", 0.9));
        // Low confidence resets streak.
        Assert.Null(debouncer.Process("Fist", 0.2));
    }

    [Fact]
    public void AuthTokenService_HashesVerifiesAndRejectsTamperedJwt()
    {
        var hash = AuthTokenService.HashPassword("StrongP@ssword123!");
        Assert.True(AuthTokenService.VerifyPassword("StrongP@ssword123!", hash));
        Assert.False(AuthTokenService.VerifyPassword("WrongPassword", hash));

        var auth = new AuthTokenService("unit-test-signing-key-at-least-32-chars-long!", tokenLifetimeMinutes: 30);
        var user = new AuthUserRecord(Guid.NewGuid(), "admin@example.com", "Admin", AuthTokenService.RoleAdmin, hash);
        var issued = auth.IssueToken(user);

        var valid = auth.ValidateToken(issued.AccessToken);
        Assert.NotNull(valid);
        Assert.Equal("admin@example.com", valid!.Email);
        Assert.Equal(AuthTokenService.RoleAdmin, valid.Role);

        // Tamper signature.
        var tampered = issued.AccessToken[..^2] + (issued.AccessToken.EndsWith("AA") ? "BB" : "AA");
        Assert.Null(auth.ValidateToken(tampered));

        // Expired token rejected (signed with the same key, exp in the past).
        var key = Encoding.UTF8.GetBytes("unit-test-signing-key-at-least-32-chars-long!");
        string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var header = B64Url(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
        var pastExp = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds();
        var payload = B64Url(Encoding.UTF8.GetBytes($"{{\"sub\":\"{user.Id}\",\"email\":\"{user.Email}\",\"role\":\"Admin\",\"exp\":{pastExp}}}"));
        using var hmac = new System.Security.Cryptography.HMACSHA256(key);
        var expiredToken = $"{header}.{payload}.{B64Url(hmac.ComputeHash(Encoding.ASCII.GetBytes($"{header}.{payload}")))}";
        Assert.Null(auth.ValidateToken(expiredToken));
    }

    [Fact]
    public void TesseractEnginePool_ReusesSingleNativeInstance()
    {
        var tessPath = Path.Combine(ResolveApiRoot(), "Uploads", "tessdata");
        if (!File.Exists(Path.Combine(tessPath, "eng.traineddata")))
            return;

        using var pool = new TesseractEnginePool(tessPath, maxPerKey: 2);
        using (var first = pool.Lease("eng")) { Assert.NotNull(first.Engine); }
        using (var second = pool.Lease("eng")) { Assert.NotNull(second.Engine); }

        Assert.Equal(1, pool.CreatedCount);
        Assert.Equal(2, pool.RentCount);
    }

    [Fact]
    public async Task ApplicationLoggingService_WritesAsyncWithoutBlocking()
    {
        using var logs = new ApplicationLoggingService(NullLogger<ApplicationLoggingService>.Instance);
        for (var i = 0; i < 20; i++)
        {
            logs.LogEvent("UnitTest", $"Event {i}");
        }
        var recent = logs.GetRecent(10);
        Assert.Equal(10, recent.Count);
        Assert.Equal(0, logs.DroppedDiskLines);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task PlatformV2Controller_EnforcesAuthRbac_AndServesModules()
    {
        var apiRoot = ResolveApiRoot();
        var prevCwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(apiRoot);
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Security:RequireAuth"] = "true",
                    ["Security:JwtSigningKey"] = "unit-test-signing-key-at-least-32-chars-long!",
                    ["Security:BootstrapAdminEmail"] = "boot@example.com",
                    ["Security:BootstrapAdminPassword"] = "BootAdmin!2026"
                })
                .Build();

            var auth = new AuthTokenService(config["Security:JwtSigningKey"], 60);
            var store = new PlatformRuntimeStore();
            var tessPath = Path.Combine(apiRoot, "Uploads", "tessdata");
            using var pool = new TesseractEnginePool(tessPath, 1);
            using var ocr = new ImageTextService(tessPath, pool);
            using var logs = new ApplicationLoggingService(NullLogger<ApplicationLoggingService>.Instance);
            var mem = new MemoryMonitoringService();
            var cache = new MemoryCacheService(new MemoryCache(new MemoryCacheOptions()), Options.Create(new CacheOptions()));
            var storageDir = Path.Combine(Path.GetTempPath(), $"star-test-storage-{Guid.NewGuid():N}");
            var storage = new LocalFileStorageService(storageDir);
            using var detection = new RealTimeDetectionService(tessPath, "ort-cpu");

            var controller = new PlatformV2Controller(store, detection, ocr, storage, cache, mem, logs, auth, config, pool);
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

            // 1) Unauthenticated request blocked with 401 when RequireAuth=true.
            var unauth = await controller.GetCameras(CancellationToken.None);
            Assert.IsType<UnauthorizedObjectResult>(unauth);

            // 2) Viewer token rejected with 403 on Operator mutation route.
            var viewerToken = auth.IssueToken(new AuthUserRecord(Guid.NewGuid(), "v@example.com", "Viewer", AuthTokenService.RoleViewer, "")).AccessToken;
            controller.Request.Headers.Authorization = $"Bearer {viewerToken}";
            var forbidden = await controller.CreateCamera(new CreateCameraRequest("Lab Cam", "Webcam"), CancellationToken.None);
            var forbiddenObj = Assert.IsType<ObjectResult>(forbidden);
            Assert.Equal(403, forbiddenObj.StatusCode);

            // 3) Admin login succeeds & grants access.
            var loginRes = Assert.IsType<OkObjectResult>(await controller.Login(new LoginRequest("boot@example.com", "BootAdmin!2026"), CancellationToken.None));
            var issued = Assert.IsType<AuthTokenResult>(loginRes.Value);
            controller.Request.Headers.Authorization = $"Bearer {issued.AccessToken}";

            // 4) Camera, zone, alert acknowledge, PDF honest 501, doc compare, analytics summary.
            var camRes = Assert.IsType<CreatedResult>(await controller.CreateCamera(new CreateCameraRequest("Gate Cam", "Webcam"), CancellationToken.None));
            var cam = Assert.IsType<CameraRecord>(camRes.Value);
            Assert.True(Assert.IsType<OkObjectResult>(await controller.SetCameraRecording(cam.Id, new RecordingToggleRequest(true), CancellationToken.None)).StatusCode == 200);

            var pdfRes = Assert.IsType<ObjectResult>(controller.SubmitPdfOcr());
            Assert.Equal(501, pdfRes.StatusCode);

            var cmpRes = Assert.IsType<OkObjectResult>(controller.CompareDocuments(new CompareDocumentsRequest(LeftText: "a\nb", RightText: "b\nc")));
            Assert.NotNull(cmpRes.Value);

            var gest = Assert.IsType<CreatedResult>(controller.CreateGestureProfile(new CreateGestureProfileRequest("GoDash", "OpenPalm", "navigate:/Dashboard")));
            var gestRec = Assert.IsType<GestureProfileRecord>(gest.Value);
            Assert.IsType<NoContentResult>(controller.DeleteGestureProfile(gestRec.Id));

            var alertId = Guid.NewGuid();
            store.PushAlert(new SafetyAlertRecord(alertId, Guid.NewGuid(), "ZoneA", "person", 1, 0.9, "Warning", true, false, DateTime.UtcNow));
            Assert.IsType<OkObjectResult>(await controller.AcknowledgeSafetyAlert(alertId, CancellationToken.None));

            var summary = Assert.IsType<OkObjectResult>(await controller.AnalyticsSummary(CancellationToken.None));
            Assert.NotNull(summary.Value);

            if (Directory.Exists(storageDir)) Directory.Delete(storageDir, true);
        }
        finally
        {
            Directory.SetCurrentDirectory(prevCwd);
        }
    }
}
