using Thermi.Sensors.Linux.Serving;

namespace Thermi.Sensors.Linux.Fans;

/// <summary>
/// The fans' thread, the service's own and never the pool's, which steps the fans each second, woken by the injected
/// clock's timer, and tells systemd's watchdog after each step that completes: a step that hangs, or steps that keep failing,
/// go silent, and systemd ends the service, whose unit's stop gives the fans back from their marks, and starts it again.
/// Steps that keep failing give every fan back themselves first, once none has completed for <see cref="Silence"/>, as the
/// Windows service's watch does.
/// </summary>
internal sealed class FanLoop : IDisposable
{
    /// <summary>How long the steps may fail, none completing, before every held fan goes back.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly AutoResetEvent _due = new(false);
    private readonly ManualResetEventSlim _stop = new();
    private readonly ITimer _timer;
    private readonly Thread _thread;

    // A step that throws hands its error to failed, which says it; the next second runs as any other, and once none has
    // completed for Silence, each that fails hands back to unstepped.
    public FanLoop(TimeProvider time, Action step, Action<Exception> failed, Action unstepped)
    {
        _thread = new Thread(() => Loop(time, step, failed, unstepped)) { IsBackground = true, Name = "thermi fans" };
        _thread.Start();
        _timer = time.CreateTimer(_ => Tick(), null, Second, Second);
    }

    public void Dispose()
    {
        _timer.Dispose();
        _stop.Set();
        _thread.Join(Second);
        _stop.Dispose();
        _due.Dispose();
    }

    private void Tick()
    {
        if (!_stop.IsSet)
        {
            _due.Set();
        }
    }

    private void Loop(TimeProvider time, Action step, Action<Exception> failed, Action unstepped)
    {
        WaitHandle[] waits = [_due, _stop.WaitHandle];
        var completed = time.GetTimestamp();
        while (WaitHandle.WaitAny(waits) == 0)
        {
            // The second the step ran for, read before it: the clock may move on before a slow step returns.
            var stepping = time.GetTimestamp();
            try
            {
                step();
                completed = stepping;
                Systemd.Notify("WATCHDOG=1");
            }
#pragma warning disable CA1031 // Any error of the fans is theirs alone: the sensors run on.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failed(ex);
                if (time.GetElapsedTime(completed) > Silence)
                {
                    GiveBack(unstepped, failed);
                }
            }
        }
    }

    private static void GiveBack(Action unstepped, Action<Exception> failed)
    {
        try
        {
            unstepped();
        }
#pragma warning disable CA1031 // A give-back that fails is said; the unit's stop gives the fans back from their marks.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            failed(ex);
        }
    }
}
