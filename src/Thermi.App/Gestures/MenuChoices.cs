using System.Globalization;
using Thermi.App.Releases;
using Thermi.App.SettingsFile;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Releases;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using ItemHistory = Thermi.Core.Look.ItemHistory;

namespace Thermi.App.Gestures;

/// <summary>What a menu's row reaches past the settings, which each OS's host does its own way.</summary>
internal interface IMenuHost
{
    Settings Settings { get; }

    /// <summary>The last desktop gesture, which a menu's edit becomes too; none while the host offers no undo.</summary>
    GestureUndo? Gestures { get; }

    ItemHistory History { get; }

    /// <summary>How many overlays the host shows now.</summary>
    int Overlays { get; }

    /// <summary>The settings an edit leaves, each overlay it pushed along a taskbar where it was pushed, or why it is refused.</summary>
    EditResult Settle(ThermiConfig before, ThermiConfig after);

    void OpenSettings(int overlay, string? item);

    /// <summary>Opens the window on an overlay's Size row.</summary>
    void OpenSize(int overlay);

    /// <summary>Opens the window on the Fans page, with the row of <paramref name="fan"/>, by its sensor's id, opened.</summary>
    void OpenFans(int overlay, string? fan);

    /// <summary>
    /// The sensors' start, the busiest processes, an overlay's picture copied, or Restart to update, which the open window
    /// does as its title bar's would and else the overlay at once, as the desktop has them.
    /// </summary>
    void Reach(MenuEntry entry, int overlay);

    void UndoGesture(int overlay);

    /// <summary>Separates the pill of <paramref name="item"/> from overlay <paramref name="overlay"/>, as a drag of it would.</summary>
    void Separate(int overlay, string item);

    void HideOverlays(bool hidden);

    void Exit();

    void RequestPaint();

    /// <summary>Opens a web page in the person's browser, as a newer release's.</summary>
    void Open(Uri page);
}

/// <summary>
/// The menus' Restart to update on an OS: whether About would offer it now, and what choosing it does, the open window's
/// restart or else the overlay's own hand-over at once.
/// </summary>
internal sealed record UpdateRestart(Func<bool> Offered, Action Run)
{
    public static UpdateRestart None { get; } = new(() => false, () => { });
}

/// <summary>
/// What a row chosen in thermi's menu or an overlay's does, on every OS: in an overlay's menu or submenu it acts on that
/// overlay, in thermi's menu on all. Each edit is one undoable step, as a desktop gesture is.
/// </summary>
internal static class MenuChoices
{
    public static void Choose(IMenuHost host, MenuRow row, int? menuOverlay)
    {
        var target = row.Overlay ?? menuOverlay;
        switch (row.Entry)
        {
            case MenuEntry.SettingsBroken or MenuEntry.Settings or MenuEntry.EditItem or MenuEntry.SizeCustom or MenuEntry.Fans:
                OpenWindow(host, row, target ?? 0);
                break;
            case MenuEntry.StartSensors or MenuEntry.CopyImage or MenuEntry.Busiest or MenuEntry.RestartToUpdate:
                host.Reach(row.Entry, target ?? 0);
                break;
            case MenuEntry.ShowOverlays or MenuEntry.HideOverlays:
                host.HideOverlays(row.Entry == MenuEntry.HideOverlays);
                break;
            case MenuEntry.UndoGesture:
                host.UndoGesture(target ?? 0);
                break;
            case MenuEntry.Separate when row.Item is { } item && (target ?? 0) < host.Overlays:
                host.Separate(target ?? 0, item);
                break;
            case MenuEntry.ResetMinMax:
                host.History.Reset(On(host, target).Select(at => host.Settings.Config.Overlays[at]));
                break;
            case MenuEntry.Exit:
                host.Exit();
                break;
            case MenuEntry.Update when row.Release is { } release:
                host.Open(ReleaseNotice.Page(release));
                break;
            case MenuEntry.ShowHiddenOverlays or MenuEntry.ShowOverlay or MenuEntry.HideThisOverlay or MenuEntry.ClickThrough or MenuEntry.Lock
                or MenuEntry.Graph or MenuEntry.Vertical or MenuEntry.Look or MenuEntry.Size or MenuEntry.Bigger or MenuEntry.Smaller or MenuEntry.Mirror:
                Write(host, row, MenuEdits.EditOf(row, On(host, target), target ?? 0, Looks(host.Settings)));
                break;
            case MenuEntry.Separate or MenuEntry.GraphOwn or MenuEntry.SeparateFull or MenuEntry.Overlay or MenuEntry.Update or MenuEntry.SizeOnTaskbar:
            default:
                break;
        }

        host.RequestPaint();
    }

