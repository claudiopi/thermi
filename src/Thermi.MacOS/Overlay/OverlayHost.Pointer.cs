using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.Core.Editing;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Logging;

namespace Thermi.MacOS.Overlay;

/// <summary>The host's part in the pointer on the overlays: where it is, a press that holds one, and where each overlay goes.</summary>
internal sealed partial class OverlayHost
{
    private List<PixelRect?> Boxes() => [.. _overlays.Select(overlay => overlay.Box)];

    // The pointer anywhere moves the fade of the overlays that fade near it, and whether each takes it there: a press that
    // comes before thermi heard the move reaches what is under the overlay. A pointer read where it lay still is no move, for
    // a tooltip.
    private void Pointer(bool moved = true)
    {
        _parts.Cursor = _screens.Thermi(NSEvent.CurrentMouseLocation);
        var overlays = Settings.Config.Overlays;
        var takes = false;
        for (var at = 0; at < _overlays.Count && at < overlays.Count; at++)
        {
            _overlays[at].Over(_parts.Cursor, moved);
            _overlays[at].Fade(overlays[at]);
            takes |= _trace.On && NSApplication.SharedApplication.WindowWithWindowNumber((nint)_overlays[at].Window) is { IgnoresMouseEvents: false };
        }

        var about = _parts.Cursor is { } cursor ? string.Create(CultureInfo.InvariantCulture, $"{cursor.X},{cursor.Y}{(takes ? " takes" : "")}") : null;
        _trace.Write(TraceEvents.Pointer, about);
    }

    // A press another app took over an overlay's box, as it does between the pills: whether the overlay let it through, and
    // what the window server had at the pointer, for a log that says why a press missed the overlay.
    private void PressedElsewhere(CGPoint at)
    {
        var cursor = _screens.Thermi(at);
        var over = _overlays.FindIndex(overlay => overlay.Box is { } box && box.Contains(cursor));
        if (over < 0 || !_parts.Log.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        var through = NSApplication.SharedApplication.WindowWithWindowNumber((nint)_overlays[over].Window)?.IgnoresMouseEvents ?? true;
        var windows = WindowServer.Windows().Where(window => window.Bounds.Contains(cursor))
            .Select(window => string.Create(CultureInfo.InvariantCulture, $"level {window.Level} of {window.OwnerName} ({window.Owner})"));
        var said = string.Join(", ", windows);
        _parts.Log.PressedElsewhere(over + 1, through, said);
    }

    private void Escaped()
    {
        if (_overlays.Exists(overlay => overlay.Pointer.Pressed))
        {
            Log.Escaped();
        }

        _overlays.ForEach(overlay => overlay.Pointer.Cancel());
    }

    // A press began or ended: every overlay's tooltips wait, as the pointer's moves reach them all.
    private void Held(bool held)
    {
        _press.Holding(held);
        var pressed = _overlays.Exists(overlay => overlay.Pointer.Pressed);
        _overlays.ForEach(overlay => overlay.Tips.Quiet(Hush.Press, pressed));
    }

    // The others measured as they show now, each as its painter fits it beside the rest on its taskbar.
    private EditResult Settle(ThermiConfig before, ThermiConfig after)
    {
        var scene = SceneOf(after);
        return TaskbarRow.Settled(before, after, _screens.Screens, Boxes(), (at, room) => Placed(scene, at, after.Overlays[at], room));
    }

    private PixelRect Placed(OverlayPaint scene, int at, OverlayConfig overlay, Func<(int Width, int Height), int?>? room = null)
    {
        var (width, height) = at < _overlays.Count ? _overlays[at].Measure(scene, overlay, room) : (0, 0);
        var place = Snaps.Locate(overlay, _screens.Screens, width, height) ?? new Position(0, 0);
        return new PixelRect(place.X, place.Y, place.X + width, place.Y + height);
    }
}
