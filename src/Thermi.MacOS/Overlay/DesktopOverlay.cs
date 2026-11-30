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
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Overlay.Pointer;
using Thermi.MacOS.Overlay.Tips;
using Thermi.MacOS.Painting;

namespace Thermi.MacOS.Overlay;

/// <summary>What every overlay paints from at a paint: the settings, the monitors, the readings and the Mac's contrast.</summary>
internal sealed record OverlayPaint(ThermiConfig Config, ConfigProblem? Problem, MacScreens Screens, TrayInput Input, HighContrastColors? HighContrast);

/// <summary>What the last paint drew an overlay's items with, and its pixels' to thermi's points.</summary>
internal sealed record PaintedLook(IReadOnlyList<OverlayItem> Items, OverlayLook Look, double Scale, double ToThermi);

/// <summary>
/// One overlay in its own <see cref="OverlayPanel"/>: it paints with CoreGraphics at its monitor's backing scale, in the
/// monitor's color space, places itself where Core's snaps and the taskbar row say, in points, takes the pointer only
/// where it draws, and fades near the pointer. Its pointer's gestures are <see cref="OverlayPointer"/>'s, its value
/// tooltips App's <see cref="OverlayTips"/>, and its glow its own <see cref="OverlayClock"/>'s.
/// </summary>
internal sealed class DesktopOverlay : IDisposable
{
    private readonly int _index;
    private readonly OverlayParts _parts;
    private readonly Painter _painter = new(Picture.Srgb, reuse: true);

    // What measures the room the items take and fits them to it, as Windows' painter does, keeping its fonts at the scale
    // it measures at apart from those the paint draws with.
    private readonly FitPainter _measure = new(Picture.Srgb);
    private readonly OverlayClock _clock;
    private readonly OverlayPanel _panel;
    private readonly TipShow _tip;
    private ITimer? _frame;
    private IReadOnlyList<PillBox> _clicks = [];
    private double _opacity = 1;
    private double _fadeScale = 1;
    private bool _pointed;

    public DesktopOverlay(int index, OverlayParts parts)
    {
        (_index, _parts) = (index, parts);
        _clock = new OverlayClock(parts.Time);
        Pointer = new OverlayPointer(index, parts, this);
        _panel = new OverlayPanel(Pointer);
        _tip = new TipShow(parts, this);
        Tips = new OverlayTips(_tip, TimeSpan.FromSeconds(NSEvent.DoubleClickInterval));
    }

    public OverlayPointer Pointer { get; }

    public OverlayTips Tips { get; }

    /// <summary>Where the overlay shows, in points; null while hidden.</summary>
    public PixelRect? Box { get; private set; }

    /// <summary>The overlay's corner as it last showed, in points.</summary>
    public Position? At { get; private set; }

    /// <summary>The overlay's size in points as it last showed.</summary>
    public (int Width, int Height) Size { get; private set; }

    /// <summary>Its monitor's backing scale, the picture's pixels to a point.</summary>
    public double Monitor { get; private set; } = 1;

    /// <summary>What the last paint drew, none while it stood for the stopped sensors.</summary>
    public PaintedLook? Painted { get; private set; }

    public IReadOnlyList<PaintedItem> Places => _painter.Places;

    /// <summary>The panel's number among the window server's windows, which tells the windows above it.</summary>
    public long Window => _panel.WindowNumber;

    /// <summary>Paints the overlay and shows it where it goes.</summary>
    public void Show(OverlayPaint scene, IReadOnlyList<PixelRect?> shown)
    {
        var config = scene.Config;
        var overlay = Pointer.Drag?.Shown(config.Overlays[_index]) ?? config.Overlays[_index];
        var screens = scene.Screens.Screens;
        var monitor = scene.Screens.Of(Snaps.ScreenOf(overlay, screens));
        var backing = monitor?.Backing ?? 1;
        var drawn = ThermiMark.Overlay(config, _index, scene.Input);
        var texts = scene.Input.Texts;
        var items = drawn.WithProblem(scene.Problem, texts);
        var marks = _parts.Window.Marks(_index, Edited(config.Overlays.Count), overlay, _parts.Look.LightMenuBar);
        var plain = OverlayLook.Of(overlay.Style, _parts.Look.LightMenuBar, scene.HighContrast);
        var look = EditLooks.Applied(plain, marks.Fade, Pointer.HeldAt is not null);
        var toThermi = 1 / backing;
        var scale = Scale(scene, overlay, (items, look), (backing * Snaps.SizeShown(overlay, screens), toThermi), shown);
        var glow = _clock.Glow(items, _parts.Look.Animations);
        _painter.Space = monitor?.Space ?? _painter.Space;
#pragma warning disable CA2000 // The painter reuses the picture while its size holds, and disposes it itself.
        var picture = drawn.SensorsStopped
            ? _painter.PaintStopped(texts.Of(OverlayText.SensorsStopped), look, scale, items)
            : _painter.Paint(items, look, scale, glow);
#pragma warning restore CA2000
        Painted = drawn.SensorsStopped ? null : new PaintedLook(items, look, scale, toThermi);
        Mark(picture, look, scale, (items, marks));
        Monitor = backing;
        Size = ((int)Math.Round(picture.Width * toThermi), (int)Math.Round(picture.Height * toThermi));
        var at = Pointer.HeldAt
            ?? TaskbarRow.Locate(config.Overlays, _index, screens, Size, shown, _parts.Time.GetElapsedTime(_parts.Started))
            ?? new Position(0, 0);
        At = at;
        var appeared = Box is null;
        Box = new PixelRect(at.X, at.Y, at.X + Size.Width, at.Y + Size.Height);
        _fadeScale = scale * toThermi;
        _clicks = Clicks(overlay, picture, scale);
        Next();
        Tips.Update(config, _index, scene.Input, drawn, Places);
        using var image = picture.Image();
        _panel.Show(image, scene.Screens.Cocoa(at.X, at.Y, picture.Width * toThermi, picture.Height * toThermi), backing);
        // Shown under a still pointer, as after Hide overlays, it takes it as just come; a repaint is no move, so a hushed tooltip waits.
        Over(_parts.Cursor, moved: appeared);
        Fade(overlay);
        Tips.After(_parts.Quiet);
    }

