using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.Core.Updates;

namespace Thermi.App.Overlay;

/// <summary>
/// When an overlay whose program's files changed under it hands over to them: on Linux, where the system's updater changes
/// them (docs/adr/0019-linux.md), and on a Mac, where the service swaps the app (docs/adr/0036-mac-updates-that-go-back.md).
/// Once a second, once they settled, at the session's quiet moment as Core's rule has it for a version ready on Windows,
/// it ends through <paramref name="quit"/>, once. A desktop supplies the inputs: how long ago a file of the program changed,
/// none for no change; and, asked only where the overlays' own state leaves the moment open, the time since the person's
/// last input and whether the session is locked. Whether the settings window holds the overlay back is the desktop's to say:
/// on Linux it hands over too, as it sees the overlay come back; on a Mac it ends as it closes.
/// </summary>
public sealed class OverlayHandOver(Func<TimeSpan?> sinceChange, Func<(TimeSpan SinceInput, bool Locked)> session, Action quit, ILogger log)
{
    /// <summary>Whether the overlay ended to hand over.</summary>
    public bool HandedOver { get; private set; }

    /// <summary>
    /// The overlay's second, with whether a settings window holds it back, whether a drag is under way and whether every
    /// overlay is hidden.
    /// </summary>
    public void Tick(bool windowOpen, bool dragging, bool allHidden)
    {
        if (HandedOver || sinceChange() is not { } since)
        {
            return;
        }

        var (sinceInput, locked) = windowOpen || dragging || allHidden ? (TimeSpan.Zero, false) : session();
        if (UpdateSchedule.HandsOver(since, new SessionFacts(windowOpen, dragging, sinceInput, locked, allHidden)))
        {
            log.HandingOver();
            HandedOver = true;
            quit();
        }
    }
}
