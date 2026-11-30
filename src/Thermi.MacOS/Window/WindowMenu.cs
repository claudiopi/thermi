using Thermi.Core.Translations;

namespace Thermi.MacOS.Window;

/// <summary>
/// The window's own menu bar, which AppKit shows while the window's app is in front: its app menu, whose first item the Mac
/// names after the app, and which closes the window with ⌘W.
/// </summary>
internal static class WindowMenu
{
    public static NSMenu Of(Texts texts)
    {
#pragma warning disable CA2000 // A menu keeps its items, and the menu bar its menus, as long as they live.
        var app = new NSMenu();
        app.AddItem(new NSMenuItem(texts.Of(UiText.Close), new ObjCRuntime.Selector("performClose:"), "w"));
        var item = new NSMenuItem { Submenu = app };
        var bar = new NSMenu();
        bar.AddItem(item);
#pragma warning restore CA2000
        return bar;
    }
}
