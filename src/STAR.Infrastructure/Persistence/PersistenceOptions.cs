namespace STAR.Infrastructure.Persistence;

public sealed class PersistenceOptions
{
    public const string SectionName = "Persistence";

    public EventQueueOptions EventQueue { get; set; } = new();
    public RetentionOptions Retention { get; set; } = new();
}

public sealed class EventQueueOptions
{
    public int Capacity { get; set; } = 2048;
    public int CriticalCapacity { get; set; } = 512;
    public int BatchSize { get; set; } = 50;
    public int FlushIntervalMs { get; set; } = 500;
    public int MaxRetries { get; set; } = 3;
    public int RetryBaseDelayMs { get; set; } = 100;
    public int ShutdownDrainSeconds { get; set; } = 10;
}

public sealed class RetentionOptions
{
    public bool Enabled { get; set; } = false;
    public int IntervalMinutes { get; set; } = 1440;
    public int DetectionEventInfoDays { get; set; } = 30;
    public int DetectionEventAlertDays { get; set; } = 180;
    public int AuditEventDays { get; set; } = 365;
    public int DocumentArtifactDays { get; set; } = 30;
    public int BatchSize { get; set; } = 1000;
    public int MaxRowsPerRun { get; set; } = 50_000;
    public int MinAllowedRetentionDays { get; set; } = 1;
}
