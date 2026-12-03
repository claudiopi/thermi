using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.App.SettingsFile;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.MacOS.Hotkeys;
using Thermi.MacOS.Logging;
using Thermi.MacOS.Overlay;

namespace Thermi.MacOS.MenuBar;

/// <summary>
/// thermi's menu and an overlay's as the Mac's own menus, from the menu bar or a right-click on an overlay: Core's rows, each
/// with the text every OS's menu gives it, a check where one is chosen, a separator between groups, a grayed row's note
/// beside its text, and a hotkey beside its entry as ⌃⌥⇧⌘; and the row chosen done by <see cref="MenuChoices"/>, as on every
/// OS, once the menu has closed. macOS's menus mark no access key and no default entry. On AppKit's main thread.
/// </summary>
internal sealed partial class MacMenus(OverlayParts parts, IReadOnlyList<DesktopOverlay> overlays, ISensorFeed feed) : IMenuHost, IDisposable
{
    // Where macOS keeps Activity Monitor, which "Open Activity Monitor" opens as the person.
    private const string ActivityMonitor = "/System/Applications/Utilities/Activity Monitor.app";

    // The overlay's menu last shown, kept until the next: AppKit sends a chosen row's action as the menu closes.
    private NSMenu? _shown;

    public Settings Settings => parts.Settings;

    public GestureUndo? Gestures => parts.Gestures;

    public ItemHistory History => parts.History;

    public int Overlays => overlays.Count;

    /// <summary>
    /// thermi's menu, with no <paramref name="overlay"/>, or that overlay's, on <paramref name="item"/> or its edge, from
    /// the menu bar when <paramref name="fromTray"/>; an overlay that does not show has thermi's.
    /// </summary>
    public NSMenu Menu(int? overlay, string? item, bool fromTray)
    {
        var shown = overlay < Math.Min(Settings.Config.Overlays.Count, overlays.Count) ? overlay : null;
        var (now, place) = MenuChoices.Now(Settings, parts.Gestures, parts.Visibility.HideOverlays, feed.State, parts.Culture, feed.Latest, shown);
        var state = now with
        {
            Screens = parts.Screens().Screens,
            CanCopy = shown is { } on ? overlays[on].Painted is not null : overlays.Any(each => each.Painted is not null),
        };
        var rows = shown is { } at ? Menus.OfOverlay(place.Config, at, state, item, fromTray) : Menus.Thermis(place.Config, state);
        return Built(rows, place, shown, submenu: false);
    }

    /// <summary>
    /// Shows overlay <paramref name="overlay"/>'s menu at the pointer's x, a point of thermi's, on <paramref name="item"/> or
    /// its edge, below the overlay or above it as its monitor's visible frame has room, so it covers none of its pills; back
    /// once the menu closed. The overlay's tooltips wait while it is open.
    /// </summary>
    public void Show(int overlay, Position cursor, string? item)
    {
        if (overlay >= overlays.Count || overlays[overlay].Box is not { } box)
        {
            return;
        }

        _shown?.Dispose();
        var menu = _shown = Menu(overlay, item, fromTray: false);
        var screens = parts.Screens();
        var screen = screens.Screens.FirstOrDefault(each => each.Bounds.Contains(cursor))?.Work ?? box;
        var height = (int)Math.Ceiling(menu.Size.Height);
        var spot = MenuSpots.Beside(box, cursor, screen, height);
        var top = spot.Side == MenuSide.Below ? spot.Anchor.Bottom : spot.Anchor.Top - height;
        var tips = overlays[overlay].Tips;
        tips.Quiet(Hush.Menu, quiet: true);
        var opened = parts.Time.GetTimestamp();
        try
        {
            var chosen = Pop(parts, menu, each => each.PopUpMenu(null, new CGPoint(spot.Anchor.Left, screens.Top - top), null));
            var open = (long)parts.Time.GetElapsedTime(opened).TotalMilliseconds;
            parts.Log.MenuClosed(overlay + 1, open, chosen);
        }
        finally
        {
            tips.Quiet(Hush.Menu, quiet: false);
        }
    }

