using System.Text.Json;
using System.Text.Json.Serialization;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

namespace Thermi.Core.Bridge;

/// <summary>
/// An edit as the page asks for it, by what it names: thermi's, an overlay's, its look's or an item's field, or a change
/// of the overlays and their items. Core's rules decide it; a null value takes a field out.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ThermiFieldEdit), "thermi")]
[JsonDerivedType(typeof(OverlayFieldEdit), "overlay")]
[JsonDerivedType(typeof(StyleFieldEdit), "style")]
[JsonDerivedType(typeof(TypedEdit), "typed")]
[JsonDerivedType(typeof(ItemFieldEdit), "item")]
[JsonDerivedType(typeof(LookEdit), "look")]
[JsonDerivedType(typeof(AddItemEdit), "addItem")]
[JsonDerivedType(typeof(RemoveItemEdit), "removeItem")]
[JsonDerivedType(typeof(MoveItemEdit), "moveItem")]
[JsonDerivedType(typeof(DropItemEdit), "dropItem")]
[JsonDerivedType(typeof(MovePillEdit), "movePill")]
[JsonDerivedType(typeof(DropPillEdit), "dropPill")]
[JsonDerivedType(typeof(NewOverlayEdit), "newOverlay")]
[JsonDerivedType(typeof(DuplicateOverlayEdit), "duplicateOverlay")]
[JsonDerivedType(typeof(MergeOverlayEdit), "mergeOverlay")]
[JsonDerivedType(typeof(DeleteOverlayEdit), "deleteOverlay")]
[JsonDerivedType(typeof(NudgeOverlayEdit), "nudgeOverlay")]
[JsonDerivedType(typeof(ResetEdit), "reset")]
[JsonDerivedType(typeof(PresetEdit), "preset")]
[JsonDerivedType(typeof(LineEdit), "line")]
[JsonDerivedType(typeof(TypedLineEdit), "typedLine")]
[JsonDerivedType(typeof(AddLineEdit), "addLine")]
[JsonDerivedType(typeof(ResetLinesEdit), "resetLines")]
[JsonDerivedType(typeof(SensorNameEdit), "sensorName")]
public abstract record PageEdit;

public sealed record ThermiFieldEdit(string Field, JsonElement Value) : PageEdit;

public sealed record OverlayFieldEdit(int Overlay, string Field, JsonElement Value) : PageEdit;

public sealed record StyleFieldEdit(int Overlay, string Field, JsonElement Value) : PageEdit;

public sealed record ItemFieldEdit(string Item, string Field, JsonElement Value) : PageEdit;

/// <summary>A slider's value as typed in the box beside it, which Core reads in the window's number format (<see cref="TypedNumbers"/>).</summary>
public sealed record TypedEdit(int Overlay, TypedField Field, string Typed) : PageEdit;

/// <summary>A saved look worn by one overlay, or by every overlay when none is named; without a name, the Default look.</summary>
public sealed record LookEdit(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? Overlay,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Name) : PageEdit;

public sealed record AddItemEdit(int Overlay, string Sensor) : PageEdit;

public sealed record RemoveItemEdit(string Item) : PageEdit;

/// <summary>An item moved among its overlay's items, <see cref="By"/> places, up when negative.</summary>
public sealed record MoveItemEdit(string Item, int By) : PageEdit;

/// <summary>An item put in an overlay, before an item or past its last, or into a new overlay of its own when none is named.</summary>
public sealed record DropItemEdit(
    string Item,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? Overlay,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Before,
    bool Apart) : PageEdit;

public sealed record MovePillEdit(string Item, int By) : PageEdit;

public sealed record DropPillEdit(string Item, int Overlay, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Before) : PageEdit;

public sealed record NewOverlayEdit : PageEdit;

public sealed record DuplicateOverlayEdit(int Overlay) : PageEdit;

public sealed record MergeOverlayEdit(int Overlay, int Into) : PageEdit;

public sealed record DeleteOverlayEdit(int Overlay) : PageEdit;

/// <summary>A floating overlay moved by Alt+arrows on its row, by the pixels given.</summary>
public sealed record NudgeOverlayEdit(int Overlay, int Dx, int Dy) : PageEdit;

public sealed record ResetEdit : PageEdit;

/// <summary>
/// What the welcome or "Start from a preset…" offers the overlay to show, chosen there, in the orientation it was shown in,
/// or with none the overlay's own.
/// </summary>
public sealed record PresetEdit(int Overlay, OverlayPreset Preset, Orientation? Orientation = null) : PageEdit;

/// <summary>An item's line moved to a value, or taken out with none.</summary>
public sealed record LineEdit(string Item, ChartLine Line, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] double? Value) : PageEdit;

/// <summary>An item's line as typed in its box, which Core reads in the window's number format.</summary>
public sealed record TypedLineEdit(string Item, ChartLine Line, string Typed) : PageEdit;

public sealed record AddLineEdit(string Item, ChartLine Line) : PageEdit;

/// <summary>An item's lines back to their defaults.</summary>
public sealed record ResetLinesEdit(string Item) : PageEdit;

/// <summary>A sensor named by the user, by the id an item names it by; an empty name gives back the library's.</summary>
public sealed record SensorNameEdit(string Sensor, string Name) : PageEdit;

/// <summary>
/// What the service reads now, and whether it runs: no sensors while it is stopped, and whether another program holds
/// its pipe then.
/// </summary>
public sealed record SensorView(ServiceState Service, IReadOnlyList<RawSensor> Sensors, bool Taken = false)
{
    /// <summary>Whether a fan reports, by its speed or its duty, which shows the Fans tab.</summary>
    public bool Fans => Sensors.Any(SensorMap.IsFan);

