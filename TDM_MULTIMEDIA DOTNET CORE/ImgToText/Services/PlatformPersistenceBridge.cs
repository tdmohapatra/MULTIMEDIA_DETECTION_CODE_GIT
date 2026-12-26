using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using STAR.Domain.Entities;
using STAR.Infrastructure.Persistence;

namespace STAR_MUTIMEDIA.Services;

/// <summary>
/// Optional EF Core 10 persistence bridge for v2 platform modules.
/// Active only when Database:Enabled=true (IDbContextFactory is registered).
/// </summary>
public sealed class PlatformPersistenceBridge
{
    private readonly IDbContextFactory<StarMultimediaDbContext>? _dbFactory;

    public PlatformPersistenceBridge(IDbContextFactory<StarMultimediaDbContext>? dbFactory = null)
    {
        _dbFactory = dbFactory;
    }

    public bool IsEnabled => _dbFactory != null;

    // --- Cameras ---
    public async Task<IReadOnlyList<CameraRecord>?> GetCamerasAsync(CancellationToken ct)
    {
        if (_dbFactory == null) return null;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.CameraSources.AsNoTracking()
            .OrderBy(c => c.CreatedAtUtc)
            .Select(c => new CameraRecord(c.Id, c.Name, c.SourceType, c.RecordingEnabled, c.CreatedAtUtc))
            .ToListAsync(ct);
    }

