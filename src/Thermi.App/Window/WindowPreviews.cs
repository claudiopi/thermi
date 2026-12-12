using System.Globalization;
using Thermi.App.Painting;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Painting;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

namespace Thermi.App.Window;

/// <summary>
/// Each overlay painted for the page's preview as its own window paints it, each look's tile sample, and each preset the
/// welcome and "Start from a preset…" offer: Core's scene and look, and the OS's painter of "Copy as image", so neither
/// can differ from what the overlay draws. A minimum, maximum or average is the window's history's, which takes the
/// overlay's, as the window's own values are. Used on the window's thread alone.
/// </summary>
internal sealed class WindowPreviews(WindowEditor editor, ISensorFeed sensors, WindowCharts charts, IWindowHost host)
{
    private readonly Lazy<double?> _baseClock = new(host.BaseClock);

    // The page asks for each preview, and while the presets show each of them, every second; one that shows what it showed
    // last is not painted and encoded again. By overlay, and for a preset, the overlay holding it.
    private readonly Dictionary<(int Overlay, OverlayPreset? Preset), (Drawn Drawn, OverlayPicture Picture)> _last = [];

    /// <summary>
    /// The overlay at its own monitor's scale, or at the smaller one at which it is <paramref name="room"/> pixels wide when
    /// that is more than 0 and it is wider; null for one the settings lack.
    /// </summary>
    public OverlayPicture? Preview(int overlay, int room, Texts texts)
    {
        var config = editor.Config;
        if (overlay < 0 || overlay >= config.Overlays.Count)
        {
            return null;
        }

        return Kept((overlay, null), DrawnOf(config, overlay, room, texts));
    }

    /// <summary>
    /// The presets for the overlay, each painted as <see cref="Preview"/> paints it once the preset is applied in
    /// <paramref name="orientation"/>, or with none in the one where it sits calls for, with the names of the items it shows,
    /// as <paramref name="known"/> names their sensors; none for one the settings lack.
    /// </summary>
    public IReadOnlyList<PresetView> Presets(int overlay, int room, Orientation? orientation, Texts texts, Snapshot? known)
    {
        if (overlay < 0 || overlay >= editor.Config.Overlays.Count)
        {
            return [];
        }

        var shownIn = orientation ?? editor.Config.Overlays[overlay].Fitting;

        return
        [
            .. Enum.GetValues<OverlayPreset>().Select(preset =>
            {
                var holding = OverlayEdits.ApplyPreset(editor.Config, overlay, preset, shownIn).Config;
                var drawn = DrawnOf(holding, overlay, room, texts);
                var names = Names.OfItems(holding, known, texts);
                var shown = drawn.Items.Select(item => item.Id).Distinct().Where(names.ContainsKey);
                return new PresetView(preset, Kept((overlay, preset), drawn), [.. shown.Select(id => names[id])], shownIn);
            }),
        ];
    }

    private OverlayPicture Kept((int Overlay, OverlayPreset? Preset) key, Drawn drawn)
    {
        if (_last.TryGetValue(key, out var last) && last.Drawn.Shows(drawn))
        {
            return last.Picture;
        }

        var shown = Picture(drawn);
        _last[key] = (drawn, shown);
        return shown;
    }

    public LookSamples Samples(IReadOnlyDictionary<string, StyleConfig> looks, Texts texts, double scale)
    {
        var light = host.LightTaskbar();
        var contrast = host.HighContrast();
        var input = Input(texts, light);
        using var painter = host.Painter();
        OverlayPicture Sample(StyleConfig look)
        {
            var sample = LookSample.Of(look);
            var scene = ThermiMark.Overlay(editor.Config with { Overlays = [sample] }, 0, input with { Editing = 0 });
            var picture = Painted(painter, scene.Items, scene.SensorsStopped, OverlayLook.Of(sample.Style, light, contrast), (float)scale, texts);
            return PictureOf(picture, taskbar: null);
        }

        return new LookSamples(Sample(new StyleConfig()), looks.ToDictionary(look => look.Key, look => Sample(look.Value), StringComparer.Ordinal));
    }

    private Drawn DrawnOf(ThermiConfig config, int overlay, int room, Texts texts)
    {
        var one = config.Overlays[overlay];
        var light = host.LightTaskbar();
        var scene = ThermiMark.Overlay(config, overlay, Input(texts, light) with { Editing = overlay });
        IReadOnlyList<OverlayItem> items =
            [.. scene.Items.Select(item => item.Graph is null ? item : item with { Graph = charts.Graph(one.Items.First(each => each.Id == item.Id)) })];
        return new Drawn(one, host.Screens(), items, scene.SensorsStopped, OverlayLook.Of(one.Style, light, host.HighContrast()), light, texts)
        {
            Room = room,
        };
    }

