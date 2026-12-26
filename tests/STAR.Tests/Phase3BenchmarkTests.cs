using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenCvSharp;
using STAR.AI.Vision;
using STAR.Application.Abstractions;
using STAR.Domain.Entities;
using STAR.Infrastructure.Persistence;
using STAR_MUTIMEDIA.Models;
using STAR_MUTIMEDIA.Services;
using Xunit;
using Xunit.Abstractions;

namespace STAR.Tests;

[Collection("CwdSequential")]
public class Phase3BenchmarkTests : IClassFixture<SqlServerTestDatabaseFixture>
{
    private readonly SqlServerTestDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public Phase3BenchmarkTests(SqlServerTestDatabaseFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public async Task Measure_EventPipeline_QueryLatency_And_InferenceImpact()
    {
        var factory = _fixture.CreateFactory();
        var sink = new EfCoreDetectionEventBatchSink(factory);
        var opts = Options.Create(new PersistenceOptions
        {
            EventQueue = new EventQueueOptions { Capacity = 4096, CriticalCapacity = 1024, BatchSize = 100, FlushIntervalMs = 200, ShutdownDrainSeconds = 15 }
        });

        var wsBeforeMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        var writer = new DetectionEventWriter(sink, opts, NullLogger<DetectionEventWriter>.Instance);
        await writer.StartAsync(CancellationToken.None);

        // 1) Event enqueue latency + peak depth + batch throughput (1,000 events)
        const int eventCount = 1000;
        var enqueueUs = new double[eventCount];
        var peakDepth = 0;
        var batchSw = Stopwatch.StartNew();
        for (var i = 0; i < eventCount; i++)
        {
            var t0 = Stopwatch.GetTimestamp();
            Assert.True(writer.TryEnqueue(new DetectionEvent
            {
                EventType = i % 10 == 0 ? "attention_drop" : "zone_ping",
                Severity = i % 10 == 0 ? "Warning" : "Info",
                Label = "person",
                Confidence = 0.85,
                OccurredAtUtc = DateTime.UtcNow
            }));
            enqueueUs[i] = Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
            var d = writer.GetMetrics().QueueDepth;
            if (d > peakDepth) peakDepth = d;
        }
        await writer.StopAsync(CancellationToken.None);
        batchSw.Stop();

        var m = writer.GetMetrics();
        Array.Sort(enqueueUs);
        var throughput = eventCount / Math.Max(0.001, batchSw.Elapsed.TotalSeconds);
        _output.WriteLine($"ENQUEUE_US n={eventCount} avg={enqueueUs.Average():F2} p50={Percentile(enqueueUs, 0.50):F2} p95={Percentile(enqueueUs, 0.95):F2} p99={Percentile(enqueueUs, 0.99):F2}");
        _output.WriteLine($"BATCH_WRITE events={m.PersistedEvents} batches={m.TotalBatches} totalMs={batchSw.Elapsed.TotalMilliseconds:F1} rowsPerSec={throughput:F1} peakQueueDepth={peakDepth} lastBatchMs={m.LastBatchDurationMs:F2}");

        // 2) Indexed DB query latency (50 paginated reads)
        var queryMs = new double[50];
        await using (var db = await factory.CreateDbContextAsync())
        {
            // Warmup query plan
            _ = await db.DetectionEvents.AsNoTracking()
                .Where(e => e.EventType == "attention_drop" && e.Severity == "Warning")
                .OrderByDescending(e => e.OccurredAtUtc)
                .Take(25)
                .ToListAsync();

            for (var q = 0; q < queryMs.Length; q++)
            {
                var sw = Stopwatch.StartNew();
                var rows = await db.DetectionEvents.AsNoTracking()
                    .Where(e => e.EventType == "attention_drop" && e.Severity == "Warning")
                    .OrderByDescending(e => e.OccurredAtUtc)
                    .Take(25)
                    .ToListAsync();
                sw.Stop();
                Assert.NotEmpty(rows);
                queryMs[q] = sw.Elapsed.TotalMilliseconds;
            }
        }
        Array.Sort(queryMs);
        _output.WriteLine($"DB_QUERY_MS n=50 avg={queryMs.Average():F2} p50={Percentile(queryMs, 0.50):F2} p95={Percentile(queryMs, 0.95):F2} p99={Percentile(queryMs, 0.99):F2}");

        // 3) Inference FPS comparison: DB event writer DISABLED vs ENABLED (standard + yolo640, ort-cpu, n=20)
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var apiRoot = Path.Combine(repoRoot, "TDM_MULTIMEDIA DOTNET CORE", "ImgToText");
        var tessDir = Path.Combine(apiRoot, "Uploads", "tessdata");
        var imgPath = Path.Combine(apiRoot, "wwwroot", "uploads", "camera_capture_20251008_230615.png");
        var imgBytes = await File.ReadAllBytesAsync(imgPath);
        var dataUrl = "data:image/png;base64," + Convert.ToBase64String(imgBytes);

        var prevCwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(apiRoot);
        try
        {
            await RunInferenceComparisonAsync(tessDir, dataUrl, "DB_OFF", eventWriter: null);

            var liveWriter = new DetectionEventWriter(sink, opts, NullLogger<DetectionEventWriter>.Instance);
            await liveWriter.StartAsync(CancellationToken.None);
            await RunInferenceComparisonAsync(tessDir, dataUrl, "DB_ON", eventWriter: liveWriter);
            await liveWriter.StopAsync(CancellationToken.None);
            var lm = liveWriter.GetMetrics();
            _output.WriteLine($"LIVE_WRITER_DURING_INFERENCE enqueued={lm.EnqueuedEvents} persisted={lm.PersistedEvents} droppedInfo={lm.DroppedInfoEvents} droppedCrit={lm.DroppedCriticalEvents}");
        }
        finally
        {
            Directory.SetCurrentDirectory(prevCwd);
        }

        var wsAfterMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        _output.WriteLine($"MEMORY_MB before={wsBeforeMb:F1} after={wsAfterMb:F1} delta={wsAfterMb - wsBeforeMb:F1}");
    }

    private async Task RunInferenceComparisonAsync(string tessDir, string dataUrl, string tag, IDetectionEventWriter? eventWriter)
    {
        using var svc = new RealTimeDetectionService(tessDir, "ort-cpu", eventWriter);
        foreach (var (modeName, procMode) in new[] { ("standard", "standard"), ("yolo640", "scene") })
        {
            var sid = $"p3bench-{tag}-{modeName}-{Guid.NewGuid():N}";
            svc.InitializeSession(sid);
            svc.UpdateSessionSettings(sid, new DetectionSettings
            {
                TargetFPS = 100,
                EnableFrameRateControl = false,
                EnableRoiScheduling = false,
                EnableAdaptiveProcessing = false,
                EnableFaceDetection = true,
                EnableEyeDetection = true,
                EnableHandDetection = false,
                EnableMovementDetection = true,
                EnableTextDetection = false,
                EnableCameraMovementAnalysis = true,
                EnableExpressionDetection = true,
                EnableGestureDetection = false
            });

            for (var w = 1; w <= 3; w++)
            {
                await svc.ProcessFrameAsync(new FrameData
                {
                    SessionId = sid,
                    FrameNumber = w,
                    ImageData = dataUrl,
                    ProcessingMode = procMode,
                    ReturnAnnotatedImage = false
                });
            }

            const int frames = 20;
            var totals = new double[frames];
            for (var i = 0; i < frames; i++)
            {
                var res = await svc.ProcessFrameAsync(new FrameData
                {
                    SessionId = sid,
                    FrameNumber = i + 4,
                    ImageData = dataUrl,
                    ProcessingMode = procMode,
                    ReturnAnnotatedImage = false
                });
                totals[i] = res.StageTimings.TotalMs;
            }
            svc.CleanupSession(sid);
            var safeKey = new string(sid.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
            foreach (var f in Directory.GetFiles(Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "session-profiles"), $"{safeKey}*"))
                File.Delete(f);
            var logPath = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "frame-logs", $"{sid}.log");
            if (File.Exists(logPath)) File.Delete(logPath);

            Array.Sort(totals);
            var avg = totals.Average();
            var fps = avg > 0 ? 1000.0 / avg : 0;
            _output.WriteLine($"INF {tag,-6} {modeName,-9} n={frames} avg={avg:F1}ms p50={Percentile(totals, 0.50):F1} p95={Percentile(totals, 0.95):F1} fps={fps:F2}");
        }
    }

    private static double Percentile(double[] sorted, double p) =>
        sorted[Math.Min(sorted.Length - 1, (int)Math.Floor(sorted.Length * p))];
}
