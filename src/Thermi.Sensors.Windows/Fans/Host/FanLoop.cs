using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Reading;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace Thermi.Sensors.Windows.Fans.Host;

/// <summary>
/// The fans' two threads, each the service's own and never the pool's, at the pinned update's priority for as long as they
/// run (docs/adr/0029-a-pinned-update-outranks-any-game.md), so a game starves neither: one steps the fans each second, and
/// the other watches it, giving every fan back once it has not stepped for 5 s. Both wake on the injected clock's timer.
/// </summary>
internal sealed class FanLoop : IDisposable
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly AutoResetEvent _stepDue = new(false);
    private readonly AutoResetEvent _watchDue = new(false);
    private readonly ManualResetEventSlim _stop = new();
    private readonly ITimer _timer;
    private readonly Thread[] _threads;

    // A step or a watch that throws hands its error to failed, which says it; the next second runs as any other.
    public FanLoop(TimeProvider time, Action step, Action watch, Action<Exception> failed)
    {
        _threads =
        [
            new Thread(() => Loop(_stepDue, step, failed)) { IsBackground = true, Name = "thermi fans" },
            new Thread(() => Loop(_watchDue, watch, failed)) { IsBackground = true, Name = "thermi fans' watch" },
        ];
        foreach (var thread in _threads)
        {
            thread.Start();
        }

        _timer = time.CreateTimer(_ => Tick(), null, Second, Second);
    }

    public void Dispose()
    {
        _timer.Dispose();
        _stop.Set();
        foreach (var thread in _threads)
        {
            thread.Join(Second);
        }

        _stop.Dispose();
        _stepDue.Dispose();
        _watchDue.Dispose();
    }

    private void Tick()
    {
        if (!_stop.IsSet)
        {
            _stepDue.Set();
            _watchDue.Set();
        }
    }

    // The fans never end the service: an error is said, and the thread waits for the next second.
    private void Loop(AutoResetEvent due, Action run, Action<Exception> failed)
    {
        var (audio, joined) = ProAudio.Join();
        using var left = audio;
        if (joined == MmcssJoin.Refused)
        {
            _ = SensorPInvoke.SetThreadPriority(SensorPInvoke.GetCurrentThread(), THREAD_PRIORITY.THREAD_PRIORITY_TIME_CRITICAL);
        }

        WaitHandle[] waits = [due, _stop.WaitHandle];
        while (WaitHandle.WaitAny(waits) == 0)
        {
            try
            {
                run();
            }
#pragma warning disable CA1031 // Any error of the fans is theirs alone: the sensors run on.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failed(ex);
            }
        }
    }
}
