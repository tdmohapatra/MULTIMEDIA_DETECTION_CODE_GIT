using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using STAR.Application.Abstractions;
using STAR.Domain.Entities;

namespace STAR.Infrastructure.Persistence;

public interface IDetectionEventBatchSink
{
    Task WriteBatchAsync(IReadOnlyList<DetectionEvent> batch, CancellationToken ct);
}

public sealed class EfCoreDetectionEventBatchSink : IDetectionEventBatchSink
{
    private readonly IDbContextFactory<StarMultimediaDbContext> _dbFactory;

    public EfCoreDetectionEventBatchSink(IDbContextFactory<StarMultimediaDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task WriteBatchAsync(IReadOnlyList<DetectionEvent> batch, CancellationToken ct)
    {
        if (batch.Count == 0)
            return;

        await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.DetectionEvents.AddRange(batch);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Bounded, non-blocking, severity-aware asynchronous DetectionEvent writer.
///
/// Overflow Policy: "SeverityAwareDropInfo"
/// - Primary channel (bounded, default 2048) accepts all events via TryWrite (never blocks inference).
/// - When primary is full:
///     * Info events are dropped immediately and counted in DroppedInfoEvents (periodic warning log).
///     * Warning/Critical events route to a dedicated bounded critical overflow channel (default 512).
///     * If even the critical channel is full, DroppedCriticalEvents increments and LogError fires
///       (important events are NEVER silently discarded).
/// </summary>
public sealed class DetectionEventWriter : BackgroundService, IDetectionEventWriter
{
    public const string PolicyName = "SeverityAwareDropInfo";

    private readonly IDetectionEventBatchSink _sink;
    private readonly EventQueueOptions _options;
    private readonly ILogger<DetectionEventWriter> _logger;
    private readonly Channel<DetectionEvent> _primaryChannel;
    private readonly Channel<DetectionEvent> _criticalChannel;

    private int _primaryDepth;
    private int _criticalDepth;
    private long _enqueuedEvents;
    private long _persistedEvents;
    private long _totalBatches;
    private long _droppedInfoEvents;
    private long _droppedCriticalEvents;
    private long _failedBatches;
    private long _droppedAfterRetryEvents;
    private long _retryCount;
    private double _lastEnqueueLatencyUs;
    private double _lastBatchDurationMs;
    private long _lastInfoDropWarnTicks;
    private CancellationTokenSource? _drainCts;
    private volatile bool _draining;

    public DetectionEventWriter(
        IDetectionEventBatchSink sink,
        IOptions<PersistenceOptions> options,
        ILogger<DetectionEventWriter> logger)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _options = options?.Value?.EventQueue ?? new EventQueueOptions();
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        var primaryCap = Math.Max(1, _options.Capacity);
        var criticalCap = Math.Max(1, _options.CriticalCapacity);

        _primaryChannel = Channel.CreateBounded<DetectionEvent>(new BoundedChannelOptions(primaryCap)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

        _criticalChannel = Channel.CreateBounded<DetectionEvent>(new BoundedChannelOptions(criticalCap)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public bool TryEnqueue(DetectionEvent detectionEvent)
    {
        ArgumentNullException.ThrowIfNull(detectionEvent);
        var startTicks = Stopwatch.GetTimestamp();

        if (_primaryChannel.Writer.TryWrite(detectionEvent))
        {
            Interlocked.Increment(ref _primaryDepth);
            Interlocked.Increment(ref _enqueuedEvents);
            Volatile.Write(ref _lastEnqueueLatencyUs, Stopwatch.GetElapsedTime(startTicks).TotalMicroseconds);
            return true;
        }

        var isElevated = string.Equals(detectionEvent.Severity, "Warning", StringComparison.OrdinalIgnoreCase)
            || string.Equals(detectionEvent.Severity, "Critical", StringComparison.OrdinalIgnoreCase)
            || string.Equals(detectionEvent.Severity, "Alert", StringComparison.OrdinalIgnoreCase);

        if (isElevated)
        {
            if (_criticalChannel.Writer.TryWrite(detectionEvent))
            {
                Interlocked.Increment(ref _criticalDepth);
                Interlocked.Increment(ref _enqueuedEvents);
                Volatile.Write(ref _lastEnqueueLatencyUs, Stopwatch.GetElapsedTime(startTicks).TotalMicroseconds);
                return true;
            }

            var critDrops = Interlocked.Increment(ref _droppedCriticalEvents);
            _logger.LogError(
                "DetectionEvent critical overflow queue full; rejected {Severity} event {EventType}. TotalCriticalDropped={Total}",
                detectionEvent.Severity, detectionEvent.EventType, critDrops);
            Volatile.Write(ref _lastEnqueueLatencyUs, Stopwatch.GetElapsedTime(startTicks).TotalMicroseconds);
            return false;
        }

        var infoDrops = Interlocked.Increment(ref _droppedInfoEvents);
        var nowTicks = Stopwatch.GetTimestamp();
        var prevWarnTicks = Interlocked.Read(ref _lastInfoDropWarnTicks);
        if (prevWarnTicks == 0 || Stopwatch.GetElapsedTime(prevWarnTicks, nowTicks).TotalSeconds >= 5)
        {
            Interlocked.Exchange(ref _lastInfoDropWarnTicks, nowTicks);
            _logger.LogWarning(
                "DetectionEvent primary queue full ({Capacity}); dropping Info events. TotalInfoDropped={Total}",
                _options.Capacity, infoDrops);
        }

        Volatile.Write(ref _lastEnqueueLatencyUs, Stopwatch.GetElapsedTime(startTicks).TotalMicroseconds);
        return false;
    }

    public EventWriterMetrics GetMetrics() => new(
        QueueDepth: Math.Max(0, Volatile.Read(ref _primaryDepth)),
        CriticalQueueDepth: Math.Max(0, Volatile.Read(ref _criticalDepth)),
        EnqueuedEvents: Interlocked.Read(ref _enqueuedEvents),
        PersistedEvents: Interlocked.Read(ref _persistedEvents),
        TotalBatches: Interlocked.Read(ref _totalBatches),
        DroppedInfoEvents: Interlocked.Read(ref _droppedInfoEvents),
        DroppedCriticalEvents: Interlocked.Read(ref _droppedCriticalEvents),
        FailedBatches: Interlocked.Read(ref _failedBatches),
        DroppedAfterRetryEvents: Interlocked.Read(ref _droppedAfterRetryEvents),
        RetryCount: Interlocked.Read(ref _retryCount),
        LastEnqueueLatencyUs: Volatile.Read(ref _lastEnqueueLatencyUs),
        LastBatchDurationMs: Volatile.Read(ref _lastBatchDurationMs),
        OverflowPolicy: PolicyName);

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _primaryChannel.Writer.TryComplete();
        _criticalChannel.Writer.TryComplete();

        var drainSeconds = Math.Max(1, _options.ShutdownDrainSeconds);
        _drainCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _drainCts.CancelAfter(TimeSpan.FromSeconds(drainSeconds));
        _draining = true;

        try
        {
            await base.StopAsync(_drainCts.Token).ConfigureAwait(false);

            // Fallback drain in case ExecuteAsync was cancelled before starting on a busy host.
            var batchSize = Math.Max(1, _options.BatchSize);
            var leftover = new List<DetectionEvent>(batchSize);
            while (true)
            {
                DrainAvailable(leftover, batchSize);
                if (leftover.Count == 0) break;
                await FlushBatchWithRetryAsync(leftover, _drainCts.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            _drainCts.Dispose();
            _drainCts = null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batchSize = Math.Max(1, _options.BatchSize);
        var flushInterval = TimeSpan.FromMilliseconds(Math.Max(25, _options.FlushIntervalMs));
        var buffer = new List<DetectionEvent>(batchSize);

        while (true)
        {
            DrainAvailable(buffer, batchSize);

            if (buffer.Count >= batchSize)
            {
                await FlushBatchWithRetryAsync(buffer, CurrentFlushToken()).ConfigureAwait(false);
                continue;
            }

            if (buffer.Count > 0)
            {
                if (!stoppingToken.IsCancellationRequested && !_draining)
                {
                    await Task.Delay(flushInterval, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default).ConfigureAwait(false);
                    DrainAvailable(buffer, batchSize);
                }
                await FlushBatchWithRetryAsync(buffer, CurrentFlushToken()).ConfigureAwait(false);
                continue;
            }

            if (_primaryChannel.Reader.Completion.IsCompleted && _criticalChannel.Reader.Completion.IsCompleted)
            {
                break;
            }

            if (stoppingToken.IsCancellationRequested || _draining)
            {
                DrainAvailable(buffer, batchSize);
                if (buffer.Count > 0)
                {
                    await FlushBatchWithRetryAsync(buffer, CurrentFlushToken()).ConfigureAwait(false);
                }
                break;
            }

            try
            {
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                waitCts.CancelAfter(flushInterval);

                var critWait = _criticalChannel.Reader.WaitToReadAsync(waitCts.Token).AsTask();
                var primWait = _primaryChannel.Reader.WaitToReadAsync(waitCts.Token).AsTask();
                await Task.WhenAny(critWait, primWait).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Loop handles flush or graceful shutdown drain.
            }
        }
    }

    private CancellationToken CurrentFlushToken() => _drainCts?.Token ?? CancellationToken.None;

    private void DrainAvailable(List<DetectionEvent> buffer, int batchSize)
    {
        while (buffer.Count < batchSize && _criticalChannel.Reader.TryRead(out var crit))
        {
            Interlocked.Decrement(ref _criticalDepth);
            buffer.Add(crit);
        }

        while (buffer.Count < batchSize && _primaryChannel.Reader.TryRead(out var prim))
        {
            Interlocked.Decrement(ref _primaryDepth);
            buffer.Add(prim);
        }
    }

    private async Task FlushBatchWithRetryAsync(List<DetectionEvent> buffer, CancellationToken ct)
    {
        if (buffer.Count == 0)
            return;

        var snapshot = buffer.ToArray();
        buffer.Clear();

        var maxRetries = Math.Max(0, _options.MaxRetries);
        var baseDelayMs = Math.Max(10, _options.RetryBaseDelayMs);
        var sw = Stopwatch.StartNew();

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            try
            {
                await _sink.WriteBatchAsync(snapshot, ct).ConfigureAwait(false);
                sw.Stop();
                Interlocked.Add(ref _persistedEvents, snapshot.Length);
                Interlocked.Increment(ref _totalBatches);
                Volatile.Write(ref _lastBatchDurationMs, sw.Elapsed.TotalMilliseconds);
                return;
            }
            catch (Exception ex) when (attempt < maxRetries && !ct.IsCancellationRequested)
            {
                Interlocked.Increment(ref _retryCount);
                var delayMs = baseDelayMs * (int)Math.Pow(3, attempt);
                _logger.LogWarning(ex,
                    "DetectionEvent batch insert failed (attempt {Attempt}/{Max}); retrying in {DelayMs}ms. BatchSize={BatchSize}",
                    attempt + 1, maxRetries + 1, delayMs, snapshot.Length);
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                sw.Stop();
                Interlocked.Increment(ref _failedBatches);
                Interlocked.Add(ref _droppedAfterRetryEvents, snapshot.Length);
                Volatile.Write(ref _lastBatchDurationMs, sw.Elapsed.TotalMilliseconds);
                _logger.LogError(ex,
                    "DetectionEvent batch insert permanently failed after {Attempts} attempt(s). DroppedCount={Count}",
                    attempt + 1, snapshot.Length);
                return;
            }
        }
    }
}
