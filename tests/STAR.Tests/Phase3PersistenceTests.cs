using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using STAR.Domain.Entities;
using STAR.Infrastructure.Persistence;
using Xunit;

namespace STAR.Tests;

public sealed class SqlServerTestDatabaseFixture : IAsyncLifetime
{
    public string DatabaseName { get; } = $"StarMultimediaDb_Test_{Guid.NewGuid():N}";
    public string ConnectionString { get; private set; } = string.Empty;

    private string BaseServerConnectionString =>
        Environment.GetEnvironmentVariable("STAR_TEST_SQLSERVER")
        ?? "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;";

    public IDbContextFactory<StarMultimediaDbContext> CreateFactory()
    {
        var opts = new DbContextOptionsBuilder<StarMultimediaDbContext>()
            .UseSqlServer(ConnectionString, sql =>
            {
                sql.MigrationsAssembly(typeof(StarMultimediaDbContext).Assembly.FullName);
                sql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorNumbersToAdd: null);
            })
            .Options;
        return new TestDbContextFactory(opts);
    }

    public async Task InitializeAsync()
    {
        var builder = new SqlConnectionStringBuilder(BaseServerConnectionString)
        {
            InitialCatalog = DatabaseName,
            ConnectTimeout = 10
        };
        ConnectionString = builder.ConnectionString;

        // Verify connectivity before migrating an isolated test DB (never touches dev/prod DB).
        await using var masterConn = new SqlConnection(BaseServerConnectionString);
        await masterConn.OpenAsync();

        var factory = CreateFactory();
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        try
        {
            SqlConnection.ClearAllPools();
            await using var masterConn = new SqlConnection(BaseServerConnectionString);
            await masterConn.OpenAsync();
            await using var cmd = masterConn.CreateCommand();
            cmd.CommandText = $"""
                IF DB_ID(N'{DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{DatabaseName}];
                END
                """;
            await cmd.ExecuteNonQueryAsync();
        }
        catch
        {
            // Best-effort cleanup of isolated test database.
        }
    }

    private sealed class TestDbContextFactory(DbContextOptions<StarMultimediaDbContext> options)
        : IDbContextFactory<StarMultimediaDbContext>
    {
        public StarMultimediaDbContext CreateDbContext() => new(options);
    }
}

public class Phase3PersistenceTests : IClassFixture<SqlServerTestDatabaseFixture>
{
    private readonly SqlServerTestDatabaseFixture _fixture;

