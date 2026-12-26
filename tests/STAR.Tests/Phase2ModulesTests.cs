using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using OpenCvSharp;
using STAR.AI.Imaging;
using STAR.AI.Tracking;
using STAR.AI.Vision;
using STAR.Application.Abstractions;
using STAR.Application.Scheduling;
using STAR.Domain.Geometry;
using STAR.Domain.Vision;
using STAR.Infrastructure.Storage;
using Xunit;

namespace STAR.Tests;

public class Phase2ModulesTests
{
    [Fact]
    public void Box2D_And_DetectionZone_GeometryWorkAccurately()
    {
        var a = new Box2D(0, 0, 10, 10);
        var b = new Box2D(5, 0, 10, 10);
        Assert.InRange(Box2D.ComputeIoU(a, b), 0.33, 0.34);
        Assert.True(a.ContainsPoint(5, 5));
        Assert.False(a.ContainsPoint(15, 5));

        var zone = new DetectionZone(
            Guid.NewGuid(),
            "Restricted",
            "Polygon",
            new[] { (0.0, 0.0), (100.0, 0.0), (100.0, 100.0), (0.0, 100.0) },
            IsEnabled: true);
        Assert.True(zone.Contains(50, 50));
        Assert.False(zone.Contains(150, 50));

        var disabled = zone with { IsEnabled = false };
        Assert.False(disabled.Contains(50, 50));
    }

