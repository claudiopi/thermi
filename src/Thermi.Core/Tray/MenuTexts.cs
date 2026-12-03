using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Core.Tray;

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
/// the saved looks and an update; and the monitors, whose taskbars cap the sizes offered and whose count offers the mirror.
/// </summary>
public sealed record MenuState(
    bool HideOverlays,
    bool FileBroken,
    ServiceState Service,
    TimeSpan? SinceGesture,
    IReadOnlyList<StyleConfig> SavedLooks,
    bool UpdateReady)
{
    public IReadOnlyList<Screen> Screens { get; init; } = [];

    /// <summary>Whether the host can put an overlay's picture on the clipboard, which its menu offers only then.</summary>
    public bool CanCopy { get; init; } = true;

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