    // The overlay the open window edits, from 0, which rises above the window while the others stay under it.
    private int? Edited(int count)
    {
        var editing = _parts.Window.Editing(count);
        var level = editing == _index ? OverlayPanel.EditedLevel : OverlayPanel.OverlayLevel;
        if (_panel.Level != level)
        {
            _panel.Level = level;
        }

        return editing;
    }

    // The scale it paints at, as Windows' overlay fits itself: within the room the others beside it on its taskbar leave,
    // and while the window is open within its own room between a bar's parts by its size with the window closed; off a
    // taskbar, within its monitor's visible frame. A drag's carried picture follows the pointer at its own.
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

    // Its size as it shows with the window closed, without the items only the open window shows, in points.
    private (int Width, int Height) Closed(OverlayPaint scene, OverlayLook look, (double Scale, double ToThermi) at)
    {
        var shut = ThermiMark.Overlay(scene.Config, _index, scene.Input with { WindowOpen = false });
        var size = _measure.Measure(shut.WithProblem(scene.Problem, scene.Input.Texts), look, (float)at.Scale);
        return Thermi((size.Width, size.Height), at.ToThermi);
    }

    // The room and the visible frame are in points, what the painter measures in the picture's own pixels.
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
    // pill draws nothing. In the picture's pixels.
    private List<PillBox> Clicks(OverlayConfig overlay, Picture picture, double scale)
    {
        if (overlay.ClickThrough)
        {
            return [];
        }

        var clicks = _painter.Clickable.ToList();
        if (OverlayPress.Resizable(overlay))
        {
            var side = Math.Min(Math.Ceiling(OverlayPress.CornerSize * scale), Math.Min(picture.Width, picture.Height));
            clicks.Add(new PillBox(picture.Width - side, picture.Height - side, side, side));
        }

        return clicks;
    }

    /// <summary>
    /// The pointer at <paramref name="cursor"/>, in points: the panel takes it only over what it draws to click, or while a
    /// press holds it, and lets it through to what is under it anywhere else, as AppKit hands a window every click on it.
    /// When the pointer <paramref name="moved"/>, a value it rests on shows its tooltip.
    /// </summary>
    public void Over(Position? cursor, bool moved = true)
    {
        var on = cursor is { } at ? OnPicture(at) : null;
        var takes = Pointer.Holds || (on is var (x, y) && _clicks.Any(box => box.Contains(x, y)));
        if (_panel.IgnoresMouseEvents == takes)
        {
            _panel.IgnoresMouseEvents = !takes;
        }

        if (!moved)
        {
            return;
        }

        if (on is var (pointX, pointY))
        {
            Tips.Point(pointX, pointY);
        }
        else if (_pointed)
        {
            Tips.Left();
        }

        _pointed = on is not null;
    }

    // The overlay paints again for its own clock alone, a glow's next frame, as the readings' second paints it otherwise.
    private void Next()
    {
        _frame?.Dispose();
        _frame = _clock.Glowing ? _parts.Time.CreateTimer(_ => _parts.Post(_parts.RequestPaint), null, OverlayClock.Frame, Timeout.InfiniteTimeSpan) : null;
    }

    /// <summary>The overlay's fade near the pointer, set on its panel, never a paint, and only when it changed.</summary>
    public void Fade(OverlayConfig overlay)
    {
        var opacity = Box is { } box && _parts.Cursor is { } cursor
            ? PointerFade.Opacity(overlay, box, cursor, _fadeScale, _parts.Window.WindowOpen, Pointer.Holds)
            : 1;
        if (Math.Abs(opacity - _opacity) < 1 / 512.0)
        {
            return;
        }

        _panel.Fade(opacity);
        if (_opacity >= 1)
        {
            _parts.Trace(TraceEvents.Faded);
        }

        _opacity = opacity;
    }

