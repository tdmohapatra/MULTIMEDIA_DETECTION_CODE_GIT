using STAR.Domain.Entities;
using STAR.Domain.Vision;

namespace STAR.Application.Abstractions;

public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

public sealed record EventWriterMetrics(
    int QueueDepth,
    int CriticalQueueDepth,
    long EnqueuedEvents,
    long PersistedEvents,
    long TotalBatches,
    long DroppedInfoEvents,
    long DroppedCriticalEvents,
    long FailedBatches,
    long DroppedAfterRetryEvents,
    long RetryCount,
    double LastEnqueueLatencyUs,
    double LastBatchDurationMs,
    string OverflowPolicy);

public interface IDetectionEventWriter
{
    bool TryEnqueue(DetectionEvent detectionEvent);
    EventWriterMetrics GetMetrics();
}

public sealed record YoloDetectionOptions(
    int RequestedInputSize = 640,
    double ConfidenceThreshold = 0.40,
    double NmsThreshold = 0.45,
    bool IncludeHuman = true,
    bool IncludeAnimal = true,
    bool IncludeObject = true);

public sealed record YoloDetectionOutput(
    IReadOnlyList<DetectedEntity> Entities,
    string Provider,
    int EffectiveInputSize,
    double InferenceMs,
    string? Warning = null);

public interface IObjectTracker
{
    IReadOnlyList<DetectedEntity> Track(IReadOnlyList<DetectedEntity> detections);
    void Reset();
}

public sealed record StoredFileResult(string StorageKey, long SizeBytes, string Sha256Hex);

public interface IFileStorageService
{
    Task<StoredFileResult> SaveAsync(string relativeCategory, string fileName, Stream content, CancellationToken ct = default);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct = default);
    Task<bool> DeleteAsync(string storageKey, CancellationToken ct = default);
}
