using Thermi.App.Gestures;
using Thermi.App.Link;
using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.App.Painting;
using Thermi.Core.Look;
using Thermi.Core.Painting;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Linux.Gnome;
using Thermi.Linux.Overlay.Tips;
using Thermi.Linux.Painting;
using Thermi.Linux.Window;

namespace Thermi.Linux.Overlay;

/// <summary>What every overlay paints from at a paint: the settings, the monitors, the readings and the desktop's contrast.</summary>
internal sealed record OverlayPaint(ThermiConfig Config, ConfigProblem? Problem, ShellScreens Screens, TrayInput Input, HighContrastColors? HighContrast);

/// <summary>What the surfaces were last sent of a picture besides its pixels and boxes: its size, scale and place on the stage.</summary>
internal readonly record struct ShownAs(int Width, int Height, int Stride, double Scale, double X, double Y);

/// <summary>What the last paint drew an overlay's items with, and its pixels' to thermi's.</summary>
internal sealed record PaintedLook(IReadOnlyList<OverlayItem> Items, OverlayLook Look, double Scale, double ToThermi);

/// <summary>
/// One overlay through the desktop's surfaces (docs/adr/0019-linux.md): it paints with Cairo at its monitor's scale,
/// places itself where Core's snaps and the taskbar row say, in thermi's pixels, takes the pointer only where it draws, and
/// fades near the pointer where the surfaces tell it. Its pointer's gestures are <see cref="OverlayPointer"/>'s, its
/// tooltips App's <see cref="OverlayTips"/>, and its glow and OLED care its own <see cref="OverlayClock"/>'s.
/// </summary>
internal sealed class DesktopOverlay : IDisposable
{
    private readonly int _index;
    private readonly OverlayParts _parts;
    private readonly Painter _painter = new(reuse: true);

    // What measures the room the items take and fits them to it, as Windows' painter does, keeping its fonts at the scale
    // it measures at apart from those the paint draws with.
    private readonly WindowPainter _measure = new();
    private readonly OverlayClock _clock;
    private ITimer? _frame;

    // What the surfaces show of the overlay now, so a paint that changes nothing of it sends nothing, and is done once
    // what was sent shows, as a drop whose picture its drag sent last is.
    private GLib.Bytes? _pixels;
    private ShownAs? _shownAs;

    // Where it was placed last and at which snap, which a drag forgets, so only a change of the room is damped.
    private (SnapConfig? Snap, PixelRect Box)? _last;
    private IReadOnlyList<PillBox> _clicks = [];
    private Task _showing = Task.CompletedTask;

    // The fade the surfaces show the overlay at, in 255ths as the Shell's actors keep it, and the scale it fades by.
    private int _alpha = Opaque;
    private double _fadeScale = 1;

    public DesktopOverlay(int index, OverlayParts parts)
    {
        (_index, _parts) = (index, parts);
        _clock = new OverlayClock(parts.Time);
        Tips = new OverlayTips(new TipShow(index, parts, this), TimeSpan.FromMilliseconds(parts.Pointer.DoubleClick));
        Pointer = new OverlayPointer(index, parts, this);
    }

    private const int Opaque = 255;

    public OverlayPointer Pointer { get; }

    public OverlayTips Tips { get; }

    /// <summary>Where the overlay shows, in thermi's pixels; null while hidden.</summary>
    public PixelRect? Box { get; private set; }

    /// <summary>The overlay's corner as it last showed, in thermi's pixels.</summary>
    public Position? At { get; private set; }

    /// <summary>The overlay's size in thermi's pixels as it last showed.</summary>
    public (int Width, int Height) Size { get; private set; }

    /// <summary>Its monitor's scale, the picture's pixels to a logical one.</summary>
    public double Monitor { get; private set; } = 1;

    /// <summary>What the last paint drew, none while it stood for the stopped sensors.</summary>
    public PaintedLook? Painted { get; private set; }