    /// <summary>
    /// Pops <paramref name="menu"/> up as <paramref name="popUp"/> does, with thermi in front, as Windows' takes the foreground
    /// for its own: the menu of an app behind, as an agent always is, gets neither the keys nor a click away from it, and
    /// never closes. The app that was in front goes back there once it closed. Whether an entry was chosen.
    /// </summary>
    internal static bool Pop(OverlayParts parts, NSMenu menu, Func<NSMenu, bool> popUp)
    {
        var front = NSWorkspace.SharedWorkspace.FrontmostApplication;
#pragma warning disable CA1422 // macOS 14's activate() waits for the app in front to yield, which a click on an overlay never asks.
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
#pragma warning restore CA1422
        var entries = menu.Items.Count(item => !item.IsSeparatorItem).ToString(CultureInfo.InvariantCulture);
        var center = NSNotificationCenter.DefaultCenter;
        var tracking = center.AddObserver(NSMenu.DidBeginTrackingNotification, _ => parts.TraceAbout(TraceEvents.MenuOpens, entries), menu);
        var chosen = false;
        try
        {
            chosen = popUp(menu);
        }
        finally
        {
            center.RemoveObserver(tracking);
            tracking.Dispose();
            if (front is not null && front.ProcessIdentifier != Environment.ProcessId)
            {
                _ = front.Activate(NSApplicationActivationOptions.Default);
            }
        }

        // After the chosen entry's own post, so what it did is done once the menu says it closed.
        parts.Post(() => parts.TraceAbout(TraceEvents.MenuClosed, chosen ? "chosen" : "none"));
        return chosen;
    }

    public EditResult Settle(ThermiConfig before, ThermiConfig after) => parts.Settle(before, after);

    public void OpenSettings(int overlay, string? item) => parts.OpenSettings(overlay, item);

    public void OpenSize(int overlay) => parts.Window.OpenSize(overlay);

    // The service is the person's agent, which thermi register loads again where it is missing or unloaded, as Windows'
    // menu starts its service; launchd then starts it at the overlay's next read of its socket.
    public void Reach(MenuEntry entry, int overlay)
    {
        if (entry == MenuEntry.TaskManager)
        {
            using var monitor = NSUrl.FromFilename(ActivityMonitor);
            _ = NSWorkspace.SharedWorkspace.OpenUrl(monitor);
        }
        else if (entry == MenuEntry.CopyImage && overlay < overlays.Count && overlays[overlay].Png() is { } png)
        {
            var board = NSPasteboard.GeneralPasteboard;
            _ = board.ClearContents();
            using var data = NSData.FromArray(png);
            _ = board.SetDataForType(data, "public.png");
        }
        else if (entry == MenuEntry.StartSensors)
        {
            Register();
        }
    }

    public void UndoGesture(int overlay)
    {
        if (parts.Gestures.Take() is { } back)
        {
            Settings.Edit(back);
        }
    }

    public void Separate(int overlay, string item) => overlays[overlay].Separate(item);

    public void HideOverlays(bool hidden) => parts.Visibility.HideOverlays = hidden;

    // With 0, which launchd takes for an end the person chose, so it starts the overlay again only at the next login.
    public void Exit() => OverlayHost.Stop();

    public void RequestPaint() => parts.RequestPaint();

    public void Dispose() => _shown?.Dispose();

    private NSMenu Built(IReadOnlyList<MenuRow> rows, MenuPlace place, int? overlay, bool submenu)
    {
#pragma warning disable CA2000 // A menu keeps its items, and an item its submenu, as long as they live.
        var menu = new NSMenu { AutoEnablesItems = false };
        foreach (var row in rows)
        {
            if (row.Starts && menu.Count > 0)
            {
                menu.AddItem(NSMenuItem.SeparatorItem);
            }

            var text = MenuTexts.TextOf(row, place, submenu);
            var entry = new NSMenuItem(row.Note is { } note ? $"{text} ({place.Texts.Of(note)})" : text)
            {
                State = row.Checked ? NSCellStateValue.On : NSCellStateValue.Off,
                Enabled = !row.Heading,
            };
            MacKeys.Show(entry, row.Hotkey);
            if (row.Entries.Count > 0)
            {
                entry.Submenu = Built(row.Entries, place with { Overlay = row.Overlay ?? place.Overlay }, overlay, submenu: true);
            }
            else if (!row.Heading)
            {
                entry.Activated += (_, _) => parts.Post(() => Chosen(row, overlay));
            }

            menu.AddItem(entry);
        }
#pragma warning restore CA2000

        return menu;
    }

    private void Chosen(MenuRow row, int? overlay)
    {
        try
        {
            MenuChoices.Choose(this, row, overlay);
        }
#pragma warning disable CA1031 // The next choice finds thermi as it was.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            parts.Log.MenuFailed(row.Entry, ex);
        }
    }

    private void Register()
    {
        var program = Environment.ProcessPath ?? "thermi";
        try
        {
            using var started = Process.Start(new ProcessStartInfo(program, ["register"]) { UseShellExecute = false });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            NotRegistered(parts.Log, program, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Program} did not start to register the sensors' service again")]
    private static partial void NotRegistered(ILogger logger, string program, Exception error);
}