    public Phase3PersistenceTests(SqlServerTestDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Migration_CreatesAllTwelveTables_AndEnforcesConstraintsAndConcurrency()
    {
        var factory = _fixture.CreateFactory();
        await using var db = await factory.CreateDbContextAsync();

        var tableNames = await db.Database
            .SqlQueryRaw<string>("SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE' AND TABLE_NAME <> '__EFMigrationsHistory'")
            .ToListAsync();

        var expected = new[]
        {
            "ApplicationUsers", "CameraSources", "AIModels", "VisionSessions",
            "DetectionZones", "DetectionEvents", "DocumentJobs", "DocumentArtifacts",
            "OCRResults", "ModelBenchmarks", "ApplicationSettings", "AuditEvents"
        };
        foreach (var table in expected)
        {
            Assert.Contains(table, tableNames);
        }

        // Verify unique email + RowVersion optimistic concurrency.
        var user = new ApplicationUser
        {
            Email = $"user-{Guid.NewGuid():N}@star.local",
            DisplayName = "Test User",
            PasswordHash = "hash-placeholder",
            Role = "Operator"
        };
        db.ApplicationUsers.Add(user);
        await db.SaveChangesAsync();

        await using var db2 = await factory.CreateDbContextAsync();
        var userCopy = await db2.ApplicationUsers.SingleAsync(u => u.Id == user.Id);
        user.DisplayName = "Updated By A";
        await db.SaveChangesAsync();

        userCopy.DisplayName = "Updated By B";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task ModelRegistrySeeder_IsIdempotent_AndComputesRealHashesWithoutBinaries()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var apiRoot = Path.Combine(repoRoot, "TDM_MULTIMEDIA DOTNET CORE", "ImgToText");

        var factory = _fixture.CreateFactory();
        await using var db = await factory.CreateDbContextAsync();

        var firstInserted = await ModelRegistrySeeder.SeedAsync(db, apiRoot);
        var secondInserted = await ModelRegistrySeeder.SeedAsync(db, apiRoot);

        Assert.Equal(3, firstInserted);
        Assert.Equal(0, secondInserted);

        var models = await db.AIModels.AsNoTracking().OrderBy(m => m.ModelKey).ToListAsync();
        Assert.Equal(3, models.Count);
        Assert.All(models, m =>
        {
            Assert.False(string.IsNullOrWhiteSpace(m.StoragePath));
            Assert.Equal(64, m.Sha256Hash?.Length);
        });
    }

    [Fact]
    public async Task EntityRelationships_PersistAcrossAllCoreModules()
    {
        var factory = _fixture.CreateFactory();
        await using var db = await factory.CreateDbContextAsync();

        var cam = new CameraSource { Name = "Lobby Cam", SourceType = "Webcam" };
        var zone = new DetectionZone { CameraSource = cam, Name = "Entry", PolygonJson = "[[0,0],[10,0],[10,10]]" };
        var session = new VisionSession { SessionKey = $"rel-{Guid.NewGuid():N}", CameraSource = cam };
        var evt = new DetectionEvent { VisionSession = session, DetectionZone = zone, EventType = "zone_enter", Severity = "Warning", Label = "person", Confidence = 0.91 };
        var job = new DocumentJob { SourceFileName = "inv.png", ContentType = "image/png", StorageKey = "documents/inv.png", SizeBytes = 1234 };
        var ocr = new OCRResult { DocumentJob = job, PageNumber = 1, ExtractedText = "Invoice #42", MeanConfidence = 95.0 };
        var artifact = new DocumentArtifact { DocumentJob = job, ArtifactType = "Pdf", FileName = "inv.pdf", StorageKey = "artifacts/inv.pdf", ContentType = "application/pdf", SizeBytes = 500 };

        db.AddRange(cam, zone, session, evt, job, ocr, artifact);
        await db.SaveChangesAsync();

        var loadedSession = await db.VisionSessions
            .AsNoTracking()
            .Include(s => s.DetectionEvents)
            .SingleAsync(s => s.Id == session.Id);
        Assert.Single(loadedSession.DetectionEvents);

        var loadedJob = await db.DocumentJobs
            .AsNoTracking()
            .Include(j => j.OcrResults)
            .Include(j => j.Artifacts)
            .SingleAsync(j => j.Id == job.Id);
        Assert.Single(loadedJob.OcrResults);
        Assert.Single(loadedJob.Artifacts);
    }

    [Fact]
    public async Task DetectionEventWriter_BatchesAndDrainsGracefullyOnShutdown()
    {
        var factory = _fixture.CreateFactory();
        var sink = new EfCoreDetectionEventBatchSink(factory);
        var opts = Options.Create(new PersistenceOptions
        {
            EventQueue = new EventQueueOptions { Capacity = 512, CriticalCapacity = 128, BatchSize = 40, FlushIntervalMs = 100, ShutdownDrainSeconds = 5 }
        });

        var writer = new DetectionEventWriter(sink, opts, NullLogger<DetectionEventWriter>.Instance);
        await writer.StartAsync(CancellationToken.None);

        var tag = $"batch-{Guid.NewGuid():N}";
        for (var i = 0; i < 120; i++)
        {
            Assert.True(writer.TryEnqueue(new DetectionEvent
            {
                EventType = tag,
                Severity = i % 10 == 0 ? "Warning" : "Info",
                Label = "person",
                Confidence = 0.85,
                OccurredAtUtc = DateTime.UtcNow
            }));
        }

        await writer.StopAsync(CancellationToken.None);
        var metrics = writer.GetMetrics();

        Assert.Equal(120, metrics.EnqueuedEvents);
        Assert.Equal(120, metrics.PersistedEvents);
        Assert.Equal(0, metrics.QueueDepth);
        Assert.True(metrics.TotalBatches >= 3);

        await using var db = await factory.CreateDbContextAsync();
        var count = await db.DetectionEvents.AsNoTracking().CountAsync(e => e.EventType == tag);
        Assert.Equal(120, count);
    }

    [Fact]
    public async Task DetectionEventWriter_OverflowPolicy_DropsInfo_PrioritizesCritical()
    {
        var blocker = new TaskCompletionSource();
        var sink = new BlockingSink(blocker.Task);
        var opts = Options.Create(new PersistenceOptions
        {
            EventQueue = new EventQueueOptions { Capacity = 2, CriticalCapacity = 2, BatchSize = 10, FlushIntervalMs = 50, ShutdownDrainSeconds = 5 }
        });

        var writer = new DetectionEventWriter(sink, opts, NullLogger<DetectionEventWriter>.Instance);
        // Do not start background worker so channels stay deterministically full.
        Assert.True(writer.TryEnqueue(new DetectionEvent { EventType = "e1", Severity = "Info" }));
        Assert.True(writer.TryEnqueue(new DetectionEvent { EventType = "e2", Severity = "Info" }));
        Assert.False(writer.TryEnqueue(new DetectionEvent { EventType = "e3-dropped", Severity = "Info" }));
        Assert.True(writer.TryEnqueue(new DetectionEvent { EventType = "c1", Severity = "Critical" }));
        Assert.True(writer.TryEnqueue(new DetectionEvent { EventType = "c2", Severity = "Warning" }));
        Assert.False(writer.TryEnqueue(new DetectionEvent { EventType = "c3-dropped", Severity = "Critical" }));

        var metrics = writer.GetMetrics();
        Assert.Equal(1, metrics.DroppedInfoEvents);
        Assert.Equal(1, metrics.DroppedCriticalEvents);
        Assert.Equal(2, metrics.QueueDepth);
        Assert.Equal(2, metrics.CriticalQueueDepth);
        Assert.Equal(DetectionEventWriter.PolicyName, metrics.OverflowPolicy);

        blocker.SetResult();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task DetectionEventWriter_RetriesTransientFailures_BeforeSucceeding()
    {
        var flakySink = new FlakySink(failCount: 2);
        var opts = Options.Create(new PersistenceOptions
        {
            EventQueue = new EventQueueOptions { Capacity = 32, CriticalCapacity = 8, BatchSize = 5, FlushIntervalMs = 50, MaxRetries = 3, RetryBaseDelayMs = 15, ShutdownDrainSeconds = 5 }
        });

        var writer = new DetectionEventWriter(flakySink, opts, NullLogger<DetectionEventWriter>.Instance);
        await writer.StartAsync(CancellationToken.None);
        writer.TryEnqueue(new DetectionEvent { EventType = "retry-test", Severity = "Warning" });
        await Task.Delay(350);
        await writer.StopAsync(CancellationToken.None);

        var metrics = writer.GetMetrics();
        Assert.Equal(3, flakySink.Attempts);
        Assert.Equal(2, metrics.RetryCount);
        Assert.Equal(1, metrics.PersistedEvents);
        Assert.Equal(0, metrics.FailedBatches);
    }

    [Fact]
    public async Task RetentionCleanupService_DeletesInBatches_RespectsCap_AndWritesAudit()
    {
        var factory = _fixture.CreateFactory();
        await using (var db = await factory.CreateDbContextAsync())
        {
            var oldTime = DateTime.UtcNow.AddDays(-60);
            var recentTime = DateTime.UtcNow.AddDays(-5);
            for (var i = 0; i < 6; i++)
            {
                db.DetectionEvents.Add(new DetectionEvent { EventType = "ret-old", Severity = "Info", OccurredAtUtc = oldTime });
            }
            db.DetectionEvents.Add(new DetectionEvent { EventType = "ret-keep", Severity = "Info", OccurredAtUtc = recentTime });
            db.DetectionEvents.Add(new DetectionEvent { EventType = "ret-alert-keep", Severity = "Warning", OccurredAtUtc = oldTime });
            await db.SaveChangesAsync();
        }

        // First run capped at 4 rows to verify safety cap protection.
        var cappedService = new RetentionCleanupService(
            factory,
            Options.Create(new PersistenceOptions
            {
                Retention = new RetentionOptions { DetectionEventInfoDays = 30, DetectionEventAlertDays = 180, AuditEventDays = 365, DocumentArtifactDays = 30, BatchSize = 2, MaxRowsPerRun = 4, MinAllowedRetentionDays = 1 }
            }),
            NullLogger<RetentionCleanupService>.Instance);

        var run1 = await cappedService.RunOnceAsync();
        Assert.Equal(4, run1.DeletedInfoEvents);
        Assert.True(run1.HaltedBySafetyCap);

        // Second run finishes remaining 2 old Info rows while preserving recent Info & Warning alert.
        var run2 = await cappedService.RunOnceAsync();
        Assert.Equal(2, run2.DeletedInfoEvents);
        Assert.False(run2.HaltedBySafetyCap);

        await using (var verify = await factory.CreateDbContextAsync())
        {
            Assert.Equal(0, await verify.DetectionEvents.CountAsync(e => e.EventType == "ret-old"));
            Assert.Equal(1, await verify.DetectionEvents.CountAsync(e => e.EventType == "ret-keep"));
            Assert.Equal(1, await verify.DetectionEvents.CountAsync(e => e.EventType == "ret-alert-keep"));
            Assert.True(await verify.AuditEvents.CountAsync(a => a.Action == "RetentionCleanup") >= 2);
        }

        // Rejects retention < MinAllowedRetentionDays.
        var unsafeService = new RetentionCleanupService(
            factory,
            Options.Create(new PersistenceOptions
            {
                Retention = new RetentionOptions { DetectionEventInfoDays = 0, MinAllowedRetentionDays = 1 }
            }),
            NullLogger<RetentionCleanupService>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => unsafeService.RunOnceAsync());
    }

    private sealed class BlockingSink(Task gate) : IDetectionEventBatchSink
    {
        public Task WriteBatchAsync(IReadOnlyList<DetectionEvent> batch, CancellationToken ct) => gate;
    }

    private sealed class FlakySink(int failCount) : IDetectionEventBatchSink
    {
        private int _remainingFailures = failCount;
        public int Attempts { get; private set; }

        public Task WriteBatchAsync(IReadOnlyList<DetectionEvent> batch, CancellationToken ct)
        {
            Attempts++;
            if (_remainingFailures > 0)
            {
                _remainingFailures--;
                throw new InvalidOperationException("Simulated transient SQL failure.");
            }
            return Task.CompletedTask;
        }
    }
}