    public IReadOnlyList<PaintedItem> Places => _painter.Places;

    /// <summary>Paints the overlay and shows it where it goes; done once the surfaces show it.</summary>
    public Task Show(OverlayPaint scene, IReadOnlyList<PixelRect?> shown)
    {
        var config = scene.Config;
        var overlay = Pointer.Drag?.Shown(config.Overlays[_index]) ?? config.Overlays[_index];
        var screens = scene.Screens.Screens;
        var monitor = Snaps.ScreenOf(overlay, screens)?.Scale ?? scene.Screens.Scale;
        var drawn = ThermiMark.Overlay(config, _index, scene.Input, _parts.Window.OpenedOnce);
        var texts = scene.Input.Texts;
        var items = drawn.WithProblem(scene.Problem, texts);
        var marks = _parts.Window.Marks(_index, _parts.Window.Editing(config.Overlays.Count), overlay, _parts.Look.LightPanels);
        var plain = OverlayLook.Of(overlay.Style, _parts.Look.LightPanels, scene.HighContrast);
        var look = EditLooks.Applied(plain, marks.Fade, Pointer.HeldAt is not null);
        var toThermi = scene.Screens.Scale / monitor;
        var scale = Scale(scene, overlay, (items, look), (monitor * Snaps.SizeShown(overlay, screens), toThermi), shown);
        var glow = _clock.Glow(items, _parts.Pointer.Animations);
#pragma warning disable CA2000 // The painter reuses the surface while its size holds, and disposes it itself.
        var picture = drawn.SensorsStopped
            ? _painter.PaintStopped(texts.Of(OverlayText.SensorsStopped), look, scale, items)
            : _painter.Paint(items, look, scale, glow);
#pragma warning restore CA2000
        Painted = drawn.SensorsStopped ? null : new PaintedLook(items, look, scale, toThermi);
        Mark(picture, look, scale, (items, marks));
        Monitor = monitor;
        Size = ((int)Math.Round(picture.Width * toThermi), (int)Math.Round(picture.Height * toThermi));
        var at = Pointer.HeldAt
            ?? TaskbarRow.Locate(config.Overlays, _index, screens, Size, shown, _parts.Time.GetElapsedTime(_parts.Started), _last)
            ?? new Position(0, 0);
        At = at;
        Box = new PixelRect(at.X, at.Y, at.X + Size.Width, at.Y + Size.Height);
        _last = Pointer.HeldAt is null ? (config.Overlays[_index].Snapped, Box.Value) : null;
        _fadeScale = scale * toThermi;
        Next();
        Tips.Update(config, _index, scene.Input, drawn, Places);
        var sent = Send(picture, scene.Screens.Stage(at), Clicks(overlay, picture, scale));
        _ = Fade(overlay);
        Tips.After(_parts.Quiet);
        return sent;
    }

    // The scale it paints at, as Windows' overlay fits itself: within the room the others beside it on its taskbar leave,
    // and while the window is open within its own room between a bar's parts by its size with the window closed; off a
    // taskbar, within its monitor's work area. A drag's carried picture follows the pointer at its own.
    private double Scale(
        OverlayPaint scene,
        OverlayConfig overlay,
        (IReadOnlyList<OverlayItem> Items, OverlayLook Look) drawn,
        (double Scale, double ToThermi) at,
        IReadOnlyList<PixelRect?> shown)
    {
        if (Pointer.HeldAt is not null)
        {
            return at.Scale;
        }

        var screens = scene.Screens.Screens;
        var overlays = scene.Config.Overlays.Select((each, index) => index == _index ? overlay : each).ToList();
        var closed = scene.Input.WindowOpen ? Closed(scene, drawn.Look, at) : ((int Width, int Height)?)null;
        return Fit(drawn, at, TaskbarRow.RoomOf(overlays, _index, screens, shown, closed), Snaps.Most(overlay, screens));
    }

