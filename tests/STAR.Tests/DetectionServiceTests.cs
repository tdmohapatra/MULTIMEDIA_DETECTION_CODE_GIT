using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenCvSharp;
using STAR_MUTIMEDIA.Models;
using STAR_MUTIMEDIA.Services;
using Xunit;

namespace STAR.Tests;

[Collection("CwdSequential")]
public class DetectionServiceTests
{
    [Fact]
    public void YuNetDecoder_ReturnsEmpty_ForNullNetOrEmptyMat()
    {
        using var empty = new Mat();
        var results = YuNetDecoder.Detect(null!, empty, 0.5f, 0.3f);
        Assert.Empty(results);
    }

    [Fact]
    public async Task ProcessFrameAsync_SkipsAnnotatedImage_AndReturnsHonestVitals()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"star-det-test-{Guid.NewGuid():N}");
        var tessDir = Path.Combine(tempRoot, "tessdata");
        Directory.CreateDirectory(tessDir);
        var prevCwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(tempRoot);
        try
        {
            using var svc = new RealTimeDetectionService(tessDir, "cpu");
            using var blank = new Mat(180, 320, MatType.CV_8UC3, Scalar.Black);
            Cv2.ImEncode(".png", blank, out var pngBytes);
            var dataUrl = "data:image/png;base64," + Convert.ToBase64String(pngBytes);

            var res = await svc.ProcessFrameAsync(new FrameData
            {
                SessionId = "unit-session",
                FrameNumber = 1,
                ImageData = dataUrl,
                ReturnAnnotatedImage = false
            });

            Assert.True(res.Success);
            Assert.Null(res.ImageData);
            Assert.Null(res.VitalMetrics.HeartRate);
            Assert.Equal("NotAvailable", res.VitalMetrics.StressLevel);
            Assert.Equal(0.0, res.VitalMetrics.AttentionScore);
        }
        finally
        {
            Directory.SetCurrentDirectory(prevCwd);
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void CleanupExpiredSessions_EvictsOnlyIdleSessions()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"star-ttl-test-{Guid.NewGuid():N}");
        var tessDir = Path.Combine(tempRoot, "tessdata");
        Directory.CreateDirectory(tessDir);
        var prevCwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(tempRoot);
        try
        {
            using var svc = new RealTimeDetectionService(tessDir, "cpu");
            svc.InitializeSession("s1");
            svc.InitializeSession("s2");

            var removedNone = svc.CleanupExpiredSessions(TimeSpan.FromMinutes(30), DateTime.UtcNow.AddMinutes(5));
            Assert.Equal(0, removedNone);
            Assert.Equal(2, svc.GetActiveSessions().Count);

            var removedAll = svc.CleanupExpiredSessions(TimeSpan.FromMinutes(30), DateTime.UtcNow.AddMinutes(45));
            Assert.Equal(2, removedAll);
            Assert.Empty(svc.GetActiveSessions());
        }
        finally
        {
            Directory.SetCurrentDirectory(prevCwd);
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ProcessFrameAsync_HandlesConcurrentCallsSafely()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"star-conc-test-{Guid.NewGuid():N}");
        var tessDir = Path.Combine(tempRoot, "tessdata");
        Directory.CreateDirectory(tessDir);
        var prevCwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(tempRoot);
        try
        {
            using var svc = new RealTimeDetectionService(tessDir, "cpu");
            using var blank = new Mat(120, 160, MatType.CV_8UC3, Scalar.Black);
            Cv2.ImEncode(".png", blank, out var pngBytes);
            var dataUrl = "data:image/png;base64," + Convert.ToBase64String(pngBytes);

            var tasks = Enumerable.Range(1, 8).Select(i => svc.ProcessFrameAsync(new FrameData
            {
                SessionId = $"conc-{i}",
                FrameNumber = 1,
                ImageData = dataUrl,
                ReturnAnnotatedImage = false
            }));

            var results = await Task.WhenAll(tasks);
            Assert.All(results, r => Assert.True(r.Success));
        }
        finally
        {
            Directory.SetCurrentDirectory(prevCwd);
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
