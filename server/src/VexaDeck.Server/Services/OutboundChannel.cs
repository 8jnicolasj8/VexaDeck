using System.Threading.Channels;

namespace VexaDeck.Server.Services;

internal enum OutboundKind
{
    /// <summary>Welcome, context.changed, config.updated, ack, alert: never dropped.</summary>
    Control,
    /// <summary>Telemetry and media frames: a slow phone skips the backlog instead of queueing it.</summary>
    Telemetry,
}

internal sealed record OutboundFrame(
    string Json,
    OutboundKind Kind,
    string Tag,
    string Corr,
    string DeviceId);

/// <summary>
/// One writer per connection. Control frames are always queued; telemetry is
/// limited to one in flight, so a slow phone loses old sensor frames but never
/// a context change. The signed counter is assigned by the writer, inside the
/// socket write, so wire order and counter order can never disagree (J6).
/// </summary>
internal sealed class OutboundChannel
{
    private readonly Channel<OutboundFrame> _channel = Channel.CreateUnbounded<OutboundFrame>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false, AllowSynchronousContinuations = false });

    private int _telemetryPending;
    private int _depth;
    private long _droppedTelemetry;
    private long _sent;
    private long _controlQueued;

    public int Depth => Volatile.Read(ref _depth);
    public long DroppedTelemetry => Interlocked.Read(ref _droppedTelemetry);
    public long Sent => Interlocked.Read(ref _sent);
    public long ControlQueued => Interlocked.Read(ref _controlQueued);

    /// <summary>Queue one frame. Returns false only when telemetry was skipped.</summary>
    public bool Enqueue(OutboundFrame frame)
    {
        if (frame.Kind == OutboundKind.Telemetry)
        {
            if (Interlocked.CompareExchange(ref _telemetryPending, 1, 0) != 0)
            {
                Interlocked.Increment(ref _droppedTelemetry);
                return false;
            }
        }
        else
        {
            Interlocked.Increment(ref _controlQueued);
        }

        Interlocked.Increment(ref _depth);
        if (!_channel.Writer.TryWrite(frame))
        {
            Interlocked.Decrement(ref _depth);
            if (frame.Kind == OutboundKind.Telemetry) Volatile.Write(ref _telemetryPending, 0);
            return false;
        }
        return true;
    }

    public async IAsyncEnumerable<OutboundFrame> ReadAllAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        await foreach (var frame in _channel.Reader.ReadAllAsync(token))
        {
            Interlocked.Decrement(ref _depth);
            yield return frame;
        }
    }

    /// <summary>Called by the writer once the frame reached the socket.</summary>
    public void MarkSent(OutboundFrame frame)
    {
        Interlocked.Increment(ref _sent);
        if (frame.Kind == OutboundKind.Telemetry) Volatile.Write(ref _telemetryPending, 0);
    }

    public void Complete() => _channel.Writer.TryComplete();
}