    // Its size as it shows with the window closed, without the items only the open window shows, in thermi's pixels.
    private (int Width, int Height) Closed(OverlayPaint scene, OverlayLook look, (double Scale, double ToThermi) at)
    {
        var shut = ThermiMark.Overlay(scene.Config, _index, scene.Input with { WindowOpen = false }, _parts.Window.OpenedOnce);
        var size = _measure.Measure(shut.WithProblem(scene.Problem, scene.Input.Texts), look, (float)at.Scale);
        return Thermi((size.Width, size.Height), at.ToThermi);
    }

    // The room and the work area are in thermi's pixels, what the painter measures in the picture's own.
    private float Fit(
        (IReadOnlyList<OverlayItem> Items, OverlayLook Look) drawn,
        (double Scale, double ToThermi) at,
        Func<(int Width, int Height), int?>? room,
        (int Width, int Height)? most)
    {
        Func<(int Width, int Height), int?>? within = room is null
            ? null
            : size => room(Thermi(size, at.ToThermi)) is { } width ? (int)Math.Floor(width / at.ToThermi) : null;
        var scale = _measure.Within(drawn.Items, drawn.Look, (float)at.Scale, within);
        var picture = most is { } box ? ((int)Math.Floor(box.Width / at.ToThermi), (int)Math.Floor(box.Height / at.ToThermi)) : ((int, int)?)null;
        return _measure.Fitting(drawn.Items, drawn.Look, scale, picture);
    }

    private static (int Width, int Height) Thermi((int Width, int Height) size, double toThermi) =>
        ((int)Math.Round(size.Width * toThermi), (int)Math.Round(size.Height * toThermi));

    // A click takes the overlay only on its pills, and passes through to what is under it where it draws nothing, but for
    // a floating overlay's resizing corner, which takes a press across its whole square, as Windows' does, where a round
    // pill draws nothing.
    private List<PillBox> Clicks(OverlayConfig overlay, Picture picture, double scale)
    {
        if (overlay.ClickThrough)
        {
            return [];
        }

        var monitor = Monitor;
        var clicks = _painter.Clickable.Select(box => new PillBox(box.Left / monitor, box.Top / monitor, box.Width / monitor, box.Height / monitor)).ToList();
        if (OverlayPress.Resizable(overlay))
        {
            var side = Math.Min(Math.Ceiling(OverlayPress.CornerSize * scale), Math.Min(picture.Width, picture.Height));
            clicks.Add(new PillBox((picture.Width - side) / monitor, (picture.Height - side) / monitor, side / monitor, side / monitor));
        }

        return clicks;
    }

    // The overlay paints again for its own clock alone, a glow's next frame, as the readings' second paints it otherwise.
    private void Next()
    {
        _frame?.Dispose();
        _frame = _clock.Glowing ? _parts.Time.CreateTimer(_ => _parts.RequestPaint(), null, OverlayClock.Frame, Timeout.InfiniteTimeSpan) : null;
    }

    /// <summary>
    /// The overlay's fade near the pointer, set on its surface, never a paint, and only when it changed: done once the
    /// surfaces show it.
    /// </summary>
    public Task Fade(OverlayConfig overlay)
    {
        var opacity = Box is { } box && _parts.Cursor is { } cursor
            ? PointerFade.Opacity(overlay, box, cursor.At, _fadeScale, _parts.Window.WindowOpen, Pointer.Holds)
            : 1;
        var alpha = (int)Math.Round(opacity * Opaque);
        if (alpha == _alpha)
        {
            return Task.CompletedTask;
        }

        var sent = _parts.Call(_parts.Surfaces.Fade((uint)_index, (double)alpha / Opaque));
        if (_alpha == Opaque)
        {
            _parts.Trace(TraceEvents.Faded, sent);
        }

        _alpha = alpha;
        return sent;
    }