    public async Task SaveCameraAsync(CameraRecord rec, CancellationToken ct)
    {
        if (_dbFactory == null) return;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.CameraSources.Add(new CameraSource
        {
            Id = rec.Id,
            Name = rec.Name,
            SourceType = rec.SourceType,
            RecordingEnabled = rec.RecordingEnabled,
            IsActive = true,
            CreatedAtUtc = rec.CreatedAtUtc
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> SetCameraRecordingAsync(Guid id, bool enabled, CancellationToken ct)
    {
        if (_dbFactory == null) return false;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.CameraSources.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (entity == null) return false;
        entity.RecordingEnabled = enabled;
        await db.SaveChangesAsync(ct);
        return true;
    }

    // --- Safety Zones ---
    public async Task<IReadOnlyList<SafetyZoneRecord>?> GetZonesAsync(CancellationToken ct)
    {
        if (_dbFactory == null) return null;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.DetectionZones.AsNoTracking().OrderBy(z => z.Name).ToListAsync(ct);
        return rows.Select(z => new SafetyZoneRecord(
            z.Id,
            z.CameraSourceId,
            z.Name,
            z.ZoneType,
            DeserializePolygon(z.PolygonJson),
            z.IsEnabled)).ToList();
    }

    public async Task SaveZoneAsync(SafetyZoneRecord zone, CancellationToken ct)
    {
        if (_dbFactory == null) return;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        if (!await db.CameraSources.AnyAsync(c => c.Id == zone.CameraId, ct))
        {
            db.CameraSources.Add(new CameraSource
            {
                Id = zone.CameraId,
                Name = "Auto-Registered Camera",
                SourceType = "Webcam",
                RecordingEnabled = false,
                CreatedAtUtc = DateTime.UtcNow
            });
        }
        db.DetectionZones.Add(new DetectionZone
        {
            Id = zone.Id,
            CameraSourceId = zone.CameraId,
            Name = zone.Name,
            ZoneType = zone.ZoneType,
            PolygonJson = JsonSerializer.Serialize(zone.Polygon),
            IsEnabled = zone.IsEnabled,
            CreatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task ToggleZoneAsync(Guid id, bool enabled, CancellationToken ct)
    {
        if (_dbFactory == null) return;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var z = await db.DetectionZones.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (z != null) { z.IsEnabled = enabled; await db.SaveChangesAsync(ct); }
    }

    public async Task DeleteZoneAsync(Guid id, CancellationToken ct)
    {
        if (_dbFactory == null) return;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        await db.DetectionZones.Where(z => z.Id == id).ExecuteDeleteAsync(ct);
    }

    // --- Vision Sessions ---
    public async Task SaveVisionSessionAsync(VisionSessionSummaryRecord summary, CancellationToken ct)
    {
        if (_dbFactory == null) return;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.VisionSessions.Add(new VisionSession
        {
            SessionKey = summary.SessionId,
            Status = "Completed",
            FramesProcessed = summary.FramesProcessed,
            SettingsJson = JsonSerializer.Serialize(new { summary.SourceType, summary.AvgInferenceMs, summary.LabelCounts }),
            StartedAtUtc = summary.StartedAtUtc,
            LastHeartbeatUtc = summary.CompletedAtUtc,
            EndedAtUtc = summary.CompletedAtUtc
        });
        await db.SaveChangesAsync(ct);
    }

    // --- Document Jobs & OCR Results ---
    public async Task SaveDocumentJobAsync(DocumentJobRecord job, string contentType, long sizeBytes, string storageKey, string? sha256, string preset, CancellationToken ct)
    {
        if (_dbFactory == null) return;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.DocumentJobs.Add(new DocumentJob
        {
            Id = job.Id,
            Status = job.Status,
            SourceFileName = job.FileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Sha256Hash = sha256,
            StorageKey = storageKey,
            Preset = preset,
            DocumentClass = job.DocumentClass,
            CreatedAtUtc = job.CreatedAtUtc,
            CompletedAtUtc = DateTime.UtcNow
        });
        db.OCRResults.Add(new OCRResult
        {
            DocumentJobId = job.Id,
            PageNumber = 1,
            Engine = "tesseract-pooled",
            ExtractedText = job.ExtractedText,
            MeanConfidence = job.Confidence,
            StructuredFieldsJson = JsonSerializer.Serialize(job.Fields),
            ExtractionMs = job.ProcessingMs,
            CreatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateDocumentTextAsync(DocumentJobRecord updated, CancellationToken ct)
    {
        if (_dbFactory == null) return;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var job = await db.DocumentJobs.FirstOrDefaultAsync(j => j.Id == updated.Id, ct);
        if (job != null) job.DocumentClass = updated.DocumentClass;
        var ocr = await db.OCRResults.FirstOrDefaultAsync(o => o.DocumentJobId == updated.Id, ct);
        if (ocr != null)
        {
            ocr.ExtractedText = updated.ExtractedText;
            ocr.StructuredFieldsJson = JsonSerializer.Serialize(updated.Fields);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<DocumentJobRecord>?> GetDocumentJobsAsync(string? query, CancellationToken ct)
    {
        if (_dbFactory == null) return null;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rows = await db.DocumentJobs.AsNoTracking()
            .Include(j => j.OcrResults)
            .OrderByDescending(j => j.CreatedAtUtc)
            .Take(100)
            .ToListAsync(ct);

        var items = rows.Select(j =>
        {
            var ocr = j.OcrResults.FirstOrDefault();
            var fields = string.IsNullOrWhiteSpace(ocr?.StructuredFieldsJson)
                ? new Dictionary<string, IReadOnlyList<string>>()
                : (JsonSerializer.Deserialize<Dictionary<string, IReadOnlyList<string>>>(ocr.StructuredFieldsJson) ?? new());
            return new DocumentJobRecord(
                j.Id,
                j.SourceFileName,
                j.Status,
                j.DocumentClass ?? "General",
                ocr?.MeanConfidence ?? 0,
                ocr?.ExtractedText ?? string.Empty,
                fields,
                j.CreatedAtUtc,
                ocr?.ExtractionMs ?? 0);
        });

        if (!string.IsNullOrWhiteSpace(query))
        {
            items = items.Where(j =>
                j.FileName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                j.ExtractedText.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                j.DocumentClass.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        return items.ToList();
    }

    // --- Models & Benchmarks ---
    public async Task SaveCustomModelAsync(RegisteredModelRecord model, CancellationToken ct)
    {
        if (_dbFactory == null) return;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        if (await db.AIModels.AnyAsync(m => m.ModelKey == model.ModelKey && m.Version == model.Version, ct))
            return;
        db.AIModels.Add(new AIModel
        {
            ModelKey = model.ModelKey,
            Version = model.Version,
            TaskType = model.TaskType,
            Format = model.Format,
            ProviderDefault = model.ProviderDefault,
            StoragePath = model.RelativePath,
            InputShapeJson = model.InputShapeJson,
            IsActive = true,
            RegisteredAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task SaveBenchmarkAsync(BenchmarkRecord rec, CancellationToken ct)
    {
        if (_dbFactory == null) return;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var model = await db.AIModels.FirstOrDefaultAsync(m => m.ModelKey == rec.ModelKey, ct);
        if (model == null)
        {
            model = new AIModel
            {
                ModelKey = rec.ModelKey,
                Version = "1.0.0",
                TaskType = "ObjectDetection",
                Format = "ONNX",
                ProviderDefault = rec.Provider,
                StoragePath = $"Uploads/models/{rec.ModelKey}.onnx",
                InputShapeJson = $"[1,3,{rec.InputSize},{rec.InputSize}]",
                RegisteredAtUtc = DateTime.UtcNow
            };
            db.AIModels.Add(model);
            await db.SaveChangesAsync(ct);
        }

        db.ModelBenchmarks.Add(new ModelBenchmark
        {
            Id = rec.Id,
            AIModelId = model.Id,
            Provider = rec.Provider,
            HardwareProfile = Environment.MachineName,
            InputSize = rec.InputSize,
            SampleFrames = rec.Runs,
            AvgMs = rec.AvgMs,
            P50Ms = rec.P50Ms,
            P95Ms = rec.P95Ms,
            P99Ms = rec.P99Ms,
            ThroughputFps = rec.Fps,
            PeakMemoryMb = Math.Round(System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0), 2),
            ExecutedAtUtc = rec.ExecutedAtUtc
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<BenchmarkRecord>?> GetBenchmarksAsync(CancellationToken ct)
    {
        if (_dbFactory == null) return null;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.ModelBenchmarks.AsNoTracking()
            .Include(b => b.AIModel)
            .OrderByDescending(b => b.ExecutedAtUtc)
            .Take(50)
            .Select(b => new BenchmarkRecord(
                b.Id,
                b.AIModel != null ? b.AIModel.ModelKey : "yolov8n",
                b.Provider,
                b.InputSize,
                b.SampleFrames,
                b.AvgMs,
                b.P50Ms,
                b.P95Ms,
                b.P99Ms,
                b.ThroughputFps,
                b.ExecutedAtUtc))
            .ToListAsync(ct);
    }

    private static List<ZonePointDto> DeserializePolygon(string json)
    {
        try { return JsonSerializer.Deserialize<List<ZonePointDto>>(json) ?? new(); }
        catch { return new(); }
    }
}