    /// <summary>Takes the overlay off the screen.</summary>
    public void Hide()
    {
        if (Box is null)
        {
            return;
        }

        Box = null;
        Tips.Left();
        _pointed = false;
        _frame?.Dispose();
        _frame = null;
        Pointer.Let();
        _clicks = [];
        _panel.Hide();
    }

    /// <summary>
    /// The overlay's size in points at a size and look of its settings, as the taskbar row measures it: within
    /// <paramref name="room"/> when it gives one, and within its monitor's visible frame off a taskbar, as it paints.
    /// </summary>
    public (int Width, int Height) Measure(OverlayPaint scene, OverlayConfig overlay, Func<(int Width, int Height), int?>? room = null)
    {
        var screens = scene.Screens.Screens;
        var backing = scene.Screens.Of(Snaps.ScreenOf(overlay, screens))?.Backing ?? 1;
        var drawn = ThermiMark.Overlay(scene.Config, _index, scene.Input);
        var look = OverlayLook.Of(overlay.Style, _parts.Look.LightMenuBar, scene.HighContrast);
        (double Scale, double ToThermi) at = (backing * Snaps.SizeShown(overlay, screens), 1 / backing);
        var size = _measure.Measure(drawn.Items, look, Fit((drawn.Items, look), at, room, Snaps.Most(overlay, screens)));
        return Thermi((size.Width, size.Height), at.ToThermi);
    }

    /// <summary>Where a drop at a point of the screen joins this overlay, as <see cref="PaintedPlaces.JoinAt"/> says.</summary>
    public DropTarget JoinAt(Position cursor, IReadOnlySet<string> within) => OnPicture(cursor) is var (x, y) && Painted is { } painted
        ? Places.JoinAt(_index, x, y, within, painted.Look.Orientation == Orientation.Vertical)
        : default;

    /// <summary>A point of the screen in the picture's own pixels, or null off the overlay.</summary>
    public (double X, double Y)? OnPicture(Position cursor) => At is { } at && Box is not null
        ? ((cursor.X - at.X) * Monitor, (cursor.Y - at.Y) * Monitor)
        : null;

    /// <summary>The overlay follows a drag, its corner to <paramref name="at"/>, in points, above the snap marks.</summary>
    public void MoveTo(Position at, MacScreens screens)
    {
        _panel.MoveTo(new CGPoint(at.X, screens.Top - at.Y));
        _panel.Raise();
    }

    /// <summary>
    /// The pill or item a hold carries off, as it shows alone over the others, drawn for a monitor at
    /// <paramref name="monitor"/> pixels a point, in its color space.
    /// </summary>
    public Picture Carried(string item, bool alone, MacMonitor monitor)
    {
        var painted = Painted!;
        var ids = DesktopGestures.PillItems(_parts.Settings.Config, item);
        var label = painted.Items.FirstOrDefault(each => ids.Contains(each.Id) && each.Label is not null)?.Label;
        IReadOnlyList<OverlayItem> items = alone
            ? [.. painted.Items.Where(each => each.Id == item).Select(each => each with { Label = label })]
            : [.. painted.Items.Where(each => ids.Contains(each.Id))];
        // Carried over other pills, it keeps a background of its own whatever the look's opacity.
        using var painter = new Painter(monitor.Space);
        var look = painted.Look with { Orientation = Orientation.Horizontal, Background = 1, Opacity = 1 };
        return painter.Paint(items, look, painted.Scale / Monitor * monitor.Backing);
    }

    /// <summary>What the overlay shows now as a PNG, without its marks or glow, as "Copy as image" puts it; none while stopped.</summary>
    public byte[]? Png()
    {
        if (Painted is not { } painted)
        {
            return null;
        }

        using var painter = new Painter(_painter.Space);
        using var picture = painter.Paint(painted.Items, painted.Look, painted.Scale);
        return picture.Png();
    }

    /// <summary>"Separate" from the menu: the pill of <paramref name="pill"/> made an overlay of its own beside this one.</summary>
    public void Separate(string pill)
    {
        if (Box is not { } shown || Painted is not { } painted)
        {
            return;
        }

        if (DropWrite.Separate(_parts.Settings, (_index, pill), shown, Measured, _parts.Screens().Screens, _parts.Settle, _parts.Gestures))
        {
            _parts.RequestPaint();
        }

        (int Width, int Height) Measured(Func<string, bool> keep)
        {
            var size = _measure.Measure([.. painted.Items.Where(each => keep(each.Id))], painted.Look, (float)painted.Scale);
            return Thermi((size.Width, size.Height), painted.ToThermi);
        }
    }

    public void Dispose()
    {
        Pointer.Dispose();
        Tips.Dispose();
        _tip.Dispose();
        _frame?.Dispose();
        _panel.Hide();
        _panel.Close();
        _panel.Dispose();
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
            DropMarks.RingAndBar(picture, Places, (preview.Before, preview.Within), look.Orientation == Orientation.Vertical, _parts.Look.Accent, scale);
        }
    }
}