    /// <summary>The surfaces show nothing of the overlay's now, as when they came again: the next paint sends it whole.</summary>
    public void Forget()
    {
        _pixels?.Dispose();
        (_pixels, _shownAs, _clicks, _alpha) = (null, null, [], Opaque);
    }

    /// <summary>
    /// "Separate" from the overlay's menu, as one gesture: the pill lands as its own overlay, at its size, beside this one
    /// as the rest of its items will draw it; nothing before the overlay first painted.
    /// </summary>
    public void Separate(string pill, ShellScreens screens)
    {
        if (Box is not { } shown || Painted is not { } painted)
        {
            return;
        }

        var settings = _parts.Settings;
        var ids = DesktopGestures.PillItems(settings.Config, pill);
        var drop = DesktopGestures.Separate(
            settings.Config, _index, pill, shown, Measured(each => ids.Contains(each.Id)), Measured(each => !ids.Contains(each.Id)), screens.Screens);
        if (DropWrite.Write(settings, _index, drop, _parts.Settle, move: null, _parts.Gestures, OverlayText.UndoSeparate))
        {
            _parts.RequestPaint();
        }

        (int Width, int Height) Measured(Func<OverlayItem, bool> keep)
        {
            var (width, height) = _painter.Measure([.. painted.Items.Where(keep)], painted.Look, painted.Scale);
            return ((int)Math.Round(width * painted.ToThermi), (int)Math.Round(height * painted.ToThermi));
        }
    }

    /// <summary>Takes the overlay off the screen; done once the surfaces did.</summary>
    public Task Hide()
    {
        if (Box is null)
        {
            return Task.CompletedTask;
        }

        Box = null;
        Tips.Left();
        _frame?.Dispose();
        _frame = null;
        Pointer.Let();
        // Its menu goes with it, without a word of its surface's.
        Pointer.MenuClosed();
        Forget();
        return _parts.Call(_parts.Surfaces.Hide((uint)_index));
    }

    /// <summary>
    /// The overlay's size in thermi's pixels at a size and look of its settings, as the taskbar row measures it: within
    /// <paramref name="room"/> when it gives one, and within its monitor's work area off a taskbar, as it paints.
    /// </summary>
    public (int Width, int Height) Measure(OverlayPaint scene, OverlayConfig overlay, Func<(int Width, int Height), int?>? room = null)
    {
        var screens = scene.Screens.Screens;
        var monitor = Snaps.ScreenOf(overlay, screens)?.Scale ?? scene.Screens.Scale;
        var drawn = ThermiMark.Overlay(scene.Config, _index, scene.Input, _parts.Window.OpenedOnce);
        var look = OverlayLook.Of(overlay.Style, _parts.Look.LightPanels, scene.HighContrast);
        (double Scale, double ToThermi) at = (monitor * Snaps.SizeShown(overlay, screens), scene.Screens.Scale / monitor);
        var size = _measure.Measure(drawn.Items, look, Fit((drawn.Items, look), at, room, Snaps.Most(overlay, screens)));
        return Thermi((size.Width, size.Height), at.ToThermi);
    }

    /// <summary>Where a drop at a point of the screen joins this overlay, as <see cref="PaintedPlaces.JoinAt"/> says.</summary>
    public DropTarget JoinAt(Position cursor, string? alone) => OnPicture(cursor) is var (x, y) && Painted is { } painted
        ? Places.JoinAt(_index, x, y, alone, painted.Look.Orientation == Orientation.Vertical)
        : default;

    /// <summary>A point of the screen in the picture's own pixels, or null off the overlay.</summary>
    public (double X, double Y)? OnPicture(Position cursor) => At is { } at && Painted is { } painted
        ? ((cursor.X - at.X) / painted.ToThermi, (cursor.Y - at.Y) / painted.ToThermi)
        : null;

    /// <summary>The overlay follows a drag, its corner to <paramref name="at"/>, in thermi's pixels.</summary>
    public void MoveTo(Position at, ShellScreens screens)
    {
        var (x, y) = screens.Stage(at);
        _shownAs = _shownAs is { } shown ? shown with { X = x, Y = y } : null;
        _ = _parts.Call(_parts.Surfaces.Move((uint)_index, x, y));
    }

