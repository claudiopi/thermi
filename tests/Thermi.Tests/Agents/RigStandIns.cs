using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Tray;

namespace Thermi.Tests.Agents;

/// <summary>
/// The service as a recording plays it: each connection gets the snapshots in order, at once or, with <paramref name="pace"/>,
/// one a second on that clock as the pipe sends them, then waits; with none, it reads nothing, in the state it is given.
/// </summary>
internal sealed class RecordedFeed(
    IReadOnlyList<Snapshot> snapshots,
    ServiceState state = ServiceState.Running,
    bool taken = false,
    TimeProvider? pace = null) : ISensorFeed
{
    public event EventHandler? Received;

    public Snapshot? Latest { get; private set; }

    public ServiceState State => Latest is null ? state : ServiceState.Running;

    public bool Taken => taken;

    public bool PipeDenied => false;

    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            foreach (var snapshot in snapshots)
            {
                Latest = snapshot;
                Received?.Invoke(this, EventArgs.Empty);
                if (pace is not null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), pace, stop);
                }
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, stop);
        }
        catch (OperationCanceledException)
        {
            // The connection ends as its reader hangs up.
        }
    }
}

/// <summary>
/// A stdin whoever started the command keeps open and never writes, as an agent's tool keeps it, whose read Windows cannot
/// cancel once begun, so nothing but the command's own end ends a watch.
/// </summary>
internal sealed class HeldStdin : Stream
{
    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Only read asynchronously.");

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(Never());

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Never();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private static async Task<int> Never()
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, CancellationToken.None);
        return 0;
    }
}