    // The rows that open the settings window: on an overlay or its item, on its Size row, or on the Fans page.
    private static void OpenWindow(IMenuHost host, MenuRow row, int overlay)
    {
        if (row.Entry == MenuEntry.SizeCustom)
        {
            host.OpenSize(overlay);
        }
        else if (row.Entry == MenuEntry.Fans)
        {
            host.OpenFans(overlay, row.Fan);
        }
        else
        {
            host.OpenSettings(overlay, row.Item);
        }
    }

    /// <summary>The looks saved beside the settings, which the menus offer to wear.</summary>
    public static IReadOnlyList<StyleConfig> Looks(Settings settings) => new SavedStyles(ConfigStore.StylesFolder(settings.FilePath)).List();

    /// <summary>
    /// What a menu shows now, as every desktop's host reads it for overlay <paramref name="overlay"/>, or for thermi's own
    /// menu where it is null: the overlays hidden or not, the settings' problem, the service, the gesture undo offers and
    /// the saved looks, and the texts in the settings' language with numbers as <paramref name="culture"/> writes them.
    /// </summary>
    public static (MenuState State, MenuPlace Place) Now(
        Settings settings, GestureUndo? gestures, bool hidden, ServiceState service, IFormatProvider culture, Snapshot? known, int? overlay)
    {
        var config = settings.Config;
        var undo = gestures?.Offered(config);
        var state = new MenuState(hidden, settings.Problem is not null, service, undo is null ? null : TimeSpan.Zero, Looks(settings))
        {
            Released = ReleaseWatch.Shown,
            Fans = known?.Sensors.Any(IsFan) == true,
            FanItems = known is not null && overlay is { } at && at < config.Overlays.Count
                ? FanItems(config.Overlays[at], known)
                : new Dictionary<string, string>(),
        };
        var texts = Texts.For(config.Language, CultureInfo.CurrentUICulture);
        var place = new MenuPlace(config, texts, culture, overlay) { UndoText = undo is { } offered ? texts.Of(offered) : null, Known = known };
        return (state, place);
    }

    private static bool IsFan(RawSensor sensor) => SensorMap.KindOf(sensor) is SensorKind.Fan or SensorKind.Control;

    // Each item that reads a fan, its speed or its duty, as its own sensor or its metric's, with that sensor's id.
    private static Dictionary<string, string> FanItems(OverlayConfig overlay, Snapshot known)
    {
        var chosen = SensorMap.Chosen(known, overlay);
        var fans = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in overlay.Items)
        {
            var sensor = item.Sensor is { } id ? SensorMap.Find(known, id) : chosen.GetValueOrDefault(item.Metric ?? "");
            if (sensor is not null && IsFan(sensor))
            {
                fans[item.Id] = sensor.Id;
            }
        }

        return fans;
    }

    private static IReadOnlyList<int> On(IMenuHost host, int? target) =>
        MenuEdits.On(target, Math.Min(host.Settings.Config.Overlays.Count, host.Overlays));

    // Writes only the difference, so what another process wrote meanwhile stays.
    private static void Write(IMenuHost host, MenuRow row, Func<ThermiConfig, ThermiConfig>? edit)
    {
        var before = host.Settings.Config;
        var after = edit is null ? before : host.Settle(before, edit(before)).Config;
        if (ConfigEdits.Replay(before, after) is not { } change)
        {
            return;
        }

        host.Settings.Edit(change);
        if (Menus.UndoOf(row) is { } undo)
        {
            host.Gestures?.Add(GestureKind.Menu, before, after, undo);
        }
    }
}
