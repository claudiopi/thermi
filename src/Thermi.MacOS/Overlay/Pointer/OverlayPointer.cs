using System.Drawing;
using Thermi.App.Gestures;
using Thermi.Core.Editing;
using Thermi.Core.Messages;
using Thermi.Core.Painting;
using Thermi.Core.Placement;
using Thermi.Core.Placement.Mirror;
using Thermi.Core.Settings;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Logging;

namespace Thermi.MacOS.Overlay.Pointer;

/// <summary>
/// The pointer on one overlay, as AppKit tells it: a press holds it, a move past the drag distance drags it, a hold on a
/// pill lifts the pill, the release drops what is held, Esc or the system taking the pointer puts it back, a click selects
/// in the open window, a double-click opens it, the right button or a Control-click opens the menu, and ⌘ and the wheel,
/// or a pinch, resize it. What each does is App's <see cref="OverlayPress"/>, as on Windows; this says where the pointer
/// is, moves what it drags, and sets the pointer's shape where it rests.
/// </summary>
internal sealed class OverlayPointer : IPressHost, IPanelInput, IDisposable
{
    // A pinch's magnification that makes one notch of the wheel: a tenth larger or smaller, as one of Core's size steps.
    private const double PinchNotch = 0.1;

    // A trackpad's precise scrolling, in points, that makes one notch of a wheel's lines.
    private const double PointsANotch = 10;

    private readonly int _index;
    private readonly OverlayParts _parts;
    private readonly DesktopOverlay _overlay;
    private readonly OverlayPress _press;
    private Press? _held;
    private Position? _dragged;
    private ITimer? _wake;
    private PointerShape _shape;
    private bool _menuPressed;

    // The drag events the press took, which its log line tells, as a real pointer's drags may never reach the panel.
    private int _drags;

    public OverlayPointer(int index, OverlayParts parts, DesktopOverlay overlay)
    {
        (_index, _parts, _overlay) = (index, parts, overlay);
        _press = new OverlayPress(index, parts.Settings, this);
    }

    /// <summary>The drag a press holds, which the overlay is painted as, or null.</summary>
    public DesktopDrag? Drag => _press.Drag;

    /// <summary>Where the overlay goes while a press holds it, or null where it goes as its settings say.</summary>
    public Position? HeldAt => _press.HeldAt(_dragged);

    /// <summary>Whether a drag holds the overlay or is over it, which keeps it whole, without its fade.</summary>
    public bool Holds => _press.Holds;

    /// <summary>Whether a press holds this overlay now, from its press to its release.</summary>
    public bool Pressed => _held is not null;

    public TimeProvider Time => _parts.Time;

    public DropPreview Preview => _parts.Preview;

    public GestureUndo? Gestures => _parts.Gestures;

    public void On(NSEvent pointer) => Safely(() => Handle(pointer));

    public void Left() => Safely(LeftNow);

    public void Cancelled() => Safely(() =>
    {
        if (_held is not null)
        {
            _parts.Log.PressCancelled(_index + 1);
        }

        Cancel();
    });