    /// <summary>
    /// The snapshot's sensors with the names the catalog shows, the user's <paramref name="own"/> or a probable one, so a
    /// sensor has one name everywhere; a value that is no number as null, since the page's JSON has no NaN. A constant, as
    /// a memory module's limits, is no sensor to pick, so it is left out.
    /// </summary>
    public static SensorView Of(ServiceState service, Snapshot? snapshot, IReadOnlyDictionary<string, string>? own, Texts texts, bool taken = false) =>
        service == ServiceState.Stopped || snapshot is null
            ? new(service, [], taken)
            : new(
                service,
                [.. SensorNames.Named(snapshot, own, texts).Where(sensor => !SensorCatalog.Constant(sensor))
                    .Select(sensor => sensor.Value is { } value && !double.IsFinite(value) ? sensor with { Value = null } : sensor)]);
}

public sealed record Rect(int X, int Y, int Width, int Height);

/// <summary>
/// Where an overlay shows, and whether beside the taskbar it is snapped to, as where no room on it holds it, so the page
/// says where it really is.
/// </summary>
public sealed record OverlayPlace(int X, int Y, int Width, int Height, bool Beside = false)
{
    /// <summary>The overlay this is a copy of, on another monitor of its mirror, or null for an overlay itself.</summary>
    public int? CopyOf { get; init; }

    /// <summary>The id of the monitor the overlay or its copy belongs to, as the mirror names it.</summary>
    public string? Monitor { get; init; }
}

/// <summary>
/// A monitor by its EDID id, its whole area and the part windows take, whether a taskbar sits on it,
/// and why its taskbar spots float, if they do.
/// </summary>
public sealed record MonitorView(
    string Id, bool Primary, Rect Bounds, Rect WorkArea, double Scale, bool Taskbar, TaskbarFloat? Floats = null, BarEdge Edge = BarEdge.Bottom)
{
    /// <summary>A monitor as Windows has it now, in Windows' pixels.</summary>
    public static MonitorView Of(Screen screen) =>
        new(screen.Id, screen.Primary, RectOf(screen.Bounds), RectOf(screen.Work), screen.Scale, screen.Taskbar is not null, Snaps.Floats(screen))
        {
            Edge = screen.Taskbar is { } bar && bar.Top <= screen.Bounds.Top && bar.Bottom < screen.Bounds.Bottom ? BarEdge.Top : BarEdge.Bottom,
        };

    private static Rect RectOf(PixelRect rect) => new(rect.Left, rect.Top, rect.Width, rect.Height);
}

/// <summary>The edge of its monitor a taskbar lies along: Windows' at the bottom, GNOME's top bar at the top.</summary>
public enum BarEdge
{
    Bottom,
    Top,
}

public enum FinderPhase
{
    Idle,
    Running,
    Done,
    Cancelled,
}

/// <summary>
/// Where "Find it" stands: the fan it picked once done; while it runs, how far, from 0 to 1; what it says, worded, as
/// "Waiting for the fans to settle…" or the fan rising, and once done the fan it found or why none; what that adds, as how
/// much the fan rose; and while idle, why it cannot start, or null when it can.
/// </summary>
public sealed record FinderView(
    FinderPhase Phase,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Pick,
    double? Progress = null,
    string? Text = null,
    string? Detail = null,
    FanFinderRefusal? Refusal = null);

/// <summary>A value of an overlay, counted from 0, or the overlay's edge when no item is named, reached on the desktop.</summary>
public sealed class DesktopPickEventArgs(int overlay, string? item, SelectHow how) : EventArgs
{
    /// <summary>
    /// Where a start asks the window to open, an <paramref name="overlay"/> counted from 1 or 0 for none: null where it
    /// names no overlay and asks for no busiest list, so the window opens wherever it is.
    /// </summary>
    public static DesktopPickEventArgs? Asked(int overlay, string? item, SelectHow how) =>
        overlay > 0 || how is SelectHow.ProcessesByCpu or SelectHow.ProcessesByMemory
            ? new DesktopPickEventArgs(Math.Max(0, overlay - 1), item, how)
            : null;

    public int Overlay { get; } = overlay;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? Item { get; } = item;

    public SelectHow How { get; } = how;
}

/// <summary>
/// What a change may have touched: the sensors, which the page reads again only then, when they came or went or the
/// service started or stopped, or when it sees their names or the language change in the settings.
/// </summary>
public sealed class WindowChangeEventArgs(bool sensors) : EventArgs
{
    public bool Sensors { get; } = sensors;
}

/// <summary>
/// A second's new readings with what they change of the view and the status, sent with the event so the page need not
/// ask for them: each call across WebView2 costs more than the reading.
/// </summary>
public sealed class WindowReadingsEventArgs(WindowView view, WindowStatus status) : EventArgs
{
    public WindowView View { get; } = view;

    public WindowStatus Status { get; } = status;
}

/// <summary>The settings as the page reads them.</summary>
public static class PageSettings
{
    /// <summary>
    /// The settings, every overlay without a name the user typed named from where it sits, and every item without one
    /// named as <see cref="Names.OfItems"/> names it, its sensor as <paramref name="known"/> names it.
    /// </summary>
    public static ThermiConfig Of(ThermiConfig config, Texts texts, Snapshot? known)
    {
        if (config.Overlays.All(overlay => overlay.Name is not null && overlay.Items.All(item => item.Name is not null)))
        {
            return config;
        }

        var names = Names.OfItems(config, known, texts);
        return config with
        {
            Overlays = [.. config.Overlays.Select((overlay, at) => overlay with
            {
                Name = Names.OfOverlays(config, texts)[at],
                Items = [.. overlay.Items.Select(item => item with { Name = names[item.Id] })],
            })],
        };
    }
}
