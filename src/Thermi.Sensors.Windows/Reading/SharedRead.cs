using Thermi.Core.Sensors;

namespace Thermi.Sensors.Windows.Reading;

/// <summary>
/// One read of the sensors for both of its readers, the pipe's clients and the fans: a reader that asks while a read runs,
/// or within <see cref="Fresh"/> of its start, takes that read, so the devices are read once a second whoever asks. One
/// reader giving up never cancels the read the other waits on.
/// </summary>
internal sealed class SharedRead(Func<CancellationToken, Task<Snapshot>> read, TimeProvider time)
{
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(0.5);

    private readonly Lock _lock = new();
    private Task<Snapshot>? _last;
    private long _startedAt;

    public Task<Snapshot> ReadAsync(CancellationToken stop)
    {
        lock (_lock)
        {
            if (_last is not { } last || (last.IsCompleted && (!last.IsCompletedSuccessfully || time.GetElapsedTime(_startedAt) >= Fresh)))
            {
                _startedAt = time.GetTimestamp();
                _last = last = read(CancellationToken.None);
            }

            return last.WaitAsync(stop);
        }
    }
}
