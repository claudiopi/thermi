using System.Drawing;
using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Painting;
using Screen = Thermi.Core.Placement.Screen;

namespace Thermi.MacOS.Overlay.Pointer;

/// <summary>
/// What a Mac shows of an overlay's drag: the pill a hold lifted, carried in a panel of its own above the snap marks, drawn
/// at the backing scale of the monitor its corner is over, as the overlays are, and the marks. The pointer says a refused
/// drop as App's <see cref="OverlayPress.Shape"/> says it, which <see cref="OverlayPointer"/> sets after each event.
/// </summary>
internal sealed class DragShow(OverlayParts parts, Func<MacMonitor, Picture>? carried) : IDragShow
{
    private OverlayPanel? _ghost;
    private MacMonitor? _monitor;

    public Size Lift(Position at)
    {
        if (carried is null)
        {
            return Size.Empty;
        }

        var size = Show(at);
        parts.Trace(TraceEvents.Lifted);
        return size;
    }

    public void Carry(Position at)
    {
        if (_ghost is null)
        {
            return;
        }

        var screens = parts.Screens();
        if (screens.At(new PixelRect(at.X, at.Y, at.X + 1, at.Y + 1)) != _monitor)
        {
            _ = Show(at);
            return;
        }

        _ghost.MoveTo(new CGPoint(at.X, screens.Top - at.Y));
        _ghost.Raise();
    }

    private Size Show(Position at)
    {
        var screens = parts.Screens();
        _monitor = screens.At(new PixelRect(at.X, at.Y, at.X + 1, at.Y + 1));
        if (_monitor is not { } monitor)
        {
            return Size.Empty;
        }

        using var picture = carried!(monitor);
        using var image = picture.Image();
        var (width, height) = (picture.Width / monitor.Backing, picture.Height / monitor.Backing);
        _ghost ??= new OverlayPanel(input: null);
        _ghost.Show(image, screens.Cocoa(at.X, at.Y, width, height), monitor.Backing);
        _ghost.Raise();
        return new Size((int)Math.Round(width), (int)Math.Round(height));
    }

    public IDragMarks Marks(IReadOnlyList<Screen> screens, Orientation orientation, Size size, bool lifted) =>
        new SnapMarks(parts.Screens(), orientation, (size.Width, size.Height));

    public void Refuse(bool refused)
    {
        // The pointer's shape follows the drag after each event, which says it refuses.
    }

    // ⌥, as Alt on Windows.
    public bool AltHeld() => NSEvent.CurrentModifierFlags.HasFlag(NSEventModifierMask.AlternateKeyMask);

    // The carried pill goes once the paint its end asks for is shown, which the press's release or Esc makes at once, so
    // no moment shows the gap without the pill, nor the pill in two places.
    public void Dispose()
    {
        if (_ghost is not { } ghost)
        {
            return;
        }

        parts.Post(() =>
        {
            ghost.Hide();
            ghost.Close();
            ghost.Dispose();
        });
    }
}
