using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.Core.Editing;
using Thermi.Core.Placement;
using Thermi.Core.Settings;

namespace Thermi.MacOS.Overlay;

/// <summary>The host's part in the pointer on the overlays: where it is, a press that holds one, and where each overlay goes.</summary>
internal sealed partial class OverlayHost
{
    private List<PixelRect?> Boxes() => [.. _overlays.Select(overlay => overlay.Box)];

    // The pointer anywhere moves the fade of the overlays that fade near it, and whether each takes it there: a press that
    // comes before thermi heard the move reaches what is under the overlay.
    private void Pointer()
    {
        _parts.Cursor = _screens.Thermi(NSEvent.CurrentMouseLocation);
        var overlays = Settings.Config.Overlays;
        for (var at = 0; at < _overlays.Count && at < overlays.Count; at++)
        {
            _overlays[at].Over(_parts.Cursor);
            _overlays[at].Fade(overlays[at]);
        }

        _trace.Write(TraceEvents.Pointer);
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
