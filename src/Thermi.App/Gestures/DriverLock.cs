using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Tray;

namespace Thermi.App.Gestures;

/// <summary>
/// The lock an overlay shows in place of a value the driver would read, on every OS whose host offers the driver: a click
/// on it runs <paramref name="fix"/>, the host's own, the one the window's bar runs behind its one prompt, which takes
/// nothing from the overlay. It waits out <paramref name="doubleClick"/>, since a double-click there opens the window, as
/// on any value. While the fix runs the lock is dimmed and further clicks do nothing; refused, the lock says so and a click
/// tries again; failed, <see cref="TakeFailure"/> gives the end once, for thermi's icon to tell. Its run ends off the
/// host's thread, so its state is held under a lock and <paramref name="changed"/> must ask for a paint from any thread.
/// </summary>
internal sealed class DriverLock(TimeProvider time, TimeSpan doubleClick, Func<Task<DriverInstall>> fix, Action changed)
{
    private readonly Lock _held = new();
    private DriverFixState _state;
    private DriverInstall? _failed;

    // Which click the wait for a second one belongs to; a double-click or a newer click forgets it.
    private long _click;

    /// <summary>
    /// Whether the fix is thermi installed for everyone now, as in a per-user install (docs/adr/0016-admin-on-demand.md),
    /// until the service is read and the fix is the machine's again.
    /// </summary>
    public Func<bool> ForEveryone { get; init; } = () => false;

    public DriverOffer Offer
    {
        get
        {
            lock (_held)
            {
                return new DriverOffer(ForEveryone(), _state);
            }
        }
    }

    /// <summary>The wait for a second click and the run it starts, which tests await; done while none is owed.</summary>
    internal Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// A press on <paramref name="on"/>, let go at <paramref name="cursor"/>: true when it was a click on the lock, which never
    /// left the drag distance, and the lock takes it, so it selects nothing else. An overlay with click-through on takes no
    /// click, and a drag from the lock moves the overlay, as from any value.
    /// </summary>
    public bool Released(OverlayConfig overlay, OverlayItem? on, Press press, Position cursor, DragDistance distance)
    {
        if (on?.Lock is null || overlay.ClickThrough || Snaps.Dragged(press, cursor, distance, locked: false) is not null)
        {
            return false;
        }

        long click;
        lock (_held)
        {
            if (_state == DriverFixState.Running)
            {
                return true;
            }

            click = ++_click;
        }

        Pending = RunAsync(click);
        return true;
    }

    public void DoubleClicked()
    {
        lock (_held)
        {
            _click++;
        }
    }

    /// <summary>How the last run failed, once, or null: a fix that did not install, or a driver that reads once Windows restarts.</summary>
    public DriverInstall? TakeFailure()
    {
        lock (_held)
        {
            var failed = _failed;
            _failed = null;
            return failed;
        }
    }

    private async Task RunAsync(long click)
    {
        await Task.Delay(doubleClick, time).ConfigureAwait(false);
        lock (_held)
        {
            if (click != _click)
            {
                return;
            }

            _state = DriverFixState.Running;
        }

        changed();
        var end = await Ended().ConfigureAwait(false);
        lock (_held)
        {
            _state = end == DriverInstall.Refused ? DriverFixState.Refused : DriverFixState.Offered;
            _failed = end is DriverInstall.NotInstalled or DriverInstall.RestartWindows ? end : null;
        }

        changed();
    }

    private async Task<DriverInstall> Ended()
    {
        try
        {
            return await fix().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A fix that throws installed nothing, which the lock offers again and thermi's icon tells.
        catch (Exception)
#pragma warning restore CA1031
        {
            return DriverInstall.NotInstalled;
        }
    }
}
