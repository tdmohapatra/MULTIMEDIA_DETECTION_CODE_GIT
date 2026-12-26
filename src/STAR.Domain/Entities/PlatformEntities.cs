namespace STAR.Domain.Entities;

public sealed class ApplicationUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Email { get; set; }
    public required string DisplayName { get; set; }
    public required string PasswordHash { get; set; }
    public string Role { get; set; } = "Viewer";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<VisionSession> VisionSessions { get; set; } = new List<VisionSession>();
    public ICollection<DocumentJob> DocumentJobs { get; set; } = new List<DocumentJob>();
    public ICollection<AuditEvent> AuditEvents { get; set; } = new List<AuditEvent>();
}

public sealed class CameraSource
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public string SourceType { get; set; } = "Webcam";
    public string? UriOrDeviceKey { get; set; }
    public bool RecordingEnabled { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<VisionSession> VisionSessions { get; set; } = new List<VisionSession>();
    public ICollection<DetectionZone> DetectionZones { get; set; } = new List<DetectionZone>();
}

public sealed class AIModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string ModelKey { get; set; }
    public required string Version { get; set; }
    public required string TaskType { get; set; }
    public string Format { get; set; } = "ONNX";
    public string ProviderDefault { get; set; } = "ort-cpu";
    public required string StoragePath { get; set; }
    public string InputShapeJson { get; set; } = "[]";
    public string? Sha256Hash { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime RegisteredAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<VisionSession> VisionSessions { get; set; } = new List<VisionSession>();
    public ICollection<ModelBenchmark> Benchmarks { get; set; } = new List<ModelBenchmark>();
}

public sealed class VisionSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string SessionKey { get; set; }
    public Guid? UserId { get; set; }
    public Guid? CameraSourceId { get; set; }
    public Guid? ActiveModelId { get; set; }
    public string Status { get; set; } = "Active";
    public string SettingsJson { get; set; } = "{}";
    public double BaselineMovement { get; set; } = 5.0;
    public int FramesProcessed { get; set; }
    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastHeartbeatUtc { get; set; } = DateTime.UtcNow;
    public DateTime? EndedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ApplicationUser? User { get; set; }
    public CameraSource? CameraSource { get; set; }
    public AIModel? ActiveModel { get; set; }
    public ICollection<DetectionEvent> DetectionEvents { get; set; } = new List<DetectionEvent>();
}

public sealed class DetectionZone
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CameraSourceId { get; set; }
    public required string Name { get; set; }
    public string ZoneType { get; set; } = "Restricted";
    public string PolygonJson { get; set; } = "[]";
    public string TargetLabelsJson { get; set; } = "[\"person\"]";
    public string RuleMode { get; set; } = "Enter";
    public bool IsEnabled { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public CameraSource? CameraSource { get; set; }
    public ICollection<DetectionEvent> DetectionEvents { get; set; } = new List<DetectionEvent>();
}

public sealed class DetectionEvent
{
    public long Id { get; set; }
    public Guid? VisionSessionId { get; set; }
    public Guid? DetectionZoneId { get; set; }
    public required string EventType { get; set; }
    public string Severity { get; set; } = "Info";
    public string? Label { get; set; }
    public int? TrackId { get; set; }
    public double Confidence { get; set; }
    public string? BBoxJson { get; set; }
    public string? SnapshotStorageKey { get; set; }
    public string? MetadataJson { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

    public VisionSession? VisionSession { get; set; }
    public DetectionZone? DetectionZone { get; set; }
}

public sealed class DocumentJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? UserId { get; set; }
    public string Status { get; set; } = "Queued";
    public required string SourceFileName { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public string? Sha256Hash { get; set; }
    public required string StorageKey { get; set; }
    public string Preset { get; set; } = "balanced";
    public string? DocumentClass { get; set; }
    public string Language { get; set; } = "eng";
    public bool PotentialTamper { get; set; }
    public double TamperScore { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ApplicationUser? User { get; set; }
    public ICollection<DocumentArtifact> Artifacts { get; set; } = new List<DocumentArtifact>();
    public ICollection<OCRResult> OcrResults { get; set; } = new List<OCRResult>();
}

public sealed class DocumentArtifact
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DocumentJobId { get; set; }
    public required string ArtifactType { get; set; }
    public required string FileName { get; set; }
    public required string StorageKey { get; set; }
    public long SizeBytes { get; set; }
    public required string ContentType { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAtUtc { get; set; }

    public DocumentJob? DocumentJob { get; set; }
}

public sealed class OCRResult
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DocumentJobId { get; set; }
    public int PageNumber { get; set; } = 1;
    public string Engine { get; set; } = "tesseract";
    public required string ExtractedText { get; set; }
    public double MeanConfidence { get; set; }
    public string? StructuredFieldsJson { get; set; }
    public string? DiagnosticsJson { get; set; }
    public double ExtractionMs { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DocumentJob? DocumentJob { get; set; }
}

public sealed class ModelBenchmark
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AIModelId { get; set; }
    public required string Provider { get; set; }
    public required string HardwareProfile { get; set; }
    public int InputSize { get; set; }
    public int SampleFrames { get; set; }
    public double P50Ms { get; set; }
    public double P95Ms { get; set; }
    public double P99Ms { get; set; }
    public double AvgMs { get; set; }
    public double ThroughputFps { get; set; }
    public double PeakMemoryMb { get; set; }
    public string? MetricsJson { get; set; }
    public DateTime ExecutedAtUtc { get; set; } = DateTime.UtcNow;

    public AIModel? AIModel { get; set; }
}

public sealed class ApplicationSetting
{
    public required string Key { get; set; }
    public string ValueJson { get; set; } = "{}";
    public string Category { get; set; } = "General";
    public bool IsSecretRef { get; set; }
    public string? UpdatedBy { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public sealed class AuditEvent
{
    public long Id { get; set; }
    public Guid? UserId { get; set; }
    public required string Action { get; set; }
    public required string ResourceType { get; set; }
    public string? ResourceId { get; set; }
    public string Outcome { get; set; } = "Success";
    public string? ClientIp { get; set; }
    public string? CorrelationId { get; set; }
    public string? DetailsJson { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

    public ApplicationUser? User { get; set; }
}
