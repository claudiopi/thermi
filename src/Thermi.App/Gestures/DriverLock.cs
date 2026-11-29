using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Tray;

namespace Thermi.App.Gestures;

/// <summary>What a press let go of on an overlay was to the lock.</summary>
internal enum LockClick
{
    /// <summary>No click on a lock: a drag, a click elsewhere, or on a click-through overlay.</summary>
    NotTheLock,

    /// <summary>A click before the lock's tooltip showed: the host shows it at once, for about half a minute, and nothing installs.</summary>
    Warned,

    /// <summary>A click the lock takes: it installs, unless a second click makes it a double-click, or a click does nothing now.</summary>
    Taken,
}

/// <summary>
/// The lock an overlay shows in place of a value the driver would read, on every OS whose host offers the driver: a click
/// on it runs <paramref name="fix"/>, the host's own, the one the window's bar runs behind its one prompt, which takes
/// nothing from the overlay but the window its prompt belongs to, the host's handle of the overlay clicked, taken on the
/// host's thread as the click is handled. It waits out <paramref name="doubleClick"/>, since a double-click there opens the
/// window, as on any value. While the fix runs the lock is dimmed and further clicks do nothing; refused, the lock says so
/// and a click tries again; installed for Windows to load once it restarts, the lock says so and a click does nothing, as
/// it would only install the driver again. Its tooltip is the one warning before a kernel driver comes
/// (docs/adr/0022-the-installer-brings-the-driver.md), so only <see cref="TipShown"/> lets a click install: one before the
/// tooltip showed in this hover, as a quick click or a touch's tap, asks the host to show it and installs nothing, and a
/// tooltip that cannot show keeps the lock warning, while the window's bar still offers the fix; failed,
/// <see cref="TakeFailure"/> gives the end once, for thermi's icon to tell. Its run ends off the host's thread, so its
/// state is held under a lock and <paramref name="changed"/> must ask for a paint from any thread.
/// </summary>
internal sealed class DriverLock(TimeProvider time, TimeSpan doubleClick, Func<nint, Task<DriverInstall>> fix, Action changed)
{
    private readonly Lock _held = new();
    private DriverFixState _state;
    private DriverInstall? _failed;

    // Which click the wait for a second one belongs to; a double-click or a newer click forgets it.
    private long _click;

    // The overlay, by its handle, and the lock whose tooltip showed while the pointer has been on it, or null.
    private (nint Owner, string Item)? _warned;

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
    /// A press on <paramref name="on"/> of the overlay <paramref name="owner"/>, let go at <paramref name="cursor"/>: a click
    /// on the lock, which never left the drag distance, the lock takes, so it selects nothing else, and warns first where its
    /// tooltip has not shown. An overlay with click-through on takes no click, and a drag from the lock moves the overlay,
    /// as from any value. The fix's prompt is <paramref name="owner"/>'s.
    /// </summary>
    public LockClick Released(OverlayConfig overlay, OverlayItem? on, Press press, Position cursor, DragDistance distance, nint owner)
    {
        if (on?.Lock is null || overlay.ClickThrough || Snaps.Dragged(press, cursor, distance, locked: false) is not null)
        {
            return LockClick.NotTheLock;
        }

        long click;
        lock (_held)
        {
            if (_state is DriverFixState.Running or DriverFixState.RestartWindows)
            {
                return LockClick.Taken;
            }

            click = ++_click;
            if (_warned != (owner, on.Id))
            {
                return LockClick.Warned;
            }
        }

        Pending = RunAsync(click, owner);
        return LockClick.Taken;
    }

    /// <summary>A tooltip of <paramref name="owner"/> showed over <paramref name="on"/>: on a lock, its warning was seen.</summary>
    public void TipShown(nint owner, OverlayItem? on)
    {
        lock (_held)
        {
            _warned = on is { Lock: not null } ? (owner, on.Id) : _warned;
        }
    }

    /// <summary>The pointer on <paramref name="item"/> of <paramref name="owner"/>, or off its values: off the lock, its hover ends.</summary>
    public void Pointed(nint owner, string? item)
    {
        lock (_held)
        {
            if (_warned is { } warned && (warned.Owner == owner ? warned.Item != item : item is not null))
            {
                _warned = null;
            }
        }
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

    private async Task RunAsync(long click, nint owner)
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
        var end = await Ended(owner).ConfigureAwait(false);
        lock (_held)
        {
            _state = end switch
            {
                DriverInstall.Refused => DriverFixState.Refused,
                DriverInstall.RestartWindows => DriverFixState.RestartWindows,
                DriverInstall.Installed or DriverInstall.NotInstalled or _ => DriverFixState.Offered,
            };
            _failed = end is DriverInstall.NotInstalled or DriverInstall.RestartWindows ? end : null;
        }

        changed();
    }

    private async Task<DriverInstall> Ended(nint owner)
    {
        try
        {
            return await fix(owner).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A fix that throws installed nothing, which the lock offers again and thermi's icon tells.
        catch (Exception)
#pragma warning restore CA1031
        {
            return DriverInstall.NotInstalled;
        }
    }
}
