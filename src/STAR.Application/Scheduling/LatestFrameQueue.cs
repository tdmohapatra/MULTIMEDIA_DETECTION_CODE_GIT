using System.Diagnostics;
using System.Threading.Channels;

namespace STAR.Application.Scheduling;

public sealed record QueuedItem<T>(T Payload, long EnqueuedTicks);

public sealed record DequeuedItem<T>(T Payload, double QueueWaitMs);

/// <summary>
/// Bounded single-slot latest-frame queue for real-time camera streams.
/// Guarantees at most 1 pending frame per camera; when a newer frame arrives before
/// the worker consumes the pending one, the stale frame is dropped and counted.
/// </summary>
public sealed class LatestFrameQueue<T>
{
    private readonly Channel<QueuedItem<T>> _channel;
    private long _droppedCount;
    private int _pendingApprox;

    public LatestFrameQueue(int capacity = 1)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be at least 1.");

        Capacity = capacity;
        _channel = Channel.CreateBounded<QueuedItem<T>>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        }, droppedItem =>
        {
            Interlocked.Increment(ref _droppedCount);
            Interlocked.Decrement(ref _pendingApprox);
        });
    }

    public int Capacity { get; }
    public long DroppedCount => Interlocked.Read(ref _droppedCount);
    public int PendingCount => Math.Max(0, Volatile.Read(ref _pendingApprox));

    public bool TryEnqueue(T payload)
    {
        Interlocked.Increment(ref _pendingApprox);
        if (_channel.Writer.TryWrite(new QueuedItem<T>(payload, Stopwatch.GetTimestamp())))
        {
            return true;
        }

        Interlocked.Decrement(ref _pendingApprox);
        return false;
    }

    public async ValueTask<DequeuedItem<T>> DequeueAsync(CancellationToken ct = default)
    {
        var item = await _channel.Reader.ReadAsync(ct).ConfigureAwait(false);
        Interlocked.Decrement(ref _pendingApprox);
        var waitMs = Stopwatch.GetElapsedTime(item.EnqueuedTicks).TotalMilliseconds;
        return new DequeuedItem<T>(item.Payload, waitMs);
    }

    public bool TryDequeue(out DequeuedItem<T>? item)
    {
        if (_channel.Reader.TryRead(out var queued))
        {
            Interlocked.Decrement(ref _pendingApprox);
            var waitMs = Stopwatch.GetElapsedTime(queued.EnqueuedTicks).TotalMilliseconds;
            item = new DequeuedItem<T>(queued.Payload, waitMs);
            return true;
        }

        item = null;
        return false;
    }

    public void Complete() => _channel.Writer.TryComplete();
}