    // Smaller where the overlay would not fit its monitor, as the overlay shows itself.
    private OverlayPicture Picture(Drawn drawn)
    {
        var (one, light, room, texts, items) = (drawn.Overlay, drawn.Light, drawn.Room, drawn.Texts, drawn.Items);
        using var painter = host.Painter();
        var scale = painter.Fitting(items, drawn.Look, OverlayPlaces.ScaleOf(OverlayPlaces.Dpi, one, drawn.Screens), Snaps.Most(one, drawn.Screens));
        var (size, picture) = Sized(painter, drawn, scale);
        var taskbar = OnTaskbar(one, drawn.Screens, size) ? Taskbar.Behind(light, host.HighContrast()).ToString() : null;

        // The overlay paints itself smaller beside another; rounding up may leave a pixel over, which another round takes off.
        // Rounds measure, not paint: the page asks each second, and a picture made only for its size is encoded for nothing.
        for (var round = 0; room > 0 && size.Width > room && round < 3; round++)
        {
            scale *= (float)room / size.Width;
            (size, picture) = Sized(painter, drawn, scale);
        }

        return PictureOf(picture ?? Painted(painter, items, drawn.Stopped, drawn.Look, scale, texts), taskbar);
    }

    private TrayInput Input(Texts texts, bool light) =>
        new(sensors.Latest, sensors.State, CultureInfo.CurrentCulture, texts, light, "")
        {
            Os = host.Desktop.Os,
            History = charts.Own,
            WindowOpen = true,
            BaseClock = _baseClock.Value,
            Driver = host.Desktop.OffersDriver ? DriverOffer.Driver : null,
        };

    private static PaintedPicture Painted(IOverlayPainter painter, IReadOnlyList<OverlayItem> items, bool stopped, OverlayLook look, float scale, Texts texts)
    {
        var (shown, sensorsStopped) = PicturedItems.Of(items, stopped);
        return sensorsStopped ? painter.Stopped(texts.Of(OverlayText.SensorsStopped), look, scale, shown) : painter.Picture(shown, look, scale);
    }

    // The size a preview paints at; the service's stopped pill is not the items', so that one is painted to learn it.
    private static ((int Width, int Height) Size, PaintedPicture? Picture) Sized(IOverlayPainter painter, Drawn drawn, float scale)
    {
        var (shown, stopped) = PicturedItems.Of(drawn.Items, drawn.Stopped);
        if (stopped)
        {
            var picture = Painted(painter, drawn.Items, drawn.Stopped, drawn.Look, scale, drawn.Texts);
            return ((picture.Width, picture.Height), picture);
        }

        var size = painter.Measure(shown, drawn.Look, scale);
        return ((size.Width, size.Height), null);
    }

    // By its middle, as a horizontal overlay snapped to a taskbar sits on it.
    private static bool OnTaskbar(OverlayConfig overlay, IReadOnlyList<Screen> screens, (int Width, int Height) size) =>
        Snaps.Locate(overlay, screens, size.Width, size.Height) is { } at
        && Snaps.ScreenOf(overlay, screens)?.Taskbar is { } bar
        && bar.Contains(new PixelRect(at.X + (size.Width / 2), at.Y + (size.Height / 2), at.X + (size.Width / 2) + 1, at.Y + (size.Height / 2) + 1));

    private static OverlayPicture PictureOf(PaintedPicture picture, string? taskbar) =>
        new("data:image/png;base64," + Convert.ToBase64String(picture.Png), picture.Width, picture.Height, taskbar);

    // Everything a preview's picture is painted from; its lines are compared second by second, not as lists.
    private sealed record Drawn(
        OverlayConfig Overlay,
        IReadOnlyList<Screen> Screens,
        IReadOnlyList<OverlayItem> Items,
        bool Stopped,
        OverlayLook Look,
        bool Light,
        Texts Texts)
    {
        public int Room { get; init; }

        public bool Shows(Drawn other) =>
            Overlay == other.Overlay && Room == other.Room && Stopped == other.Stopped && Look == other.Look && Light == other.Light
            && ReferenceEquals(Texts, other.Texts) && Screens.SequenceEqual(other.Screens)
            && Items.Count == other.Items.Count && Items.Zip(other.Items).All(each => Same(each.First, each.Second));

        private static bool Same(OverlayItem one, OverlayItem other) =>
            one with { Graph = null } == other with { Graph = null } && (one.Graph ?? []).SequenceEqual(other.Graph ?? []);
    }
}
