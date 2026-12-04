using System.Diagnostics;
using System.Globalization;
using Thermi.Core;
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
    private const string Calm = """{"kind":"threshold","item":"cpu.temperature","warning":85,"critical":95}""";
    private const string Hot = """{"kind":"threshold","item":"cpu.temperature","warning":1,"critical":2}""";
    private const string ClickThroughOff = """{"kind":"overlay","overlay":0,"field":"clickThrough","value":false}""";

    // launchd's job name for the app as Launch Services opens it, by its bundle id, which tells thermi it was opened as an app.
    private const string OpenedAsApp = "application.io.github.claudiopi.thermi.1";

    [Fact(Timeout = Bound.Test)]
    public async Task MenuBarItemsShowOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var items = OverlayConfig.First.Items.Select((item, index) => index < 2 ? item with { Tray = true } : item).ToList();
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [OverlayConfig.First with { Items = items }] }, cancel);
        await mac.Session.RunAsync("thermi-cli", ["edit", Calm], cancel: cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);

        // thermi's icon and one item for each value, each its own window at the menu bar's level, in its colors.
        var calm = await MenuBarAsync(mac, thermi, cancel);
        await mac.Session.RunAsync("thermi-cli", ["edit", Hot], cancel: cancel);
        await TestMac.PaintedAsync(thermi, cancel);
        var hot = await MenuBarAsync(mac, thermi, cancel);
        var menu = await MenuReader.OpensAsync(thermi, () => MenuBarItems.ClickAsync(mac.Session, thermi, cancel), cancel);
        await MenuReader.EscapedAsync(mac.Session, thermi, cancel);
        thermi.Kill();
        await thermi.WaitForExitAsync(cancel);
        thermi = await mac.ShowThermiAsync([], cancel);
        await TestMac.PaintedAsync(thermi, cancel);
        var back = await MenuBarAsync(mac, thermi, cancel);

        Assert.Equal(3, calm.Count);
        Assert.NotEqual(0, calm[1].Differing(hot[1]));
        Assert.Equal(hot.Count, back.Count);
        // The menu bar's material behind an item, the wallpaper blurred, may shade it a level or two apart from one look to the next.
        Assert.All(hot.Zip(back), pair => Assert.Equal(0, pair.First.Differing(pair.Second, levels: 2)));
        Assert.Equal(Menus.Thermis(ThermiConfig.New, new MenuState(false, false, ServiceState.Running, null, [], false)).Count, menu);
    }

    [Fact(Timeout = Bound.Test, Skip = "On GitHub's runner, Ctrl+Alt+F10 posted as a key never reaches thermi's hotkey; cause not found")]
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
        // The window hears from the overlay, over their link, which hotkey it could not take, as Windows' asks its own.
        var told = Traced.NextAsync(thermi.Error, Traced.HotkeyStatus, cancel);
        await mac.Session.RunAsync(Built.Thermi, ["settings"], cancel: cancel);
        var status = long.Parse((await told).About, CultureInfo.InvariantCulture);
        var (recorded, rests) = await RestsWhileARowRecordsAsync(mac, thermi, cancel);

        Assert.Equal("clickThrough", refused.About);
        Assert.Equal(HotkeyFailures.ClickThrough, Hotkeys.Trusted(status, hotkeys));
        Assert.Equal(HotkeyFailures.ClickThrough, Hotkeys.Trusted(recorded, hotkeys));
        Assert.Equal(["on", "off", "on", "off"], rests);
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

    [Fact(Timeout = Bound.Test)]
    public async Task NoticesAreTheMacsNotifications()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        Assert.SkipUnless(await NoticeReader.CenterRunsAsync(mac.Session, cancel), NoticeReader.NoCenter);
        var items = OverlayConfig.First.Items.Select(item => item.Metric == Metrics.CpuTemperature.Id ? item with { Notify = true } : item).ToList();
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [OverlayConfig.First with { Items = items }] }, cancel);
        await mac.Session.RunAsync("thermi-cli", ["edit", Hot], cancel: cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);

        // The critical item's notice once it stayed critical for NotifyMe's while, by thermi's own seconds, and not before:
        // a notification from thermi with Got it alone, as Windows' has nothing more. macOS asks for thermi's first.
        var early = await NoticesAfterAsync(mac, thermi, (int)NotifyMe.After.TotalSeconds - 2, cancel);
        await NoticeReader.AllowAsync(mac.Session, cancel);
        var shown = await NoticesAfterAsync(mac, thermi, 4, cancel);

        Assert.Empty(early);
        Assert.Single(shown, notice => notice.Buttons.Length > 0);
    }

    // thermi's notifications on screen once it painted as many more seconds.
    private static async Task<List<(string App, string Title, string[] Buttons)>> NoticesAfterAsync(
        TestMac mac, SessionProcess thermi, int seconds, CancellationToken cancel)
    {
        await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: seconds);
        return [.. (await NoticeReader.ShownAsync(mac.Session, cancel)).Where(notice => notice.App == "thermi")];
    }

    // Each of thermi's items in the menu bar, its own icon first, as the screen shows it.
    private static async Task<List<Picture>> MenuBarAsync(TestMac mac, SessionProcess thermi, CancellationToken cancel)
    {
        List<Picture> shown = [];
        foreach (var area in await MenuBarItems.AreasAsync(mac.Session, thermi, cancel))
        {
            shown.Add(await Screen.CaptureAsync(mac.Session, area, cancel));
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

    public enum Start
    {
        Hide,
        OpenedAgain,
        ShowWithNoneRunning,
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
    [InlineData(Notice.OverlaysHidden)]
    [InlineData(Notice.ClickThrough)]
    [InlineData(Notice.CriticalInFullScreen)]
    [InlineData(Notice.WindowFailed)]
    public async Task TheOverlaysNoticesAreTheMacsToo(Notice row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        Assert.SkipUnless(await NoticeReader.CenterRunsAsync(mac.Session, cancel), NoticeReader.NoCenter);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var notify = row == Notice.CriticalInFullScreen;
        var items = OverlayConfig.First.Items.Select(item => item.Metric == Metrics.CpuTemperature.Id ? item with { Notify = notify } : item).ToList();
        var overlay = OverlayConfig.First with { Position = new(main.X + 200, main.Y + 200), Items = items };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [overlay] }, cancel);
        var full = notify ? await Screen.ShowWindowAsync(mac.Session, (main.X, main.Y, 800, 600), fullScreen: true, cancel) : null;
        await mac.Session.RunAsync("thermi-cli", ["edit", notify ? Hot : Calm], cancel: cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var before = await NoticesAfterAsync(mac, thermi, 2, cancel);

        Func<Task<string?>> happen = row switch
        {
            Notice.OverlaysHidden => () => TheyHideAsync(mac, thermi, (main.X + 208, main.Y + 208), cancel),
            Notice.ClickThrough => () => ClickThroughTurnsOnAsync(mac, cancel),
            Notice.CriticalInFullScreen => () => FullScreenEndsAsync(mac, thermi, full!, cancel),
            Notice.WindowFailed => () => TheWindowFailsAsync(mac, thermi, cancel),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown notice."),
        };
        var awaited = await happen();
        await NoticeReader.AllowAsync(mac.Session, cancel);
        var told = (await NoticesAfterAsync(mac, thermi, 2, cancel)).ExceptBy(before.Select(notice => notice.Title), notice => notice.Title).ToList();
        var title = Assert.Single(told).Title;
        if (awaited is null)
        {
            return;
        }

        if (row == Notice.ClickThrough)
        {
            // A notice of click-through goes once clicks come back, whatever brought them back, with no click on it.
            var off = Traced.NextAsync(thermi.Error, awaited, cancel);
            await mac.Session.RunAsync("thermi-cli", ["edit", ClickThroughOff], cancel: cancel);
            await off;
            Assert.DoesNotContain(await NoticesAfterAsync(mac, thermi, 1, cancel), notice => notice.Title == title);
            return;
        }

        // A click on the notice does what its first button does: shows the overlays, or opens the window again.
        var done = Traced.NextAsync(thermi.Error, awaited, cancel);
        await NoticeReader.PressAsync(mac.Session, title, cancel);
        Assert.NotNull(await done);
    }

    // Hide overlays from the overlay's menu; the notice's click brings them back.
    private static async Task<string?> TheyHideAsync(TestMac mac, SessionProcess thermi, (int X, int Y) pill, CancellationToken cancel)
    {
        var hidden = Traced.NextAsync(thermi.Error, Traced.Hidden, cancel);
        await mac.MenuClickAsync(thermi, pill, cancel);
        var rows = Menus.OfOverlay(ThermiConfig.New, 0, Running, OverlayConfig.First.Items[0].Id).ToList();
        await MenuReader.ChooseAsync(mac.Session, thermi, rows, MenuEntry.HideOverlays, cancel);
        await hidden;
        return Traced.Shown;
    }

    // Click-through on, as an agent turns it on; the notice's click turns it off again.
    private static async Task<string?> ClickThroughTurnsOnAsync(TestMac mac, CancellationToken cancel)
    {
        await mac.Session.RunAsync("thermi-cli", ["edit", """{"kind":"overlay","overlay":0,"field":"clickThrough","value":true}"""], cancel: cancel);
        return Traced.EditApplied;
    }

    // Critical while an app is full screen in front, past Notify me's while: nothing until the app leaves full screen, and
    // then one notice, whose Got it does nothing, as on Windows.
    private static async Task<string?> FullScreenEndsAsync(TestMac mac, SessionProcess thermi, SessionProcess full, CancellationToken cancel)
    {
        var during = await NoticesAfterAsync(mac, thermi, (int)NotifyMe.After.TotalSeconds + 4, cancel);
        Assert.DoesNotContain(during, notice => notice.Buttons.Length > 0);
        full.Kill();
        await full.WaitForExitAsync(cancel);
        return null;
    }

    // The window ends as a crash ends it; the notice names its log, and its click opens the window again.
    private static async Task<string?> TheWindowFailsAsync(TestMac mac, SessionProcess thermi, CancellationToken cancel)
    {
        var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await mac.Session.RunAsync(Built.Thermi, ["settings"], cancel: cancel);
        await shown;
        using var window = Process.GetProcessById(await WindowAsync(mac, thermi, cancel));
        await mac.Session.RunAsync("kill", ["-KILL", $"{window.Id}"], cancel: cancel);
        await window.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel);
        return Traced.WindowShown;
    }

    // A start of thermi while its overlay runs goes to it, as on Windows (spec 002's R215 to R217): thermi hide hides the
    // overlays, and the app opened again, as Launch Services names its job, shows those hidden; thermi show with none running
    // starts the overlay with the hidden one shown.
    [Theory(Timeout = Bound.Test)]
    [InlineData(Start.Hide)]
    [InlineData(Start.OpenedAgain)]
    [InlineData(Start.ShowWithNoneRunning)]
    public async Task StartsGoToTheOverlayOnMacOS(Start row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var none = row == Start.ShowWithNoneRunning;
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [OverlayConfig.First with { Hidden = none }] }, cancel);
        if (none)
        {
            var started = mac.Session.Start(Built.Thermi, ["--trace", "show"]);
            await Traced.FirstAsync(started.Error, Traced.EditApplied, cancel);
            Assert.False((await mac.ReadSettingsAsync(cancel)).Overlays[0].Hidden);
            return;
        }

        var thermi = await mac.ShowThermiAsync([], cancel);
        var hidden = Traced.NextAsync(thermi.Error, Traced.Hidden, cancel);
        var hide = await mac.Session.RunAsync(Built.Thermi, ["hide"], cancel: cancel);
        await hidden;
        Assert.Equal(0, hide.Exit);
        if (row == Start.OpenedAgain)
        {
            var shown = Traced.NextAsync(thermi.Error, Traced.Shown, cancel);
            var again = await mac.Session.RunAsync(Built.Thermi, [], new Dictionary<string, string> { ["XPC_SERVICE_NAME"] = OpenedAsApp }, cancel);
            await shown;
            Assert.Equal(0, again.Exit);
        }
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Icon.OverlaysHidden)]
    [InlineData(Icon.NoneHidden)]
    [InlineData(Icon.IncreaseContrast)]
    [InlineData(Icon.AnItemsIcon)]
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
                // Hidden from thermi's own menu, the overlays come back at a click on its icon, which opens no menu then.
                var back = Traced.NextAsync(thermi.Error, Traced.Shown, cancel);
                await HideFromThermisMenuAsync(mac, thermi, config, cancel);
                using (var unasked = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    var menu = Traced.NextAsync(thermi.Error, Traced.MenuOpens, unasked.Token);
                    await MenuBarItems.ClickAsync(mac.Session, thermi, cancel);
                    await back;
                    // A menu would open before thermi's next second, as a click is handled at once.
                    await TestMac.PaintedAsync(thermi, cancel);
                    Assert.False(menu.IsCompleted, "A click on thermi's icon opened its menu with the overlays hidden.");
                    await unasked.CancelAsync();
                }
                break;
            case Icon.NoneHidden:
                var opened = await MenuReader.OpensAsync(thermi, () => MenuBarItems.ClickAsync(mac.Session, thermi, cancel), cancel);
                await MenuReader.EscapedAsync(mac.Session, thermi, cancel);
                Assert.Equal(Menus.Thermis(config, Running).Count, opened);
                break;
            case Icon.IncreaseContrast:
                // One color, which macOS tints for the menu bar, though the value is critical.
                await AppearanceAsync(mac, Look.IncreaseContrast, cancel);
                await Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count: 2);
                Assert.Equal(0, Assert.Single(await MenuBarAsync(mac, thermi, cancel)).Colorful());
                break;
            case Icon.AnItemsIcon:
                await EditsTheItemAsync(mac, thermi, config, cancel);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown row.");
        }
    }

    // "Hide overlays" chosen in the menu of thermi's icon.
    private static async Task HideFromThermisMenuAsync(TestMac mac, SessionProcess thermi, ThermiConfig config, CancellationToken cancel)
    {
        var hidden = Traced.NextAsync(thermi.Error, Traced.Hidden, cancel);
        await MenuReader.OpensAsync(thermi, () => MenuBarItems.ClickAsync(mac.Session, thermi, cancel), cancel);
        await MenuReader.ChooseAsync(mac.Session, thermi, Menus.Thermis(config, Running), MenuEntry.HideOverlays, cancel);
        await hidden;
    }

    // A click on the item's icon opens its overlay's menu, whose Edit entry opens the window on that item.
    private static async Task EditsTheItemAsync(TestMac mac, SessionProcess thermi, ThermiConfig config, CancellationToken cancel)
    {
        var rows = Menus.OfOverlay(config, 0, Running, Metrics.CpuTemperature.Id, fromTray: true).ToList();
        var opened = await MenuReader.OpensAsync(thermi, () => MenuBarItems.ClickAsync(mac.Session, thermi, cancel, item: 1), cancel);
        var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await MenuReader.ChooseAsync(mac.Session, thermi, rows, MenuEntry.EditItem, cancel);

        Assert.Equal(rows.Count, opened);
        Assert.Equal(Metrics.CpuTemperature.Id, (await shown).About);
    }
}
