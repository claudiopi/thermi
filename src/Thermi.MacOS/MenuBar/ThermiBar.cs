using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.Core.Pipe;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.MacOS.Hotkeys;
using Thermi.MacOS.Link;
using Thermi.MacOS.Overlay;

namespace Thermi.MacOS.MenuBar;

/// <summary>
/// What the overlay's host keeps in step with each paint beyond the overlays: thermi's items in the menu bar, which take
/// the taskbar's tray's place, with their menus, and the hotkeys; and what a start of thermi asks, which thermi's menu
/// answers, as on every OS (<see cref="Launches"/>). A Mac's thermi has no Dock icon, so its item's menu is where the
/// person finds "Show overlays", "Hide overlays" and "Settings…". On AppKit's main thread.
/// </summary>
internal sealed class ThermiBar : IDisposable
{
    private readonly OverlayParts _parts;
    private readonly StatusItems _items;
    private readonly MacHotkeys _hotkeys;

    public ThermiBar(OverlayParts parts, IReadOnlyList<DesktopOverlay> overlays, ISensorFeed feed, TraceEvents trace, WindowChannel window)
    {
        _parts = parts;
        Menus = new MacMenus(parts, overlays, feed);
        _items = new StatusItems(parts, Menus);
        _hotkeys = new MacHotkeys(parts, trace, window.TellHotkeys);
        window.Asked = Asked;
        window.Rest = _hotkeys.Rest;
    }

    /// <summary>
    /// The ask of the start that started this overlay, done once the settings are read: <c>thermi show</c> shows every
    /// overlay, as starting it to see them; any other start shows what the person left showing.
    /// </summary>
    public LaunchAsk Owed { get; set; }

    /// <summary>The one host of thermi's menus, which a right-click on an overlay opens too.</summary>
    public MacMenus Menus { get; }

    public void Refresh(ThermiConfig config, TrayInput input)
    {
        _hotkeys.Update(config);
        _items.Refresh(config, input);
        if (Owed == LaunchAsk.Show && _parts.Settings.Loaded)
        {
            Owed = LaunchAsk.Open;
            _parts.Post(() => Asked(LaunchAsk.Show));
        }
    }

    public void Dispose()
    {
        _items.Dispose();
        _hotkeys.Dispose();
        Menus.Dispose();
    }

    private void Asked(LaunchAsk ask)
    {
        if (Launches.RowOf(ask, _parts.Settings.Config, _parts.Visibility.HideOverlays) is { } row)
        {
            MenuChoices.Choose(Menus, row, null);
        }
    }
}