    /// <summary>
    /// The pill or item a hold carries off, as it shows alone over the others, drawn for a monitor at
    /// <paramref name="monitor"/>, in its pixels.
    /// </summary>
    public Picture Carried(string item, bool alone, double monitor)
    {
        var painted = Painted!;
        var ids = DesktopGestures.PillItems(_parts.Settings.Config, item);
        var label = painted.Items.FirstOrDefault(each => ids.Contains(each.Id) && each.Label is not null)?.Label;
        IReadOnlyList<OverlayItem> items = alone
            ? [.. painted.Items.Where(each => each.Id == item).Select(each => each with { Label = label })]
            : [.. painted.Items.Where(each => ids.Contains(each.Id))];
        // Carried over other pills, it keeps a background of its own whatever the look's opacity.
        using var painter = new Painter();
        return painter.Paint(items, painted.Look with { Orientation = Orientation.Horizontal, Background = 1, Opacity = 1 }, painted.Scale / Monitor * monitor);
    }

    /// <summary>
    /// The overlay as it last painted, afresh, in the look it painted in, which <see cref="EditLooks.Applied"/> gave the
    /// open window's fade or a drag's background, as Windows' copy has it, but without the marks painted over it: as "Copy
    /// as image" puts it on the clipboard, in PNG; null before its first paint or while it stands for the stopped sensors.
    /// </summary>
    public byte[]? Png()
    {
        if (Painted is not { } painted)
        {
            return null;
        }

        using var painter = new Painter();
        using var picture = painter.Paint(painted.Items, painted.Look, painted.Scale);
        return picture.Png();
    }

    public void Dispose()
    {
        Forget();
        Pointer.Dispose();
        Tips.Dispose();
        _frame?.Dispose();
        _painter.Dispose();
        _measure.Dispose();
    }

    // The open window's marks on the values it edits, the gap a lifted pill leaves, and where a drop onto this overlay joins it.
    private void Mark(Picture picture, OverlayLook look, double scale, (IReadOnlyList<OverlayItem> Items, WindowMarks Window) marks)
    {
        if (Painted is null)
        {
            return;
        }

        EditBars.Draw(picture, Places, marks.Items, (marks.Window.Selected, marks.Window.Pointed), _parts.Look.Accent, scale);
        if (Pointer.Drag is { Lifted: true } drag)
        {
            DropMarks.Gap(picture, new PillBox(drag.Gap.X, drag.Gap.Y, drag.Gap.Width, drag.Gap.Height), scale);
        }

        var preview = _parts.Preview;
        if (preview.Onto == _index)
        {
            var within = preview.InPill ? Pointer.Drag?.Carried?.Item : null;
            DropMarks.RingAndBar(picture, Places, (preview.Before, within), look.Orientation == Orientation.Vertical, _parts.Look.Accent, scale);
        }
    }

    private Task Send(Picture picture, (double X, double Y) stage, IReadOnlyList<PillBox> clicks)
    {
        var shownAs = new ShownAs(picture.Width, picture.Height, picture.Stride, Monitor, stage.X, stage.Y);
        if (_pixels is { } last && _shownAs == shownAs && _clicks.SequenceEqual(clicks)
            && last.GetRegionSpan<byte>(0, last.GetSize()).SequenceEqual(picture.Pixels))
        {
            return _showing;
        }

        _pixels?.Dispose();
        _pixels = picture.Bytes();
        (_shownAs, _clicks) = (shownAs, clicks);
        var shown = new ShellPicture(_pixels, picture.Width, picture.Height, picture.Stride, Monitor, clicks);
        _showing = _parts.Call(_parts.Surfaces.Show((uint)_index, shown, stage.X, stage.Y));
        return _showing;
    }
}
