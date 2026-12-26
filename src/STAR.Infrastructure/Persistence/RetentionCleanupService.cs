using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using STAR.Domain.Entities;

namespace STAR.Infrastructure.Persistence;

public sealed record RetentionRunResult(
    int DeletedInfoEvents,
    int DeletedAlertEvents,
    int DeletedAuditEvents,
    int DeletedDocumentArtifacts,
    bool HaltedBySafetyCap,
    double ElapsedMs);

/// <summary>
/// Scheduled batched retention cleanup with safety guardrails:
/// - Rejects retention periods shorter than MinAllowedRetentionDays.
/// - Caps total deleted rows per execution via MaxRowsPerRun to prevent accidental mass wipes.
/// - Writes an AuditEvent summarizing every completed retention run.
/// </summary>
public sealed class RetentionCleanupService : BackgroundService
{
    private readonly IDbContextFactory<StarMultimediaDbContext> _dbFactory;
    private readonly RetentionOptions _options;
    private readonly ILogger<RetentionCleanupService> _logger;

    public RetentionCleanupService(
        IDbContextFactory<StarMultimediaDbContext> dbFactory,
        IOptions<PersistenceOptions> options,
        ILogger<RetentionCleanupService> logger)
    {
        _dbFactory = dbFactory;
        _options = options?.Value?.Retention ?? new RetentionOptions();
        _logger = logger;
    }

    public async Task<RetentionRunResult> RunOnceAsync(DateTime? nowUtc = null, CancellationToken ct = default)
    {
        ValidateRetentionDays();

        var reference = nowUtc ?? DateTime.UtcNow;
        var batchSize = Math.Clamp(_options.BatchSize, 1, 10_000);
        var maxRows = Math.Max(1, _options.MaxRowsPerRun);
        var remainingBudget = maxRows;
        var halted = false;
        var sw = Stopwatch.StartNew();

        await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

        var infoCutoff = reference.AddDays(-_options.DetectionEventInfoDays);
        var alertCutoff = reference.AddDays(-_options.DetectionEventAlertDays);
        var auditCutoff = reference.AddDays(-_options.AuditEventDays);

        var deletedInfo = await DeleteBatchedAsync(
            remainingBudget,
            batchSize,
            take => db.DetectionEvents
                .Where(e => e.Severity == "Info" && e.OccurredAtUtc < infoCutoff)
                .OrderBy(e => e.Id)
                .Take(take)
                .ExecuteDeleteAsync(ct),
            ct).ConfigureAwait(false);
        remainingBudget -= deletedInfo;
        if (remainingBudget <= 0) halted = true;

        var deletedAlerts = 0;
        if (!halted)
        {
            deletedAlerts = await DeleteBatchedAsync(
                remainingBudget,
                batchSize,
                take => db.DetectionEvents
                    .Where(e => e.Severity != "Info" && e.OccurredAtUtc < alertCutoff)
                    .OrderBy(e => e.Id)
                    .Take(take)
                    .ExecuteDeleteAsync(ct),
                ct).ConfigureAwait(false);
            remainingBudget -= deletedAlerts;
            if (remainingBudget <= 0) halted = true;
        }

        var deletedAudit = 0;
        if (!halted)
        {
            deletedAudit = await DeleteBatchedAsync(
                remainingBudget,
                batchSize,
                take => db.AuditEvents
                    .Where(a => a.OccurredAtUtc < auditCutoff)
                    .OrderBy(a => a.Id)
                    .Take(take)
                    .ExecuteDeleteAsync(ct),
                ct).ConfigureAwait(false);
            remainingBudget -= deletedAudit;
            if (remainingBudget <= 0) halted = true;
        }

        var deletedArtifacts = 0;
        if (!halted)
        {
            var artifactCutoff = reference.AddDays(-_options.DocumentArtifactDays);
            deletedArtifacts = await DeleteBatchedAsync(
                remainingBudget,
                batchSize,
                take => db.DocumentArtifacts
                    .Where(a => (a.ExpiresAtUtc != null && a.ExpiresAtUtc < reference) || a.CreatedAtUtc < artifactCutoff)
                    .OrderBy(a => a.CreatedAtUtc)
                    .Take(take)
                    .ExecuteDeleteAsync(ct),
                ct).ConfigureAwait(false);
            remainingBudget -= deletedArtifacts;
            if (remainingBudget <= 0) halted = true;
        }

        sw.Stop();
        var result = new RetentionRunResult(deletedInfo, deletedAlerts, deletedAudit, deletedArtifacts, halted, sw.Elapsed.TotalMilliseconds);

        db.AuditEvents.Add(new AuditEvent
        {
            Action = "RetentionCleanup",
            ResourceType = "Database",
            Outcome = halted ? "CappedBySafetyLimit" : "Success",
            OccurredAtUtc = reference,
            DetailsJson = JsonSerializer.Serialize(new
            {
                result.DeletedInfoEvents,
                result.DeletedAlertEvents,
                result.DeletedAuditEvents,
                result.DeletedDocumentArtifacts,
                result.HaltedBySafetyCap,
                maxRowsPerRun = maxRows,
                elapsedMs = Math.Round(result.ElapsedMs, 2)
            })
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        _logger.LogInformation(
            "Retention cleanup completed in {ElapsedMs:F1}ms: Info={Info}, Alerts={Alerts}, Audit={Audit}, Artifacts={Artifacts}, Halted={Halted}",
            result.ElapsedMs, deletedInfo, deletedAlerts, deletedAudit, deletedArtifacts, halted);

        return result;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("Retention cleanup background service disabled by configuration.");
            return;
        }

        var interval = TimeSpan.FromMinutes(Math.Max(15, _options.IntervalMinutes));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(ct: stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Retention cleanup execution failed.");
            }

            await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
        }
    }

    private void ValidateRetentionDays()
    {
        var minDays = Math.Max(1, _options.MinAllowedRetentionDays);
        if (_options.DetectionEventInfoDays < minDays
            || _options.DetectionEventAlertDays < minDays
            || _options.AuditEventDays < minDays
            || _options.DocumentArtifactDays < minDays)
        {
            throw new InvalidOperationException(
                $"Retention policy rejected: all retention durations must be >= {minDays} day(s) to prevent accidental mass deletion.");
        }
    }

    private static async Task<int> DeleteBatchedAsync(
        int budget,
        int batchSize,
        Func<int, Task<int>> deleteChunk,
        CancellationToken ct)
    {
        var total = 0;
        while (total < budget && !ct.IsCancellationRequested)
        {
            var chunkSize = Math.Min(batchSize, budget - total);
            var deleted = await deleteChunk(chunkSize).ConfigureAwait(false);
            total += deleted;
            if (deleted < chunkSize)
                break;
        }
        return total;
    }
}
