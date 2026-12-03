using System.Text.Json.Nodes;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.MacOS.Tests.Desktop;
using Screen = Thermi.MacOS.Tests.Desktop.Screen;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The rules of spec 002's gestures on the Mac (R13), the overlay's menu beside it (R12), its values' tooltips (R25), and
/// the menu bar as the Mac's taskbar, with no room for an overlay (R24), which keeps whole inside its visible frame (R11).
/// </summary>
public sealed partial class OverlayTests
{
    public enum Gesture
    {
        TakenByMissionControl,
        UnderAWindowAbove,
        ResizeCorner,
        OptionHeld,
        ClickThrough,
    }

    public enum Menu
    {
        AtTheTop,
        AtTheBottom,
        CopyAsImage,
    }

    public enum Tip
    {
        PointerComesOver,
        StillPointer,
        CriticalCpu,
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Gesture.TakenByMissionControl)]
    [InlineData(Gesture.UnderAWindowAbove)]
    [InlineData(Gesture.ResizeCorner)]
    [InlineData(Gesture.OptionHeld)]
    [InlineData(Gesture.ClickThrough)]
    public async Task GesturesKeepSpec002sRulesOnMacOS(Gesture row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var at = new Position(main.X + 200, main.Y + 200);
        var overlay = OverlayConfig.First with { Position = at, ClickThrough = row == Gesture.ClickThrough };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [overlay] }, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var before = ThermiConfigJson.Write(await mac.ReadSettingsAsync(cancel));
        var pill = (X: at.X + 8, Y: at.Y + 8);

        Func<Task> gesture = row switch
        {
            Gesture.TakenByMissionControl => () => TakenAwayAsync(mac, thermi, pill, before, cancel),
            Gesture.UnderAWindowAbove => () => LandsUnderAWindowAsync(mac, thermi, pill, before, cancel),
            Gesture.ResizeCorner => () => ResizesFromTheCornerAsync(mac, thermi, cancel),
            Gesture.OptionHeld => () => LandsWhereLetGoAsync(mac, thermi, pill, main, cancel),
            Gesture.ClickThrough => () => PassesThroughAsync(mac, thermi, pill, before, cancel),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown gesture."),
        };
        await gesture();
    }

    // Mission Control takes the pointer mid-drag, as ⌘-Tab and a screenshot do: the drag ends as Esc ends it. It opens
    // from its app, as the Dock opens it for ⌃↑.
    private static async Task TakenAwayAsync(TestMac mac, SessionProcess thermi, (int X, int Y) pill, string before, CancellationToken cancel)
    {
        var dropped = Traced.NextAsync(thermi.Error, Traced.Dropped, cancel);
        await mac.DragAsync(thermi, pill, (pill.X + 300, pill.Y + 200), cancel, letGo: false);
        await mac.Session.RunAsync("open", ["-a", "Mission Control"], cancel: cancel);
        try
        {
            await dropped;
        }
        finally
        {
            // Mission Control left open would take the next test's every click.
            await Input.KeyAsync(mac.Session, Input.Escape, CancellationToken.None);
            await Input.LetGoAsync(mac.Session, pill.X + 300, pill.Y + 200, CancellationToken.None);
        }

        // Two of thermi's seconds, as Mission Control slides away before the next test presses anything.
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
        Assert.Equal(before, ThermiConfigJson.Write(await mac.ReadSettingsAsync(cancel)));
    }

    // A window of another program's above the overlay that takes no pointer, as a notification, the volume's or a cursor
    // highlighter's: the drag under it lands, as only the system's own windows take the pointer away.
    private static async Task LandsUnderAWindowAsync(TestMac mac, SessionProcess thermi, (int X, int Y) pill, string before, CancellationToken cancel)
    {
        await Screen.ShowWindowAsync(mac.Session, (pill.X - 100, pill.Y - 100, 600, 400), fullScreen: false, cancel, Screen.ScreenSaverLevel);
        // Its app comes in front as it shows: one of thermi's seconds passes before the pointer comes, as a person's would.
        await TestMac.PaintedAsync(thermi, cancel);
        var to = (X: pill.X + 200, Y: pill.Y + 100);
        var dropped = Traced.NextAsync(thermi.Error, Traced.Dropped, cancel);
        await mac.DragAsync(thermi, pill, to, cancel, letGo: false);
        // Held for two of thermi's seconds, through many of the press watch's looks, a tenth of a second apart.
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
        await Input.LetGoAsync(mac.Session, to.X, to.Y, cancel);
        await dropped;

        Assert.NotEqual(before, ThermiConfigJson.Write(await mac.ReadSettingsAsync(cancel)));
    }

    // Near the top right corner, where a snap would take it, ⌥ lands it where it was let go, with no snap: 20 points from
    // the visible frame's top and right edges, whole on the monitor, which no drop leaves an overlay past.
    private static async Task LandsWhereLetGoAsync(TestMac mac, SessionProcess thermi, (int X, int Y) pill, Area main, CancellationToken cancel)
    {
        var shown = await OverlayBoundsAsync(mac, thermi, cancel);
        var to = (X: main.X + main.Width - shown.Width - 20 + 8, Y: main.Y + 20 + 8);
        var landed = Traced.NextAsync(thermi.Error, Traced.Dropped, cancel);
        await mac.DragAsync(thermi, pill, to, cancel, modifiers: Input.Option);
        await landed;
        var placed = (await mac.ReadSettingsAsync(cancel)).Overlays[0];

        Assert.Null(placed.Snap);
        Assert.Equal(new Position(to.X - 8, to.Y - 8), placed.Position);
    }

    // The resize corner, the floating overlay's bottom right, grows it a step at a time as it is dragged, and its
    // double-click takes it back to 100 %.
    private static async Task ResizesFromTheCornerAsync(TestMac mac, SessionProcess thermi, CancellationToken cancel)
    {
        var shown = await OverlayBoundsAsync(mac, thermi, cancel);
        var corner = (X: shown.X + shown.Width - 3, Y: shown.Y + shown.Height - 3);
        var dropped = Traced.NextAsync(thermi.Error, Traced.Dropped, cancel);
        await mac.DragAsync(thermi, corner, (corner.X + 80, corner.Y + 20), cancel);
        await dropped;
        var grown = (await mac.ReadSettingsAsync(cancel)).Overlays[0].Size;
        var bigger = await OverlayBoundsAsync(mac, thermi, cancel);
        var back = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await mac.ClickAsync(thermi, (bigger.X + bigger.Width - 3, bigger.Y + bigger.Height - 3), cancel, times: 2);
        await back;

        Assert.True(grown > 1, $"The corner left the overlay at {grown}.");
        Assert.Equal(1, (await mac.ReadSettingsAsync(cancel)).Overlays[0].Size, 6);
    }

    // A click-through overlay takes no gesture: the press is the window's under it, and neither a drag nor ⌘ and the wheel
    // changes the file.
    private static async Task PassesThroughAsync(TestMac mac, SessionProcess thermi, (int X, int Y) pill, string before, CancellationToken cancel)
    {
        var window = await Screen.ShowWindowAsync(mac.Session, (pill.X - 100, pill.Y - 100, 600, 400), fullScreen: false, cancel);
        var clicked = window.Error.NextAsync(line => line == "click", cancel);
        await mac.DragAsync(thermi, pill, (pill.X + 200, pill.Y + 100), cancel);
        await clicked;
        await Input.CommandWheelAsync(mac.Session, pill.X, pill.Y, 1, cancel);
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);

        Assert.Equal(before, ThermiConfigJson.Write(await mac.ReadSettingsAsync(cancel)));
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Menu.AtTheTop)]
    [InlineData(Menu.AtTheBottom)]
    [InlineData(Menu.CopyAsImage)]
    public async Task TheOverlaysMenuOpensBesideItOnMacOS(Menu row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0];
        // thermi preview paints one second, which a graph, growing each second, then draws unlike the overlay that copies it.
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [TestMac.Steady] }, cancel);
        var picture = await mac.PreviewAsync(main.Scale, cancel);
        var y = row == Menu.AtTheBottom ? main.Visible.Y + main.Visible.Height - (int)(picture.Height / main.Scale) - 10 : main.Visible.Y + 10;
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [TestMac.Steady with { Position = new(main.Visible.X + 200, y) }] }, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var pill = (X: main.Visible.X + 208, Y: y + 8);
        var shown = await OverlayBoundsAsync(mac, thermi, cancel);

        if (row == Menu.CopyAsImage)
        {
            var state = new MenuState(false, false, ServiceState.Running, null, [], false);
            var entries = Menus.OfOverlay(ThermiConfig.New with { Overlays = [TestMac.Steady] }, 0, state, TestMac.Steady.Items[0].Id).ToList();
            await mac.MenuClickAsync(thermi, pill, cancel);
            await MenuReader.ChooseAsync(mac.Session, thermi, entries, MenuEntry.CopyImage, cancel);
            var copied = await Screen.ClipboardPictureAsync(mac.Session, cancel);
            Assert.Equal(0, copied?.Differing(picture));
            return;
        }

        await mac.MenuClickAsync(thermi, pill, cancel);
        // The screen with the menu, kept for a person to see beside the overlay where Screen.Kept names a folder.
        await Screen.CaptureAsync(mac.Session, (main.Visible.X, main.Visible.Y, main.Visible.Width, main.Visible.Height), cancel);
        var menu = await MenuReader.BoundsAsync(mac.Session, thermi, cancel);
        await MenuReader.EscapedAsync(mac.Session, thermi, cancel);

        // Below the overlay where there is room, above it at the bottom of the monitor; over none of its pills either way.
        Assert.True(row == Menu.AtTheTop ? menu.Y >= shown.Y + shown.Height : menu.Y + menu.Height <= shown.Y, $"The menu {menu} covers the overlay {shown}.");
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Tip.PointerComesOver)]
    [InlineData(Tip.StillPointer)]
    [InlineData(Tip.CriticalCpu)]
    public async Task ValueTooltipsShowOnMacOS(Tip row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0];
        var at = new Position(main.Visible.X + 200, main.Visible.Y + 300);
        // Every value critical, the CPU's under it, with thermi's load on every core the busiest program.
        var critical = row == Tip.CriticalCpu;
        List<ItemConfig> items = [.. OverlayConfig.First.Items.Select(item => critical ? item with { Threshold = new Threshold(0, 0) } : item)];
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [OverlayConfig.First with { Position = at, Items = items }] }, cancel);
        await Input.MoveAsync(mac.Session, at.X - 100, at.Y - 100, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var named = critical
            ? thermi.Error.NextAsync(line => Traced.Of(line) is { Event: Traced.Busiest, About: "thermi" }, "thermi named busiest", cancel) : null;
        _ = critical ? mac.Session.Start(Built.Thermi, ["cpu-load", "30"]) : null;
        var shown = await OverlayBoundsAsync(mac, thermi, cancel);
        var windows = await Screen.WindowsAsync(mac.Session, thermi.Id, cancel);
        await PointAtAValueAsync(mac, thermi, row, at, cancel);
        // The critical CPU's tooltip names what is busiest on it, as the person's own programs show it.
        await (named ?? Task.CompletedTask);
        var tip = Assert.Single((await Screen.WindowsAsync(mac.Session, thermi.Id, cancel)).Except(windows));
        var gone = Traced.NextAsync(thermi.Error, Traced.TipGone, cancel);
        await Input.MoveAsync(mac.Session, at.X - 100, at.Y - 100, cancel);
        await gone;

        // Whole on its monitor and above the overlay; gone once the pointer leaves.
        Assert.True(Inside(tip.Bounds, main.Frame), $"The tooltip at {tip.Bounds} is not whole on {main.Frame}.");
        Assert.True(tip.Bounds.Y + tip.Bounds.Height <= shown.Y, $"The tooltip at {tip.Bounds} is not above the overlay at {shown}.");
        Assert.Equal(windows, await Screen.WindowsAsync(mac.Session, thermi.Id, cancel));
    }

    // The pointer rests on the overlay's first value until its tooltip shows: come over it, or still on it as an agent hides
    // the overlay and shows it again.
    private static async Task PointAtAValueAsync(TestMac mac, SessionProcess thermi, Tip row, Position at, CancellationToken cancel)
    {
        var over = row == Tip.StillPointer ? null : Traced.NextAsync(thermi.Error, Traced.TipShown, cancel);
        await Input.MoveAsync(mac.Session, at.X + 8, at.Y + 8, cancel);
        if (row == Tip.StillPointer)
        {
            foreach (var hidden in new[] { "true", "false" })
            {
                var applied = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
                over = hidden == "false" ? Traced.NextAsync(thermi.Error, Traced.TipShown, cancel) : null;
                await mac.Session.RunAsync("thermi-cli", ["edit", $$"""{"kind":"overlay","overlay":0,"field":"hidden","value":{{hidden}}}"""], cancel: cancel);
                await applied;
            }
        }

        await over!;
    }

    // Where the overlay's window is on the screen: thermi's one window that is not in the menu bar.
    private static async Task<Area> OverlayBoundsAsync(TestMac mac, SessionProcess thermi, CancellationToken cancel)
    {
        var windows = await Screen.WindowsAsync(mac.Session, thermi.Id, cancel);
        var (x, y, width, height) = Assert.Single(windows, window => window.Level != Screen.MenuBarLevel).Bounds;
        return new Area(x, y, width, height);
    }

    public enum MenuBar
    {
        SnappedToTheTaskbar,
        DroppedOnTheMenuBar,
        Hiding,
        HiddenAtStart,
        LargerThanTheFrame,
    }

    // Where a file snapped to the taskbar keeps its overlay along it, from the monitor's left edge.
    private const int Offset = 300;

    [Theory(Timeout = Bound.Test)]
    [InlineData(MenuBar.SnappedToTheTaskbar)]
    [InlineData(MenuBar.DroppedOnTheMenuBar)]
    [InlineData(MenuBar.Hiding)]
    [InlineData(MenuBar.HiddenAtStart)]
    [InlineData(MenuBar.LargerThanTheFrame)]
    public async Task TheMenuBarTakesTheTaskbarsPlaceOnMacOS(MenuBar row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        await mac.DockAsync("bottom", hides: false, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0];
        var overlay = row switch
        {
            MenuBar.SnappedToTheTaskbar => TestMac.Steady with { Snap = new SnapConfig(SnapSpot.Taskbar) { Offset = Offset } },
            MenuBar.Hiding or MenuBar.HiddenAtStart => TestMac.Steady with { Snap = new SnapConfig(SnapSpot.TopRight) },
            MenuBar.LargerThanTheFrame => TestMac.Steady with { Position = new(main.Visible.X + 50, main.Visible.Y + 50), Size = OverlayConfig.MaxSize },
            MenuBar.DroppedOnTheMenuBar => TestMac.Steady with { Position = new(main.Visible.X + 300, main.Visible.Y + 300) },
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown row."),
        };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [overlay] }, cancel);
        var picture = await mac.PreviewAsync(main.Scale, cancel);
        var size = ((int)(picture.Width / main.Scale), (int)(picture.Height / main.Scale));
        if (row == MenuBar.HiddenAtStart)
        {
            await mac.MenuBarHidesAsync(true, cancel);
        }

        var thermi = await mac.ShowThermiAsync([], cancel);

        switch (row)
        {
            case MenuBar.SnappedToTheTaskbar:
                // A margin below the menu bar, at its offset along it, as beside a taskbar with no room.
                Assert.Equal(0, await ShownAtAsync(mac, (main.Frame.X + Offset, main.Visible.Y + Snaps.Margin), size, picture, cancel));
                break;
            case MenuBar.DroppedOnTheMenuBar:
                await RefusedOnTheMenuBarAsync(mac, thermi, main, picture, size, cancel);
                break;
            case MenuBar.Hiding:
                await KeepsTheMenuBarsBandAsync(mac, thermi, main, picture, size, cancel);
                break;
            case MenuBar.HiddenAtStart:
                await KeepsABandItNeverSawAsync(mac, thermi, main, size, cancel);
                break;
            case MenuBar.LargerThanTheFrame:
                // Smaller than its size asks, whole inside the visible frame.
                var shown = (await Screen.WindowsAsync(mac.Session, thermi.Id, cancel)).Where(window => window.Level != Screen.MenuBarLevel).ToList();
                Assert.NotEmpty(shown);
                Assert.All(shown, window => Assert.True(Inside(window.Bounds, main.Visible), $"{window.Bounds} is not inside {main.Visible}."));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown row.");
        }
    }

    // A drop onto the menu bar is refused: the file stays as it was, and the overlay where it was.
    private static async Task RefusedOnTheMenuBarAsync(
        TestMac mac, SessionProcess thermi, MacMonitor main, Picture picture, (int Width, int Height) size, CancellationToken cancel)
    {
        var before = ThermiConfigJson.Write(await mac.ReadSettingsAsync(cancel));
        var at = (X: main.Visible.X + 300, Y: main.Visible.Y + 300);
        var dropped = Traced.NextAsync(thermi.Error, Traced.Dropped, cancel);
        await mac.DragAsync(thermi, (at.X + 8, at.Y + 8), (at.X + 8, main.Frame.Y + 4), cancel);
        await dropped;

        Assert.Equal(before, ThermiConfigJson.Write(await mac.ReadSettingsAsync(cancel)));
        Assert.Equal(0, await ShownAtAsync(mac, at, size, picture, cancel));
    }

    // The menu bar starts hiding itself, which grows the visible frame over its band: the overlay in the top right corner keeps
    // below the band, so the menu bar never slides over it, and stays there once it shows again.
    private static async Task KeepsTheMenuBarsBandAsync(
        TestMac mac, SessionProcess thermi, MacMonitor main, Picture picture, (int Width, int Height) size, CancellationToken cancel)
    {
        var corner = (TopRight(main.Visible, size.Width), main.Visible.Y + Snaps.BelowTop);
        foreach (var hides in new[] { true, false })
        {
            await mac.MenuBarHidesAsync(hides, cancel);
            var expected = (hides ? main.Frame.Y : main.Visible.Y, true);
            Assert.Equal(expected, await ToldByAsync(mac, thermi, expected, cancel));
            Assert.Equal(0, await ShownAtAsync(mac, corner, size, picture, cancel));
        }
    }

    // Hidden since before thermi started, the menu bar never showed thermi how tall it is: the overlay keeps below as tall a
    // band as macOS 26's, never nearer the top than with the menu bar shown.
    private static async Task KeepsABandItNeverSawAsync(
        TestMac mac, SessionProcess thermi, MacMonitor main, (int Width, int Height) size, CancellationToken cancel)
    {
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
        var shown = await OverlayBoundsAsync(mac, thermi, cancel);

        Assert.Equal((main.Frame.Y, true), await ToldAsync(mac, cancel));
        Assert.Equal(TopRight(main.Visible, size.Width), shown.X);
        var below = main.Visible.Y + Snaps.BelowTop;
        Assert.True(shown.Y >= below, $"The overlay at {shown} sits nearer the menu bar's band than {below}.");
    }

    // The menu bar slides away and back in its own time, which macOS tells no app: thermi's tick reads it a second at most
    // after, so what it tells is read again after each of a few paints until it is the one expected.
    private static async Task<(int Top, bool Taskbar)> ToldByAsync(
        TestMac mac, SessionProcess thermi, (int Top, bool Taskbar) expected, CancellationToken cancel)
    {
        var told = await ToldAsync(mac, cancel);
        for (var paints = 0; told != expected && paints < 5; paints++)
        {
            await Traced.NextAsync(thermi.Error, Traced.Paint, cancel);
            told = await ToldAsync(mac, cancel);
        }

        return told;
    }

    // The main monitor as thermi-cli tells it from the running overlay: its work area's top, and whether a taskbar is on it.
    private static async Task<(int Top, bool Taskbar)> ToldAsync(TestMac mac, CancellationToken cancel)
    {
        var told = JsonNode.Parse((await mac.Session.RunAsync("thermi-cli", ["monitors"], cancel: cancel)).Out)!;
        var monitor = told["monitors"]!.AsArray().First(each => (bool)each!["primary"]!)!;
        return ((int)monitor["workArea"]!["y"]!, (bool)monitor["taskbar"]!);
    }

    private static async Task<int> ShownAtAsync(TestMac mac, (int X, int Y) at, (int Width, int Height) size, Picture picture, CancellationToken cancel) =>
        (await Screen.CaptureAsync(mac.Session, (at.X, at.Y, size.Width, size.Height), cancel)).DifferingWhereDrawn(picture);

    private static bool Inside((int X, int Y, int Width, int Height) bounds, Area frame) =>
        bounds.X >= frame.X && bounds.Y >= frame.Y && bounds.X + bounds.Width <= frame.X + frame.Width && bounds.Y + bounds.Height <= frame.Y + frame.Height;
}
