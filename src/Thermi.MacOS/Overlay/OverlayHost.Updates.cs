using Thermi.App.Gestures;
using Thermi.MacOS.Updates;

namespace Thermi.MacOS.Overlay;

/// <summary>The host's part in an update: each second, on AppKit's thread, what holds the overlay's hand-over back.</summary>
internal sealed partial class OverlayHost
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Tells <paramref name="updates"/> each second whether the window or a press holds it, until disposed; and gives the
    /// menus its Restart to update, which the open window does as its title bar's would, or else the overlay at once.
    /// </summary>
    public IDisposable Follow(OverlayUpdates updates)
    {
        // About's own line, which the window's restart reads too, so a menu never offers what the window would refuse.
        var about = new AboutUpdates(_parts.Time, _parts.Log);
        _parts.Restart = new UpdateRestart(() => updates.Waits && about.Line().Restart, () => _parts.Window.Restart(updates.HandOverNow));
        return _parts.Time.CreateTimer(
            _ => Post(() => updates.Tick(_parts.Window.WindowOpen, _overlays.Exists(overlay => overlay.Pointer.Pressed))),
            null,
            Second,
            Second);
    }
}
