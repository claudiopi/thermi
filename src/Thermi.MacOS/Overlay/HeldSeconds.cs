using Microsoft.Extensions.Logging;
using Thermi.MacOS.Logging;

namespace Thermi.MacOS.Overlay;

/// <summary>
/// What holds a second back from the overlay, said in the log only when one is late: a reading that reached thermi late,
/// work posted to AppKit's main thread that waited or ran long there, and the garbage collector's pauses meanwhile.
/// </summary>
internal sealed class HeldSeconds(TimeProvider time, ILogger log)
{
    // Past half a second, the next paint is held back enough to show as a late second.
    private static readonly TimeSpan Held = TimeSpan.FromMilliseconds(500);

    // A reading comes each second, so one past a second and a half missed one.
    private static readonly TimeSpan Late = TimeSpan.FromSeconds(1.5);

    private long? _heardAt;

    /// <summary>A reading reached thermi, on the reader's thread.</summary>
    public void Heard()
    {
        var now = time.GetTimestamp();
        if (_heardAt is { } last && time.GetElapsedTime(last, now) is var gap && gap > Late)
        {
            log.ReadingLate(gap.TotalMilliseconds);
        }

        _heardAt = now;
    }

    /// <summary><paramref name="action"/>, said when it waited or ran past half a second on the main thread.</summary>
    public Action Watched(Action action)
    {
        var posted = time.GetTimestamp();
        var paused = GC.GetTotalPauseDuration();
        return () =>
        {
            var ran = time.GetTimestamp();
            action();
            var (waited, took) = (time.GetElapsedTime(posted, ran), time.GetElapsedTime(ran));
            if (waited > Held || took > Held)
            {
                var collected = GC.GetTotalPauseDuration() - paused;
                log.MainThreadHeld(action.Method.Name, waited.TotalMilliseconds, took.TotalMilliseconds, collected.TotalMilliseconds);
            }
        };
    }
}
