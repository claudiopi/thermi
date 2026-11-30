using Thermi.App.SettingsFile;
using Thermi.Core.Editing;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Tray;

namespace Thermi.App.Gestures;

/// <summary>What a start of thermi asks the overlay that already runs: a plain <c>thermi</c>, or its command.</summary>
internal enum LaunchAsk
{
    Open,
    Show,
    Hide,
    Settings,
}

/// <summary>
/// What a start of thermi does, on every OS: in the overlay that already runs, the row of thermi's menu it chooses, which
/// the menu's own code then does; where none runs, what the overlay it starts shows; and the entries thermi's own icon
/// offers, Windows' jump list and Linux's launcher actions, which a Mac's menu bar item finds in thermi's own menu.
/// </summary>
internal static class Launches
{
    public const string ShowCommand = "show";

    public const string HideCommand = "hide";

    public const string SettingsCommand = "settings";

    /// <summary>The option of a plain start from thermi's icon, where the OS does not tell it: Linux's launcher.</summary>
    public const string IconOption = "--from-icon";

    /// <summary>The entries of thermi's own icon, in their order: each with the text of thermi's menu and the command it starts thermi with.</summary>
    public static IReadOnlyList<(MenuEntry Entry, string Command)> Tasks { get; } =
        [(MenuEntry.ShowOverlays, ShowCommand), (MenuEntry.HideOverlays, HideCommand), (MenuEntry.Settings, SettingsCommand)];

    /// <summary>
    /// The row a start chooses, or null for none: a plain start takes the way back while the person hid every overlay, and
    /// else opens the window, as starting an app again brings up its main window; <c>show</c> takes the way back whatever
    /// is hidden, <c>hide</c> hides what shows, and <c>settings</c> opens the window.
    /// </summary>
    public static MenuRow? RowOf(LaunchAsk ask, ThermiConfig config, bool hideOverlays)
    {
        var noneShows = OverlayVisibility.NoneShows(config, hideOverlays);
        return ask switch
        {
            LaunchAsk.Show => Menus.WayBack(config, hideOverlays),
            LaunchAsk.Hide => noneShows ? null : new MenuRow(MenuEntry.HideOverlays),
            LaunchAsk.Open when noneShows && Menus.WayBack(config, hideOverlays) is { } back => back,
            LaunchAsk.Open or LaunchAsk.Settings => new MenuRow(MenuEntry.Settings),
            _ => null,
        };
    }

    /// <summary>
    /// The settings an overlay that this start starts shows: every overlay, for <c>show</c> and for a plain start from
    /// thermi's icon, which launches the app to see it; as saved for any other, as the one at sign-in, which keeps what the
    /// person hid. "Hide overlays" is never saved, so it is clear already.
    /// </summary>
    public static ThermiConfig AtStart(LaunchAsk ask, bool fromIcon, ThermiConfig config) =>
        ShowsAll(ask, fromIcon)
            ? Enumerable.Range(0, config.Overlays.Count).Aggregate(config, (shown, at) => OverlayEdits.SetHidden(shown, at, hidden: false).Config)
            : config;

    /// <summary>Writes <see cref="AtStart"/> into the settings before the overlay starts, so it shows from its first paint.</summary>
    public static async Task ShowAtStartAsync(ConfigStore store, LaunchAsk ask, bool fromIcon)
    {
        if (ShowsAll(ask, fromIcon) && File.Exists(store.FilePath))
        {
            _ = await store.WriteAsync(config => AtStart(ask, fromIcon, config)).ConfigureAwait(false);
        }
    }

    private static bool ShowsAll(LaunchAsk ask, bool fromIcon) => ask == LaunchAsk.Show || (ask == LaunchAsk.Open && fromIcon);
}