    // An exception that reached AppKit's code, which calls these, would end thermi: a gesture that fails is logged instead.
    private void Safely(Action handle)
    {
        try
        {
            handle();
        }
#pragma warning disable CA1031 // The next event finds the pointer as it was.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _parts.Log.PointerFailed(ex);
        }
    }

    private void Handle(NSEvent pointer)
    {
        var screens = _parts.Screens();
        var cursor = Where(pointer);
        _parts.Cursor = cursor;
        var config = _parts.Settings.Config;
        if (_index >= config.Overlays.Count || _overlay.At is not { } corner)
        {
            return;
        }

        var overlay = config.Overlays[_index];
        Took(pointer, overlay, (cursor, corner), screens);
        Shape(_press.Shape(overlay, Drawn, Scale, corner));
    }

    // Where the pointer was as the event happened, from the main monitor's top left as CoreGraphics tells it: the pointer may
    // be far on by the time AppKit hands thermi a quick drag's first press.
    private Position Where(NSEvent pointer)
    {
        using var happened = pointer.GetCGEventObject();
        return happened is { Location: var at }
            ? new Position((int)Math.Floor(at.X), (int)Math.Floor(at.Y))
            : _parts.Screens().Thermi(NSEvent.CurrentMouseLocation);
    }

    private void LeftNow()
    {
        _menuPressed = false;
        _parts.Window.Point(_index, null);
        if (_held is null)
        {
            Shape(PointerShape.Default);
        }
    }

    private void Took(NSEvent pointer, OverlayConfig overlay, (Position Cursor, Position Corner) at, MacScreens screens)
    {
        var type = pointer.Type;
        if (Menu(pointer, at.Cursor))
        {
            return;
        }

        if (type == NSEventType.LeftMouseDown)
        {
            Down(pointer, overlay, at, screens);
        }
        else if (type == NSEventType.LeftMouseDragged && _held is { } press)
        {
            _drags++;
            _dragged = Snaps.Dragged(press, at.Cursor, OverlayParts.DragDistance, overlay.Locked);
            _press.Move(_dragged ?? press.Overlay, _dragged);
        }
        else if (type == NSEventType.LeftMouseUp && _held is { } held)
        {
            Released(held, at.Cursor);
        }
        else if (type == NSEventType.MouseMoved)
        {
            _parts.Window.Point(_index, ItemAt(at.Cursor));
        }
        else if (type == NSEventType.ScrollWheel)
        {
            Wheel(pointer, screens);
        }
        else if (type == NSEventType.Magnify)
        {
            _ = _press.Wheel(control: true, (int)Math.Round(pointer.Magnification / PinchNotch * OverlaySizes.Notch), screens.Screens);
        }
    }

    // The right button, or a click with Control held, as a Mac takes for one, opens the menu as it lets go, as Windows' does.
    private bool Menu(NSEvent pointer, Position cursor)
    {
        var type = pointer.Type;
        if (type == NSEventType.RightMouseDown || (type == NSEventType.LeftMouseDown && pointer.ModifierFlags.HasFlag(NSEventModifierMask.ControlKeyMask)))
        {
            _menuPressed = true;
            return true;
        }

        if (type is not (NSEventType.LeftMouseUp or NSEventType.RightMouseUp) || !_menuPressed || _held is not null)
        {
            return false;
        }

        _menuPressed = false;
        _parts.Menu(_index, cursor, ItemAt(cursor));
        return true;
    }

    // ⌘ and the wheel resize, as Ctrl and the wheel do on Windows; a trackpad's scroll is precise, a wheel's in lines.
    private void Wheel(NSEvent pointer, MacScreens screens)
    {
        var lines = pointer.HasPreciseScrollingDeltas ? pointer.ScrollingDeltaY / PointsANotch : pointer.ScrollingDeltaY;
        _ = _press.Wheel(pointer.ModifierFlags.HasFlag(NSEventModifierMask.CommandKeyMask), (int)Math.Round(lines * OverlaySizes.Notch), screens.Screens);
    }

    /// <summary>Esc, or the system taking the pointer, while the overlay is held: the drag ends where it began, writing nothing.</summary>
    public void Cancel()
    {
        if (_held is null)
        {
            return;
        }

        _parts.Log.PressEnded(_index + 1, "put back", _drags, _parts.Cursor ?? _held.Cursor);
        _press.Cancel();
        Let();
        _parts.Dropped(false);
    }

    /// <summary>Ends the press, whatever it did.</summary>
    public void Let()
    {
        var held = _held is not null;
        (_held, _dragged) = (null, null);
        _press.Let();
        if (held)
        {
            _parts.Holding(false);
        }
    }

    public void Dispose()
    {
        _press.Dispose();
        _wake?.Dispose();
    }

    // A Mac shows no copies of a mirrored overlay: each window is its own overlay.
    (int At, ShownOverlay Shows) IPressHost.Pressed => (_index, new ShownOverlay(_index));

    int IPressHost.OverlayOf(int window) => window;

    Position IPressHost.Cursor() => _parts.Cursor ?? new Position(0, 0);

    void IPressHost.RequestPaint() => _parts.RequestPaint();

    IReadOnlyList<PixelRect?> IPressHost.Shown() => _parts.Shown();

    DropTarget IPressHost.JoinAt(int onto, Position cursor, IReadOnlySet<string> within) => _parts.JoinAt(onto, cursor, within);

    EditResult IPressHost.Settle(ThermiConfig before, ThermiConfig after) => _parts.Settle(before, after);

    void IPressHost.Wake(TimeSpan after)
    {
        _wake?.Dispose();
        _wake = _parts.Time.CreateTimer(_ => _parts.Post(_press.Hold), null, after, Timeout.InfiniteTimeSpan);
    }

    void IPressHost.Sleep()
    {
        _wake?.Dispose();
        _wake = null;
    }

    bool IPressHost.HoldEscape() => _parts.Escape.Hold();

    void IPressHost.LetEscape() => _parts.Escape.Let();

    void IPressHost.MoveTo(Position at) => _overlay.MoveTo(at, _parts.Screens());

    // The overlay's pixels at 100 % to points, as Core's corner and drags measure them.
    private float Scale => _overlay.Painted is { } painted ? (float)(painted.Scale * painted.ToThermi) : 1;

    private Size Drawn => new(_overlay.Size.Width, _overlay.Size.Height);

    // AppKit counts a double-click's second press by the person's own interval and distance; it opens the settings but on
    // the corner, which takes the overlay back to 100 %.
    private void Down(NSEvent pointer, OverlayConfig overlay, (Position Cursor, Position Corner) at, MacScreens screens)
    {
        if (_held is not null)
        {
            _parts.Log.PressEnded(_index + 1, "by another press, as no release reached it", _drags, at.Cursor);
        }

        Let();
        if (pointer.ClickCount >= 2)
        {
            _parts.Busiest.Cancel();
            if (!_press.DoubleClickedCorner(overlay, Drawn, Scale, at.Corner))
            {
                _parts.OpenSettings(_index, ItemAt(at.Cursor));
            }

            return;
        }

        (_held, _drags) = (new Press(at.Cursor, at.Corner), 0);
        _parts.Holding(true);
        if (_overlay.Painted is not { } painted || _overlay.OnPicture(at.Cursor) is not var (x, y))
        {
            _parts.Log.PressBegan(_index + 1, at.Cursor, at.Corner, "nothing painted");
            return;
        }

        var on = _overlay.Places.Pressed(x, y);
        _parts.Log.PressBegan(_index + 1, at.Cursor, at.Corner, on.Item ?? "its edge");

        _press.Press(overlay, Drawn, Scale, screens.Screens, new PressedPixels(on, painted.ToThermi), at.Corner, carried => new DragShow(_parts, carried switch
        {
            null => null,
            var each => monitor => _overlay.Carried(each.Item, each.Alone, monitor),
        }));
    }

    // A release that moved past the drag distance drops; one that did not is a click, which the open window selects, as
    // Windows' does.
    private void Released(Press press, Position cursor)
    {
        var dragged = Snaps.Dragged(press, cursor, OverlayParts.DragDistance, _parts.Settings.Config.Overlays[_index].Locked) is not null;
        if (!dragged)
        {
            var item = ItemAt(cursor);
            _parts.Window.Selected(new Select(_index + 1, item, SelectHow.Click));
            // A hold that lifted a pill and let it go in place is no click on it.
            _parts.Busiest.Click(_index, _parts.Settings.Config.Overlays[_index], _press.Drag?.Lifted == true ? null : item);
        }

        _parts.Log.PressEnded(_index + 1, dragged ? "dropped" : "a click", _drags, cursor);
        var written = _press.Release(press, OverlayParts.DragDistance);
        (_held, _dragged) = (null, null);
        _parts.Holding(false);
        if (dragged)
        {
            _parts.Quiet.Dropped();
        }

        _parts.Dropped(written);
    }

    // The window server shows a shape set by an app that is never active only once thermi asked for that (WindowServer).
    private void Shape(PointerShape shape)
    {
        if (shape == _shape)
        {
            return;
        }

        _shape = shape;
        (shape switch
        {
            PointerShape.NotAllowed => NSCursor.OperationNotAllowedCursor,
            PointerShape.Resize => NSCursor.GetFrameResizeCursor(NSCursorFrameResizePosition.BottomRight, NSCursorFrameResizeDirections.All),
            PointerShape.Default or _ => NSCursor.ArrowCursor,
        }).Set();
    }

    private string? ItemAt(Position cursor) => _overlay.OnPicture(cursor) is var (x, y) ? _overlay.Places.At(x, y)?.Id : null;
}
