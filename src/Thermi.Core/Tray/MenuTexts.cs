using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Updates;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Core.Tray;

/// <summary>
/// One entry: <see cref="Overlay"/> names the overlay a submenu, a "Show" or a "Hide" is about, <see cref="Look"/> the saved
/// look it puts on, null for Default, <see cref="Item"/> the item an edit or a separate is about, and <see cref="Graph"/>
/// the graph a choice of the Graph submenu draws; <see cref="Entries"/> is a submenu's.
/// </summary>
public sealed record MenuRow(MenuEntry Entry, bool Checked = false, bool Default = false)
{
    public int? Overlay { get; init; }

    public string? Look { get; init; }

    public string? Item { get; init; }

    /// <summary>The fan whose row "Fan speed…" opens, by the id of the sensor its item reads, its speed's or its duty's.</summary>
    public string? Fan { get; init; }

    public GraphStyle? Graph { get; init; }

    /// <summary>The size a choice of the Size submenu sets: a preset's, or one step from what the overlay shows.</summary>
    public double? Size { get; init; }

    /// <summary>
    /// True for a row shown grayed, which nothing chooses: one that only says what the menu acts on, or an entry refused
    /// now, with its <see cref="Note"/>.
    /// </summary>
    public bool Heading { get; init; }

    /// <summary>Why an entry is grayed, shown beside it as a hotkey is.</summary>
    public MenuEntry? Note { get; init; }

    public bool Starts { get; init; }

    /// <summary>The hotkey shown beside the entry, as the file writes it, or null.</summary>
    public string? Hotkey { get; init; }

    public IReadOnlyList<MenuRow> Entries { get; init; } = [];

    /// <summary>The newer release <see cref="MenuEntry.Update"/> names and opens the page of.</summary>
    public ReleaseVersion? Release { get; init; }

    /// <summary>Whether the row is one choice of a group, Graph's or Size's presets, of which the checked one is chosen: a radio.</summary>
    public bool Radio => Graph is not null || (Entry == MenuEntry.Size && Entries.Count == 0);
}

/// <summary>Where a menu shows: thermi's own icon's, or an overlay's, from the overlay or its items' icons.</summary>
public sealed record MenuPlace(ThermiConfig Config, Texts Texts, IFormatProvider Numbers, int? Overlay)
{
    /// <summary>The undo entry's text, with the last desktop gesture's name, when the overlay offers one.</summary>
    public string? UndoText { get; init; }

    /// <summary>The last snapshot read, which names an item the file leaves nameless.</summary>
    public Snapshot? Known { get; init; }
}

/// <summary>
/// What the menus show besides the settings: the hide flag, the file's and the service's state, the last desktop gesture's age,
/// the saved looks; and the monitors, whose taskbars cap the sizes offered and whose count offers the mirror.
/// </summary>
public sealed record MenuState(
    bool HideOverlays,
    bool FileBroken,
    ServiceState Service,
    TimeSpan? SinceGesture,
    IReadOnlyList<StyleConfig> SavedLooks)
{
    /// <summary>A release above the running version, which the menus tell of, or null.</summary>
    public ReleaseVersion? Released { get; init; }

    /// <summary>Whether About would offer Restart to update now, which the menus then offer too.</summary>
    public bool Restart { get; init; }

    public IReadOnlyList<Screen> Screens { get; init; } = [];

    /// <summary>Whether the host can put an overlay's picture on the clipboard, which its menu offers only then.</summary>
    public bool CanCopy { get; init; } = true;

    /// <summary>Whether a fan reports, by its speed or its control, which "Fan speed…" is offered for, as the window's Fans tab.</summary>
    public bool Fans { get; init; }

    /// <summary>The menu's overlay's items that read a fan, each with its sensor's id, whose own menus open that fan's row.</summary>
    public IReadOnlyDictionary<string, string> FanItems { get; init; } = new Dictionary<string, string>();

    /// <summary>Whether the host shows a mirrored overlay's copies, which its menu offers Mirror only then: a Mac shows none.</summary>
    public bool CanMirror { get; init; } = true;
}

/// <summary>What each row of <see cref="Menus"/> reads, as every OS's menus show it.</summary>
public static class MenuTexts
{
    /// <summary>A row's text: the translation of its entry, or a variant that depends on where the menu is shown.</summary>
    public static string TextOf(MenuRow row, MenuPlace place, bool submenu)
    {
        var (config, texts, entry) = (place.Config, place.Texts, row.Entry);
        var several = place.Overlay is null && !submenu && config.Overlays.Count > 1;
        HostText? local = (entry, submenu, several) switch
        {
            (MenuEntry.ShowOverlay, true, _) => HostText.Show,
            (MenuEntry.ShowOverlay, false, _) when config.Overlays.Count == 1 => HostText.ShowTheOverlay,
            (MenuEntry.HideThisOverlay, true, _) => HostText.Hide,
            (MenuEntry.ClickThrough, _, true) => HostText.ClickThroughAll,
            (MenuEntry.Lock, _, true) => HostText.LockAll,
            _ => null,
        };
        if (local is { } text)
        {
            return texts.Of(text);
        }

        if (entry is MenuEntry.ShowOverlay or MenuEntry.Overlay)
        {
            return texts.Format(place.Numbers, entry, NameOf(config, row.Overlay ?? 0, texts));
        }

        if (entry == MenuEntry.Update)
        {
            return texts.Format(place.Numbers, entry, row.Release);
        }

        if (entry is MenuEntry.EditItem or MenuEntry.Separate)
        {
            return texts.Format(place.Numbers, entry, Menus.NameOf(config, row, place.Known, texts, place.Numbers));
        }

        return ChoiceOf(row, place) ?? texts.Of(entry);
    }

    /// <summary>What shows beside a row, as a shortcut does: its hotkey, or why it is grayed; null for neither.</summary>
    public static string? Beside(MenuRow row, Texts texts) => row.Hotkey ?? (row.Note is { } note ? texts.Of(note) : null);

    public static string NameOf(ThermiConfig config, int overlay, Texts texts) =>
        overlay >= config.Overlays.Count ? "" : OverlayNames.Of(config, overlay, texts);

    private static string? ChoiceOf(MenuRow row, MenuPlace place) =>
        row.Graph is { } graph ? place.Texts.Of(graph)
        : row is { Entry: MenuEntry.Size, Size: { } size } ? place.Texts.Format(place.Numbers, HostText.SizePercent, Math.Round(size * 100))
        : row.Entry == MenuEntry.Look ? row.Look
        : row.Entry == MenuEntry.UndoGesture ? place.UndoText
        : null;
}
