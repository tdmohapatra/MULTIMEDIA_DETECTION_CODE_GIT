using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using STAR.Domain.Entities;

namespace STAR.Infrastructure.Persistence;

/// <summary>
/// Idempotently seeds metadata for bundled ONNX models (no binaries stored in SQL Server).
/// </summary>
public static class ModelRegistrySeeder
{
    public sealed record SeedModelSpec(
        string ModelKey,
        string Version,
        string TaskType,
        string Format,
        string ProviderDefault,
        string RelativePath,
        string InputShapeJson);

    public static readonly IReadOnlyList<SeedModelSpec> DefaultModels = new[]
    {
        new SeedModelSpec(
            ModelKey: "yolov8n",
            Version: "1.0.0",
            TaskType: "ObjectDetection",
            Format: "ONNX",
            ProviderDefault: "ort-cpu",
            RelativePath: "Uploads/models/yolov8n.onnx",
            InputShapeJson: "[1,3,640,640]"),
        new SeedModelSpec(
            ModelKey: "yunet-face",
            Version: "2023mar",
            TaskType: "FaceDetection",
            Format: "ONNX",
            ProviderDefault: "opencv-cpu",
            RelativePath: "Uploads/models/face_detection_yunet_2023mar.onnx",
            InputShapeJson: "[1,3,640,640]"),
        new SeedModelSpec(
            ModelKey: "emotion-ferplus",
            Version: "8.0.0",
            TaskType: "ExpressionEstimate",
            Format: "ONNX",
            ProviderDefault: "opencv-cpu",
            RelativePath: "Uploads/models/emotion-ferplus-8.onnx",
            InputShapeJson: "[1,1,64,64]")
    };

    public static async Task<int> SeedAsync(StarMultimediaDbContext db, string? contentRootPath = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        var inserted = 0;

        foreach (var spec in DefaultModels)
        {
            var exists = await db.AIModels
                .AsNoTracking()
                .AnyAsync(m => m.ModelKey == spec.ModelKey && m.Version == spec.Version, ct)
                .ConfigureAwait(false);

            if (exists)
                continue;

            string? hash = null;
            if (!string.IsNullOrWhiteSpace(contentRootPath))
            {
                var fullPath = Path.Combine(contentRootPath, spec.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(fullPath))
                {
                    hash = await ComputeSha256HexAsync(fullPath, ct).ConfigureAwait(false);
                }
            }

            db.AIModels.Add(new AIModel
            {
                ModelKey = spec.ModelKey,
                Version = spec.Version,
                TaskType = spec.TaskType,
                Format = spec.Format,
                ProviderDefault = spec.ProviderDefault,
                StoragePath = spec.RelativePath,
                InputShapeJson = spec.InputShapeJson,
                Sha256Hash = hash,
                IsActive = true,
                RegisteredAtUtc = DateTime.UtcNow
            });
            inserted++;
        }

        if (inserted > 0)
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return inserted;
    }

    private static async Task<string> ComputeSha256HexAsync(string filePath, CancellationToken ct)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var digest = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(digest);
    }
}
