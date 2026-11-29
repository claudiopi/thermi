using System.Diagnostics;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// thermi's items in the menu bar, its hotkeys and its notices on the Mac: its icon acting as on Windows (R19), and the rest
/// of its notices as the Mac's (R21).
/// </summary>
public sealed partial class DesktopTests
{
    // A temperature past every line the recorded CPU reads, and one below it, so an edit changes the item's level.
    private const string Calm = """{"kind":"threshold","item":"cpu.temperature","warning":110,"critical":120}""";
    private const string Hot = """{"kind":"threshold","item":"cpu.temperature","warning":1,"critical":2}""";

    [Fact(Skip = "Waiting for its code", Timeout = Bound.Test)]
    public async Task MenuBarItemsShowOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var items = OverlayConfig.First.Items.Select((item, index) => index < 2 ? item with { Tray = true } : item).ToList();
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [OverlayConfig.First with { Items = items }] }, cancel);
        await mac.Session.RunAsync("thermi-cli", ["edit", Calm], cancel: cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);

        // thermi's icon and one item for each value, each its own window at the menu bar's level, in its colors.
        var calm = await MenuBarAsync(mac, thermi.Id, cancel);
        await mac.Session.RunAsync("thermi-cli", ["edit", Hot], cancel: cancel);
        await TestMac.PaintedAsync(thermi, cancel);
        var hot = await MenuBarAsync(mac, thermi.Id, cancel);
        await MenuReader.OpenStatusItemAsync(mac.Session, thermi.Id, cancel);
        var menu = await MenuReader.EntriesAsync(mac.Session, thermi.Id, cancel);
        await Input.KeyAsync(mac.Session, Input.Escape, cancel);
        thermi.Kill();
        await thermi.WaitForExitAsync(cancel);
        thermi = await mac.ShowThermiAsync([], cancel);
        await TestMac.PaintedAsync(thermi, cancel);
        var back = await MenuBarAsync(mac, thermi.Id, cancel);

        Assert.Equal(3, calm.Count);
        Assert.NotEqual(0, calm[1].Differing(hot[1]));
        Assert.Equal(hot.Count, back.Count);
        Assert.All(hot.Zip(back), pair => Assert.Equal(0, pair.First.Differing(pair.Second)));
        Assert.Equal(Menus.Thermis(ThermiConfig.New, new MenuState(false, false, ServiceState.Running, null, [], false)).Count, menu.Count);
    }

    [Fact(Skip = "Waiting for its code", Timeout = Bound.Test)]
    public async Task HotkeysWorkOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(null, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var area = (main.X + 200, main.Y + 200, 200, 40);
        // Another program holds Ctrl+Alt+F11 before thermi starts: thermi refuses it, as Windows does a combination another
        // program holds.
        await Input.HoldHotkeyAsync(mac.Session, Input.F11, Input.CarbonControlOption, cancel);
        var hotkeys = new HotkeysConfig { Toggle = "Ctrl+Alt+F9", NextStyle = "Ctrl+Alt+F10", ClickThrough = "Ctrl+Alt+F11", ResetMinMax = "Ctrl+Alt+F12" };
        // The CPU's temperature shows its highest, which only Reset min/max takes back to now.
        var items = OverlayConfig.First.Items.Select(item => item.Metric == Metrics.CpuTemperature.Id ? item with { Stat = ItemStat.Max } : item).ToList();
        var overlay = OverlayConfig.First with { Position = new(main.X + 200, main.Y + 200), Items = items };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [overlay], Hotkeys = hotkeys }, cancel);
        var feed = await SensorFeed.ServeAsync(mac.Session, SensorFeed.MacMiniLoaded, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var refused = await Traced.FirstAsync(thermi.Error, Traced.HotkeyRefused, cancel);

        var before = await mac.ReadSettingsAsync(cancel);
        var styled = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await Input.KeyAsync(mac.Session, Input.F10, cancel, Input.ControlOption);
        await styled;
        var after = await mac.ReadSettingsAsync(cancel);
        var reset = await ResetsAsync(mac, thermi, feed, area, cancel);
        var shown = await Screen.CaptureAsync(mac.Session, area, cancel);
        var hidden = Traced.NextAsync(thermi.Error, Traced.Hidden, cancel);
        await Input.KeyAsync(mac.Session, Input.F9, cancel, Input.ControlOption);
        await hidden;
        var gone = await Screen.CaptureAsync(mac.Session, area, cancel);

        Assert.Equal("clickThrough", refused.About);
        Assert.NotEqual(before.Overlays[0].Style, after.Overlays[0].Style);
        Assert.NotEqual(0, reset);
        Assert.NotEqual(0, gone.Differing(shown));
    }

    // The Mac cools, from the loaded recording to the one at rest: the highest stays as it was, until Reset min/max's hotkey
    // takes it to now. How much of the overlay the reset changed, two of thermi's seconds after the press.
    private static async Task<int> ResetsAsync(
        TestMac mac, SessionProcess thermi, SessionProcess feed, (int X, int Y, int Width, int Height) area, CancellationToken cancel)
    {
        feed.Kill();
        await feed.WaitForExitAsync(cancel);
        var cooled = Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
        await SensorFeed.ServeAsync(mac.Session, SensorFeed.MacMini, cancel);
        await cooled;
        var highest = await Screen.CaptureAsync(mac.Session, area, cancel);
        var reset = Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
        await Input.KeyAsync(mac.Session, Input.F12, cancel, Input.ControlOption);
        await reset;
        return (await Screen.CaptureAsync(mac.Session, area, cancel)).Differing(highest);
    }

    [Fact(Skip = "Waiting for its code", Timeout = Bound.Test)]
    public async Task NoticesAreTheMacsNotifications()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var items = OverlayConfig.First.Items.Select(item => item.Metric == Metrics.CpuTemperature.Id ? item with { Notify = true } : item).ToList();
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [OverlayConfig.First with { Items = items }] }, cancel);
        await mac.Session.RunAsync("thermi-cli", ["edit", Hot], cancel: cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);

        // The first start's notice at once, and the critical item's once it stayed critical for NotifyMe's while, by thermi's
        // own seconds, and not before: each a notification from thermi.
        var early = await NoticesAfterAsync(mac, thermi, (int)NotifyMe.After.TotalSeconds - 2, cancel);
        var shown = await NoticesAfterAsync(mac, thermi, 4, cancel);
        var window = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        var (_, title, buttons) = shown.First(notice => notice.Buttons.Length > 0);
        await NoticeReader.ClickAsync(mac.Session, title, buttons[0], cancel);

        Assert.Single(early.Select(notice => notice.Title).Distinct(StringComparer.Ordinal));
        Assert.Equal(2, shown.Select(notice => notice.Title).Distinct(StringComparer.Ordinal).Count());
        Assert.NotNull(await window);
    }

    // thermi's notifications on screen once it painted as many more seconds.
    private static async Task<List<(string App, string Title, string[] Buttons)>> NoticesAfterAsync(
        TestMac mac, SessionProcess thermi, int seconds, CancellationToken cancel)
    {
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: seconds);
        return [.. (await NoticeReader.ShownAsync(mac.Session, cancel)).Where(notice => notice.App == "thermi")];
    }

    // Each of thermi's windows at the menu bar's level, left to right, as the screen shows it.
    private static async Task<List<Picture>> MenuBarAsync(TestMac mac, int pid, CancellationToken cancel)
    {
        var items = (await Screen.WindowsAsync(mac.Session, pid, cancel))
            .Where(window => window.Level == Screen.MenuBarLevel).OrderBy(window => window.Bounds.X);
        List<Picture> shown = [];
        foreach (var (_, bounds) in items)
        {
            shown.Add(await Screen.CaptureAsync(mac.Session, bounds, cancel));
        }

        return shown;
    }

    public enum Notice
    {
        OverlaysHidden,
        ClickThrough,
        CriticalInFullScreen,
        WindowFailed,
    }

    public enum Icon
    {
        OverlaysHidden,
        NoneHidden,
        IncreaseContrast,
        AnItemsIcon,
    }

    private static readonly MenuState Running = new(false, false, ServiceState.Running, null, [], false);

    [Theory(Timeout = Bound.Test)]
    [InlineData(Notice.OverlaysHidden, Skip = "Waiting for its code")]
    [InlineData(Notice.ClickThrough, Skip = "Waiting for its code")]
    [InlineData(Notice.CriticalInFullScreen, Skip = "Waiting for its code")]
    [InlineData(Notice.WindowFailed, Skip = "Waiting for its code")]
    public async Task TheOverlaysNoticesAreTheMacsToo(Notice row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var notify = row == Notice.CriticalInFullScreen;
        var items = OverlayConfig.First.Items.Select(item => item.Metric == Metrics.CpuTemperature.Id ? item with { Notify = notify } : item).ToList();
        var overlay = OverlayConfig.First with { Position = new(main.X + 200, main.Y + 200), Items = items };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [overlay] }, cancel);
        var full = notify ? await Screen.ShowWindowAsync(mac.Session, (main.X, main.Y, 800, 600), fullScreen: true, cancel) : null;
        await mac.Session.RunAsync("thermi-cli", ["edit", notify ? Hot : Calm], cancel: cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var before = await NoticesAfterAsync(mac, thermi, 2, cancel);

        Func<Task<string>> happen = row switch
        {
            Notice.OverlaysHidden => () => TheyHideAsync(mac, thermi, (main.X + 208, main.Y + 208), cancel),
            Notice.ClickThrough => () => ClickThroughTurnsOnAsync(mac, cancel),
            Notice.CriticalInFullScreen => () => FullScreenEndsAsync(mac, thermi, full!, cancel),
            Notice.WindowFailed => () => TheWindowFailsAsync(mac, thermi, cancel),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown notice."),
        };
        var awaited = await happen();
        var told = (await NoticesAfterAsync(mac, thermi, 2, cancel)).ExceptBy(before.Select(notice => notice.Title), notice => notice.Title).ToList();
        var title = Assert.Single(told).Title;
        // A click on the notice does what its first button does: shows the overlays, turns click-through off, opens the window.
        var done = Traced.NextAsync(thermi.Error, awaited, cancel);
        await NoticeReader.PressAsync(mac.Session, title, cancel);
        await done;

        var gone = row is Notice.OverlaysHidden or Notice.ClickThrough;
        Assert.Equal(gone, !(await NoticesAfterAsync(mac, thermi, 2, cancel)).Any(notice => notice.Title == title));
    }

    // Hide overlays from the overlay's menu; the notice's click brings them back.
    private static async Task<string> TheyHideAsync(TestMac mac, SessionProcess thermi, (int X, int Y) pill, CancellationToken cancel)
    {
        var hidden = Traced.NextAsync(thermi.Error, Traced.Hidden, cancel);
        await Input.MenuClickAsync(mac.Session, pill.X, pill.Y, control: false, cancel);
        var rows = Menus.OfOverlay(ThermiConfig.New, 0, Running).ToList();
        await MenuReader.ChooseAsync(mac.Session, thermi.Id, rows.FindIndex(row => row.Entry == MenuEntry.HideOverlays), cancel);
        await hidden;
        return Traced.Shown;
    }

    // Click-through on, as an agent turns it on; the notice's click turns it off again.
    private static async Task<string> ClickThroughTurnsOnAsync(TestMac mac, CancellationToken cancel)
    {
        await mac.Session.RunAsync("thermi-cli", ["edit", """{"kind":"overlay","overlay":0,"field":"clickThrough","value":true}"""], cancel: cancel);
        return Traced.EditApplied;
    }

    // Critical while an app is full screen in front, past Notify me's while: nothing until the app leaves full screen, and
    // then one notice; its click opens the window on the item.
    private static async Task<string> FullScreenEndsAsync(TestMac mac, SessionProcess thermi, SessionProcess full, CancellationToken cancel)
    {
        var during = await NoticesAfterAsync(mac, thermi, (int)NotifyMe.After.TotalSeconds + 4, cancel);
        Assert.DoesNotContain(during, notice => notice.Buttons.Length > 0);
        full.Kill();
        await full.WaitForExitAsync(cancel);
        return Traced.WindowShown;
    }

    // The window ends as a crash ends it; the notice names its log, and its click opens the window again.
    private static async Task<string> TheWindowFailsAsync(TestMac mac, SessionProcess thermi, CancellationToken cancel)
    {
        var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await mac.Session.RunAsync(Built.Thermi, ["settings"], cancel: cancel);
        await shown;
        using var window = Process.GetProcessById(await WindowAsync(mac, thermi, cancel));
        await mac.Session.RunAsync("kill", ["-SEGV", $"{window.Id}"], cancel: cancel);
        await window.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel);
        return Traced.WindowShown;
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Icon.OverlaysHidden, Skip = "Waiting for its code")]
    [InlineData(Icon.NoneHidden, Skip = "Waiting for its code")]
    [InlineData(Icon.IncreaseContrast, Skip = "Waiting for its code")]
    [InlineData(Icon.AnItemsIcon, Skip = "Waiting for its code")]
    public async Task ThermisMenuBarItemActsAsOnWindows(Icon row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var tray = row == Icon.AnItemsIcon;
        var items = OverlayConfig.First.Items.Select(item => item.Metric == Metrics.CpuTemperature.Id ? item with { Tray = tray } : item).ToList();
        var config = ThermiConfig.New with { Overlays = [OverlayConfig.First with { Position = new(main.X + 200, main.Y + 200), Items = items }] };
        await mac.WriteSettingsAsync(config, cancel);
        await mac.Session.RunAsync("thermi-cli", ["edit", Hot], cancel: cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);

        switch (row)
        {
            case Icon.OverlaysHidden:
                // Hidden from the overlay's menu, the overlays come back at a click on thermi's icon, which opens no menu then.
                var back = Traced.NextAsync(thermi.Error, Traced.Shown, cancel);
                await TheyHideAsync(mac, thermi, (main.X + 208, main.Y + 208), cancel);
                await MenuReader.OpenStatusItemAsync(mac.Session, thermi.Id, cancel);
                await back;
                Assert.Empty(await MenuReader.EntriesAsync(mac.Session, thermi.Id, cancel));
                break;
            case Icon.NoneHidden:
                await MenuReader.OpenStatusItemAsync(mac.Session, thermi.Id, cancel);
                Assert.Equal(Menus.Thermis(config, Running).Count, (await MenuReader.EntriesAsync(mac.Session, thermi.Id, cancel)).Count);
                break;
            case Icon.IncreaseContrast:
                // One color, which macOS tints for the menu bar, though the value is critical.
                await AppearanceAsync(mac, Look.IncreaseContrast, cancel);
                await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
                Assert.Equal(0, Assert.Single(await MenuBarAsync(mac, thermi.Id, cancel)).Colorful());
                break;
            case Icon.AnItemsIcon:
                await EditsTheItemAsync(mac, thermi, config, cancel);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown row.");
        }
    }

    // A click on the item's icon opens its overlay's menu, whose Edit entry opens the window on that item.
    private static async Task EditsTheItemAsync(TestMac mac, SessionProcess thermi, ThermiConfig config, CancellationToken cancel)
    {
        var rows = Menus.OfOverlay(config, 0, Running, Metrics.CpuTemperature.Id, fromTray: true).ToList();
        await MenuReader.OpenStatusItemAsync(mac.Session, thermi.Id, cancel, item: 1);
        var opened = await MenuReader.EntriesAsync(mac.Session, thermi.Id, cancel);
        var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await MenuReader.ChooseAsync(mac.Session, thermi.Id, rows.FindIndex(each => each.Entry == MenuEntry.EditItem), cancel);

        Assert.Equal(rows.Count, opened.Count);
        Assert.Equal(Metrics.CpuTemperature.Id, (await shown).About);
    }
}
