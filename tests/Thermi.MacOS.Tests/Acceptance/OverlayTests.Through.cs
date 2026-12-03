using Thermi.App.Gestures;
using Thermi.Core.Settings;
using Thermi.MacOS.Tests.Desktop;
using Screen = Thermi.MacOS.Tests.Desktop.Screen;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>What the overlay leaves to the windows under it on the Mac (R9): a click where it draws nothing, and VoiceOver.</summary>
public sealed partial class OverlayTests
{
    // Where it draws nothing, the click is the window's, which keeps the focus, the pointer come first; thermi is an agent app.
    private static async Task ClicksThroughAsync(
        TestMac mac, SessionProcess window, SessionProcess thermi, Picture picture, Position at, double scale, CancellationToken cancel)
    {
        // Off the resize corner, which takes the pointer though nothing is drawn there.
        var (x, y) = picture.Nothing((int)Math.Ceiling(OverlayPress.CornerSize * scale));
        var empty = (X: at.X + (int)(x / scale), Y: at.Y + (int)(y / scale));
        var clicked = window.Error.NextAsync(line => line == "click", cancel);
        await mac.ClickAsync(thermi, empty, cancel);
        await clicked;
        Assert.Equal(window.Id, await Screen.FrontAsync(mac.Session, cancel));
        Assert.Equal("UIElement", await Screen.AppKindAsync(mac.Session, thermi.Id, cancel));
        await StaysOutOfTheWayAsync(mac, thermi, (at, empty), cancel);
    }

    // Above the Dock and below every menu, a value's tooltip too; no window VoiceOver stops at but menu bar and menus, while a
    // value's tooltip shows and once it went.
    private static async Task StaysOutOfTheWayAsync(TestMac mac, SessionProcess thermi, (Position Overlay, (int X, int Y) Empty) at, CancellationToken cancel)
    {
        var tip = Traced.NextAsync(thermi.Error, Traced.TipShown, cancel);
        await Input.MoveAsync(mac.Session, at.Overlay.X + 8, at.Overlay.Y + 8, cancel);
        await tip;
        var levels = (await Screen.WindowsAsync(mac.Session, thermi.Id, cancel)).Select(shown => shown.Level);
        Assert.All(levels, level => Assert.InRange(level, Screen.DockLevel + 1, Screen.PopUpMenuLevel - 1));
        await NoElementAsync(mac, thermi, cancel);
        var gone = Traced.NextAsync(thermi.Error, Traced.TipGone, cancel);
        await Input.MoveAsync(mac.Session, at.Empty.X, at.Empty.Y, cancel);
        await gone;
        await NoElementAsync(mac, thermi, cancel);
    }

    private static async Task NoElementAsync(TestMac mac, SessionProcess thermi, CancellationToken cancel)
    {
        var found = await Screen.AccessibleAsync(mac.Session, thermi.Id, cancel);
        Assert.True(found.All(each => each.Split(' ')[0] is "AXMenuBar" or "AXMenu"), $"VoiceOver stops at thermi's {string.Join("; ", found)}.");
    }
}
