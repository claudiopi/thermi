using Thermi.Core.Translations;

namespace Thermi.MacOS.Window;

/// <summary>
/// The window's own menu bar, which AppKit shows while the window's app is in front: its app menu, whose title the Mac
/// names after the app and whose Quit, ⌘Q, closes the window alone, the overlay's process being another; Edit, whose
/// entries a text field of the page takes, as every Mac's; and Window, where macOS adds its tiling and its windows. The
/// page's own shortcuts reach it first, so ⌘V there pastes a look outside a text field.
/// </summary>
internal static class WindowMenu
{
    public static NSMenu Of(Texts texts)
    {
#pragma warning disable CA2000 // A menu keeps its items, and the menu bar its menus, as long as they live.
        var bar = new NSMenu();
        bar.AddItem(Holding(new NSMenu(), (texts.Of(WindowText.QuitWindow), "terminate:", "q")));
        bar.AddItem(Holding(
            new NSMenu(texts.Of(WindowText.EditMenu)),
            (texts.Of(WindowText.Cut), "cut:", "x"),
            (texts.Of(WindowText.Copy), "copy:", "c"),
            (texts.Of(WindowText.Paste), "paste:", "v"),
            (texts.Of(WindowText.SelectAll), "selectAll:", "a")));
        var window = new NSMenu(texts.Of(WindowText.WindowMenu));
        bar.AddItem(Holding(
            window,
            (texts.Of(WindowText.Minimize), "performMiniaturize:", "m"),
            (texts.Of(WindowText.Zoom), "performZoom:", ""),
            (texts.Of(UiText.Close), "performClose:", "w")));
        NSApplication.SharedApplication.WindowsMenu = window;
        return bar;
    }

    private static NSMenuItem Holding(NSMenu menu, params (string Title, string Action, string Key)[] entries)
    {
        foreach (var (title, action, key) in entries)
        {
            menu.AddItem(new NSMenuItem(title, new ObjCRuntime.Selector(action), key));
        }

        return new NSMenuItem(menu.Title) { Submenu = menu };
#pragma warning restore CA2000
    }
}