    [Fact]
    public async Task LatestFrameQueue_KeepsOnlyNewestFrame_AndCountsDrops()
    {
        var queue = new LatestFrameQueue<int>(capacity: 1);
        for (var i = 1; i <= 10; i++)
        {
            Assert.True(queue.TryEnqueue(i));
        }

        Assert.Equal(9, queue.DroppedCount);
        Assert.Equal(1, queue.PendingCount);

        var item = await queue.DequeueAsync();
        Assert.Equal(10, item.Payload);
        Assert.True(item.QueueWaitMs >= 0);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public void GreedyIouTracker_AssignsStableId_AndResets()
    {
        var tracker = new GreedyIouTracker(matchIouThreshold: 0.30, maxMissedFrames: 2);
        var f1 = tracker.Track(new[]
        {
            new DetectedEntity("Human", "person", 0.9, new Box2D(10, 10, 50, 100), "yolo")
        });
        var f2 = tracker.Track(new[]
        {
            new DetectedEntity("Human", "person", 0.9, new Box2D(14, 12, 50, 100), "yolo")
        });
        Assert.Equal(f1[0].TrackId, f2[0].TrackId);

        tracker.Reset();
        var f3 = tracker.Track(new[]
        {
            new DetectedEntity("Human", "person", 0.9, new Box2D(14, 12, 50, 100), "yolo")
        });
        Assert.Equal(1, f3[0].TrackId);
    }

    [Fact]
    public void OpenCvFrameDecoder_RoundTripsJpegDataUrl()
    {
        using var src = new Mat(120, 160, MatType.CV_8UC3, new Scalar(20, 120, 220));
        var dataUrl = OpenCvFrameDecoder.EncodeJpegDataUrl(src, quality: 85);
        Assert.StartsWith("data:image/jpeg;base64,", dataUrl);

        using var decoded = OpenCvFrameDecoder.DecodeBase64DataUrl(dataUrl);
        Assert.Equal(160, decoded.Width);
        Assert.Equal(120, decoded.Height);
        Assert.Equal(3, decoded.Channels());
    }

    [Fact]
    public async Task LocalFileStorageService_SavesReadsDeletes_AndBlocksTraversal()
    {
        var root = Path.Combine(Path.GetTempPath(), $"star-storage-{Guid.NewGuid():N}");
        try
        {
            var storage = new LocalFileStorageService(root);
            var bytes = Encoding.UTF8.GetBytes("STAR v2 storage test payload");
            using var input = new MemoryStream(bytes);
            var stored = await storage.SaveAsync("Documents", "sample.txt", input);

            Assert.Equal(bytes.Length, stored.SizeBytes);
            Assert.Equal(64, stored.Sha256Hex.Length);
            Assert.StartsWith("documents/", stored.StorageKey);

            await using (var readStream = await storage.OpenReadAsync(stored.StorageKey))
            {
                Assert.NotNull(readStream);
                using var ms = new MemoryStream();
                await readStream!.CopyToAsync(ms);
                Assert.Equal(bytes, ms.ToArray());
            }

            Assert.Null(await storage.OpenReadAsync("../../appsettings.json"));
            Assert.False(await storage.DeleteAsync("../../appsettings.json"));
            Assert.True(await storage.DeleteAsync(stored.StorageKey));
            Assert.Null(await storage.OpenReadAsync(stored.StorageKey));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void OnnxRuntimeYoloDetector_LoadsStatic640Model_AndWarnsOn416Request()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var modelPath = Path.Combine(repoRoot, "TDM_MULTIMEDIA DOTNET CORE", "ImgToText", "Uploads", "models", "yolov8n.onnx");
        var imgPath = Path.Combine(repoRoot, "TDM_MULTIMEDIA DOTNET CORE", "ImgToText", "wwwroot", "uploads", "camera_capture_20251008_230615.png");
        Assert.True(File.Exists(modelPath), $"Expected model at {modelPath}");
        Assert.True(File.Exists(imgPath), $"Expected fixture at {imgPath}");

        using var detector = new OnnxRuntimeYoloDetector(modelPath, "ort-cpu");
        Assert.Equal("ort-cpu", detector.ActiveProvider);
        Assert.Equal(640, detector.FixedInputSize);

        using var img = Cv2.ImRead(imgPath, ImreadModes.Color);
        var output = detector.Detect(img, new YoloDetectionOptions(RequestedInputSize: 416, ConfidenceThreshold: 0.40));

        Assert.Equal(640, output.EffectiveInputSize);
        Assert.NotNull(output.Warning);
        Assert.NotEmpty(output.Entities);
        var person = output.Entities.FirstOrDefault(e => e.Label == "person");
        Assert.NotNull(person);
        // Cross-checked against Python onnxruntime reference: [548.7, 498.9, 427.8, 214.1], conf ~0.55.
        var refBox = new Box2D(548.7, 498.9, 427.8, 214.1);
        Assert.True(Box2D.ComputeIoU(person!.Box, refBox) > 0.90, $"Expected IoU > 0.90, got box {person.Box}");
        Assert.InRange(person.Confidence, 0.45, 0.65);
        Assert.All(output.Entities, e =>
        {
            Assert.True(e.Box.X >= 0 && e.Box.Y >= 0);
            Assert.True(e.Box.X + e.Box.Width <= img.Width + 1);
            Assert.True(e.Box.Y + e.Box.Height <= img.Height + 1);
        });
    }

    [Fact]
    public async Task OnnxRuntimeYoloDetector_IsConcurrencySafe_AndFallsBackToCpuOnInvalidDmlDevice()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var modelPath = Path.Combine(repoRoot, "TDM_MULTIMEDIA DOTNET CORE", "ImgToText", "Uploads", "models", "yolov8n.onnx");
        var imgPath = Path.Combine(repoRoot, "TDM_MULTIMEDIA DOTNET CORE", "ImgToText", "wwwroot", "uploads", "camera_capture_20251008_230615.png");

        using var detector = new OnnxRuntimeYoloDetector(modelPath, "ort-dml-99");
        Assert.Equal("ort-cpu", detector.ActiveProvider);

        using var img = Cv2.ImRead(imgPath, ImreadModes.Color);
        var tasks = Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
            detector.Detect(img, new YoloDetectionOptions(RequestedInputSize: 640, ConfidenceThreshold: 0.40))));
        var results = await Task.WhenAll(tasks);

        var firstBox = results[0].Entities.First(e => e.Label == "person").Box;
        var firstConf = results[0].Entities.First(e => e.Label == "person").Confidence;
        Assert.All(results, r =>
        {
            var p = r.Entities.First(e => e.Label == "person");
            Assert.Equal(firstBox, p.Box);
            Assert.Equal(firstConf, p.Confidence, 4);
        });
    }
}
