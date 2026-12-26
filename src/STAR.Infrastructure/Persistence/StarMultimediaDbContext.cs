using Microsoft.EntityFrameworkCore;
using STAR.Domain.Entities;

namespace STAR.Infrastructure.Persistence;

public sealed class StarMultimediaDbContext : DbContext
{
    public StarMultimediaDbContext(DbContextOptions<StarMultimediaDbContext> options)
        : base(options)
    {
    }

    public DbSet<ApplicationUser> ApplicationUsers => Set<ApplicationUser>();
    public DbSet<CameraSource> CameraSources => Set<CameraSource>();
    public DbSet<AIModel> AIModels => Set<AIModel>();
    public DbSet<VisionSession> VisionSessions => Set<VisionSession>();
    public DbSet<DetectionZone> DetectionZones => Set<DetectionZone>();
    public DbSet<DetectionEvent> DetectionEvents => Set<DetectionEvent>();
    public DbSet<DocumentJob> DocumentJobs => Set<DocumentJob>();
    public DbSet<DocumentArtifact> DocumentArtifacts => Set<DocumentArtifact>();
    public DbSet<OCRResult> OCRResults => Set<OCRResult>();
    public DbSet<ModelBenchmark> ModelBenchmarks => Set<ModelBenchmark>();
    public DbSet<ApplicationSetting> ApplicationSettings => Set<ApplicationSetting>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<ApplicationUser>(e =>
        {
            e.ToTable("ApplicationUsers");
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasMaxLength(256).IsRequired();
            e.Property(x => x.DisplayName).HasMaxLength(160).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
            e.Property(x => x.Role).HasMaxLength(32).IsRequired();
            e.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            e.Property(x => x.LastLoginAtUtc).HasColumnType("datetime2");
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => x.Email).IsUnique().HasDatabaseName("UX_ApplicationUsers_Email");
        });

        modelBuilder.Entity<CameraSource>(e =>
        {
            e.ToTable("CameraSources");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.SourceType).HasMaxLength(32).IsRequired();
            e.Property(x => x.UriOrDeviceKey).HasMaxLength(512);
            e.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            e.Property(x => x.RowVersion).IsRowVersion();
        });

        modelBuilder.Entity<AIModel>(e =>
        {
            e.ToTable("AIModels");
            e.HasKey(x => x.Id);
            e.Property(x => x.ModelKey).HasMaxLength(100).IsRequired();
            e.Property(x => x.Version).HasMaxLength(64).IsRequired();
            e.Property(x => x.TaskType).HasMaxLength(64).IsRequired();
            e.Property(x => x.Format).HasMaxLength(32).IsRequired();
            e.Property(x => x.ProviderDefault).HasMaxLength(32).IsRequired();
            e.Property(x => x.StoragePath).HasMaxLength(512).IsRequired();
            e.Property(x => x.InputShapeJson).HasMaxLength(256).IsRequired();
            e.Property(x => x.Sha256Hash).HasMaxLength(64);
            e.Property(x => x.RegisteredAtUtc).HasColumnType("datetime2");
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.ModelKey, x.Version }).IsUnique().HasDatabaseName("UX_AIModels_ModelKey_Version");
        });

        modelBuilder.Entity<VisionSession>(e =>
        {
            e.ToTable("VisionSessions");
            e.HasKey(x => x.Id);
            e.Property(x => x.SessionKey).HasMaxLength(128).IsRequired();
            e.Property(x => x.Status).HasMaxLength(32).IsRequired();
            e.Property(x => x.SettingsJson).HasColumnType("nvarchar(max)").IsRequired();
            e.Property(x => x.StartedAtUtc).HasColumnType("datetime2");
            e.Property(x => x.LastHeartbeatUtc).HasColumnType("datetime2");
            e.Property(x => x.EndedAtUtc).HasColumnType("datetime2");
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => x.SessionKey).IsUnique().HasDatabaseName("UX_VisionSessions_SessionKey");
            e.HasIndex(x => new { x.Status, x.LastHeartbeatUtc }).HasDatabaseName("IX_VisionSessions_Status_LastHeartbeatUtc");

            e.HasOne(x => x.User).WithMany(u => u.VisionSessions).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.CameraSource).WithMany(c => c.VisionSessions).HasForeignKey(x => x.CameraSourceId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.ActiveModel).WithMany(m => m.VisionSessions).HasForeignKey(x => x.ActiveModelId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<DetectionZone>(e =>
        {
            e.ToTable("DetectionZones");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(128).IsRequired();
            e.Property(x => x.ZoneType).HasMaxLength(32).IsRequired();
            e.Property(x => x.PolygonJson).HasColumnType("nvarchar(max)").IsRequired();
            e.Property(x => x.TargetLabelsJson).HasMaxLength(512).IsRequired();
            e.Property(x => x.RuleMode).HasMaxLength(32).IsRequired();
            e.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.CameraSourceId, x.IsEnabled }).HasDatabaseName("IX_DetectionZones_CameraSourceId_IsEnabled");

            e.HasOne(x => x.CameraSource).WithMany(c => c.DetectionZones).HasForeignKey(x => x.CameraSourceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DetectionEvent>(e =>
        {
            e.ToTable("DetectionEvents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityColumn();
            e.Property(x => x.EventType).HasMaxLength(64).IsRequired();
            e.Property(x => x.Severity).HasMaxLength(24).IsRequired();
            e.Property(x => x.Label).HasMaxLength(64);
            e.Property(x => x.BBoxJson).HasMaxLength(256);
            e.Property(x => x.SnapshotStorageKey).HasMaxLength(512);
            e.Property(x => x.MetadataJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.OccurredAtUtc).HasColumnType("datetime2");
            e.HasIndex(x => new { x.VisionSessionId, x.OccurredAtUtc })
                .IsDescending(false, true)
                .HasDatabaseName("IX_DetectionEvents_Session_OccurredAtUtc");
            e.HasIndex(x => new { x.EventType, x.Severity, x.OccurredAtUtc })
                .IsDescending(false, false, true)
                .HasDatabaseName("IX_DetectionEvents_Type_Severity_OccurredAtUtc");
            e.HasIndex(x => new { x.Severity, x.OccurredAtUtc })
                .HasDatabaseName("IX_DetectionEvents_Severity_OccurredAtUtc");

            // Use NoAction/SetNull to prevent multiple cascade paths on SQL Server.
            e.HasOne(x => x.VisionSession).WithMany(s => s.DetectionEvents).HasForeignKey(x => x.VisionSessionId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.DetectionZone).WithMany(z => z.DetectionEvents).HasForeignKey(x => x.DetectionZoneId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<DocumentJob>(e =>
        {
            e.ToTable("DocumentJobs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasMaxLength(32).IsRequired();
            e.Property(x => x.SourceFileName).HasMaxLength(260).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(128).IsRequired();
            e.Property(x => x.Sha256Hash).HasMaxLength(64);
            e.Property(x => x.StorageKey).HasMaxLength(512).IsRequired();
            e.Property(x => x.Preset).HasMaxLength(32).IsRequired();
            e.Property(x => x.DocumentClass).HasMaxLength(64);
            e.Property(x => x.Language).HasMaxLength(32).IsRequired();
            e.Property(x => x.ErrorMessage).HasMaxLength(1024);
            e.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            e.Property(x => x.CompletedAtUtc).HasColumnType("datetime2");
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.UserId, x.CreatedAtUtc })
                .IsDescending(false, true)
                .HasDatabaseName("IX_DocumentJobs_User_CreatedAtUtc");
            e.HasIndex(x => new { x.Status, x.CreatedAtUtc })
                .HasFilter("[Status] IN (N'Queued', N'Processing')")
                .HasDatabaseName("IX_DocumentJobs_Pending");

            e.HasOne(x => x.User).WithMany(u => u.DocumentJobs).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<DocumentArtifact>(e =>
        {
            e.ToTable("DocumentArtifacts");
            e.HasKey(x => x.Id);
            e.Property(x => x.ArtifactType).HasMaxLength(32).IsRequired();
            e.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            e.Property(x => x.StorageKey).HasMaxLength(512).IsRequired();
            e.Property(x => x.ContentType).HasMaxLength(128).IsRequired();
            e.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            e.Property(x => x.ExpiresAtUtc).HasColumnType("datetime2");
            e.HasIndex(x => x.ExpiresAtUtc).HasDatabaseName("IX_DocumentArtifacts_ExpiresAtUtc");

            e.HasOne(x => x.DocumentJob).WithMany(j => j.Artifacts).HasForeignKey(x => x.DocumentJobId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OCRResult>(e =>
        {
            e.ToTable("OCRResults");
            e.HasKey(x => x.Id);
            e.Property(x => x.Engine).HasMaxLength(32).IsRequired();
            e.Property(x => x.ExtractedText).HasColumnType("nvarchar(max)").IsRequired();
            e.Property(x => x.StructuredFieldsJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.DiagnosticsJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.CreatedAtUtc).HasColumnType("datetime2");
            e.HasIndex(x => new { x.DocumentJobId, x.PageNumber }).HasDatabaseName("IX_OCRResults_Job_Page");

            e.HasOne(x => x.DocumentJob).WithMany(j => j.OcrResults).HasForeignKey(x => x.DocumentJobId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ModelBenchmark>(e =>
        {
            e.ToTable("ModelBenchmarks");
            e.HasKey(x => x.Id);
            e.Property(x => x.Provider).HasMaxLength(64).IsRequired();
            e.Property(x => x.HardwareProfile).HasMaxLength(256).IsRequired();
            e.Property(x => x.MetricsJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.ExecutedAtUtc).HasColumnType("datetime2");
            e.HasIndex(x => new { x.AIModelId, x.ExecutedAtUtc })
                .IsDescending(false, true)
                .HasDatabaseName("IX_ModelBenchmarks_Model_ExecutedAtUtc");

            e.HasOne(x => x.AIModel).WithMany(m => m.Benchmarks).HasForeignKey(x => x.AIModelId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApplicationSetting>(e =>
        {
            e.ToTable("ApplicationSettings");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(160);
            e.Property(x => x.ValueJson).HasColumnType("nvarchar(max)").IsRequired();
            e.Property(x => x.Category).HasMaxLength(64).IsRequired();
            e.Property(x => x.UpdatedBy).HasMaxLength(160);
            e.Property(x => x.UpdatedAtUtc).HasColumnType("datetime2");
            e.Property(x => x.RowVersion).IsRowVersion();
        });

        modelBuilder.Entity<AuditEvent>(e =>
        {
            e.ToTable("AuditEvents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityColumn();
            e.Property(x => x.Action).HasMaxLength(128).IsRequired();
            e.Property(x => x.ResourceType).HasMaxLength(64).IsRequired();
            e.Property(x => x.ResourceId).HasMaxLength(128);
            e.Property(x => x.Outcome).HasMaxLength(32).IsRequired();
            e.Property(x => x.ClientIp).HasMaxLength(64);
            e.Property(x => x.CorrelationId).HasMaxLength(128);
            e.Property(x => x.DetailsJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.OccurredAtUtc).HasColumnType("datetime2");
            e.HasIndex(x => new { x.OccurredAtUtc, x.Action })
                .IsDescending(true, false)
                .HasDatabaseName("IX_AuditEvents_OccurredAtUtc_Action");

            e.HasOne(x => x.User).WithMany(u => u.AuditEvents).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
