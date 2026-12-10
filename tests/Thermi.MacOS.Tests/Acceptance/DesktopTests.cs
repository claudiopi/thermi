using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// What thermi does with the rest of the Mac (<c>docs/specs/008-macos/spec.md</c>, R17 to R21): its settings window and
/// how it follows the Mac's look, its items in the menu bar, its hotkeys and its notices.
/// </summary>
public sealed partial class DesktopTests
{
    public enum Look
    {
        Light,
        Dark,
        OtherAccent,
        IncreaseContrast,
        ThemeChosen,
    }

    [Fact(Timeout = Bound.Test)]
    public async Task TheSettingsWindowWorksOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var pill = (X: main.X + 208, Y: main.Y + 208);
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [OverlayConfig.First with { Position = new(main.X + 200, main.Y + 200) }] }, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);
        var other = (main.X + 400, main.Y + 100, 600, 400);

        // Every way a person opens it, first with it closed and then behind another app's window: one window, in front and
        // focused, which once closed leaves no process. thermi's item in the menu bar comes with the menu bar.
        foreach (var way in WaysToOpen(mac, thermi, pill, cancel).Where((_, at) => at != MenuBarWay))
        {
            await OpensInFrontAsync(mac, thermi, other, way, cancel);
        }

        // With the window open, an edit reaches the overlay and its file as on Windows.
        var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
        await mac.Session.RunAsync(Built.Thermi, ["settings"], cancel: cancel);
        await shown;
        var window = await WindowAsync(mac, thermi, cancel);
        var before = (await mac.ReadSettingsAsync(cancel)).Overlays[0].Size;
        var applied = Traced.NextAsync(thermi.Error, Traced.EditApplied, cancel);
        await Input.CommandWheelAsync(mac.Session, pill.X, pill.Y, 1, cancel);
        await applied;
        await ClosedAsync(mac, window, cancel);

        Assert.NotEqual(before, (await mac.ReadSettingsAsync(cancel)).Overlays[0].Size);
        Assert.Equal(new[] { thermi.Id }, await ThermisAsync(mac, cancel));
        thermi.Kill();
        await thermi.WaitForExitAsync(cancel);
        await OutlivesTheOverlayAsync(mac, cancel);
        Assert.Skip("thermi's item in the menu bar waits for T25.");
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Look.Light)]
    [InlineData(Look.Dark)]
    [InlineData(Look.OtherAccent)]
    [InlineData(Look.IncreaseContrast)]
    [InlineData(Look.ThemeChosen)]
    public async Task TheWindowFollowsTheMac(Look row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(null, cancel);
        await Launchd.LoadServiceAsync(mac.Session, SensorFeed.MacMini, cancel);
        var theme = row == Look.ThemeChosen ? WindowTheme.Light : WindowTheme.System;
        await mac.WriteSettingsAsync(ThermiConfig.New with { WindowTheme = theme }, cancel);

        // The service stopped, as the person may stop it, in both pictures: the window offers to start it again, which needs
        // no prompt, and the row's look alone tells them apart.
        await Launchd.StopServiceAsync(mac.Session, cancel);
        await AppearanceAsync(mac, Look.Light, cancel);

        // Another app's window behind thermi's, its look following the Mac's, as one may be: thermi's rounded corners show
        // what is behind them, which no look of thermi's page decides.
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var behind = await Screen.ShowWindowAsync(mac.Session, (main.X, main.Y, main.Width, main.Height), fullScreen: false, cancel);
        var startIt = Texts.English.Of(WindowText.StartIt);
        var (plain, _) = await OpenWindowAsync(mac, startIt, cancel);
        await AppearanceAsync(mac, row, cancel);
        var (page, window) = await OpenWindowAsync(mac, startIt, cancel);
        await WindowPage.PressAsync(mac.Session, window, startIt, cancel);
        var status = JsonNode.Parse((await mac.Session.RunAsync("thermi-cli", ["status", "--schema", "1"], cancel: cancel)).Out)!;
        behind.Kill();

        // Dark for the Mac's dark, unless Settings chose a theme; the accent and the contrast change what the page draws. Each
        // opening dithers the page's backdrop gradient anew, and the title bar's buttons, a level apart: the same look. The
        // window's rounded corners, a little within 32 pixels, are what is behind it.
        Assert.Equal(row == Look.Dark, page.Brightness() < 128);
        Assert.Equal(row is Look.OtherAccent or Look.IncreaseContrast or Look.Dark, page.Differing(plain, levels: 1, corners: 32) > 0);
        Assert.Equal("running", (string?)status["service"]);
    }

    // The way of WaysToOpen that thermi's item in the menu bar opens.
    private const int MenuBarWay = 1;

    // The overlay's menu, thermi's in the menu bar, a double-click on the overlay, thermi settings, and opening the app.
    private static Func<Task>[] WaysToOpen(TestMac mac, SessionProcess thermi, (int X, int Y) pill, CancellationToken cancel)
    {
        var state = MenuStates.Reading(SensorFeed.Snapshots(SensorFeed.MacMini));
        var rows = Menus.OfOverlay(ThermiConfig.New, 0, state, OverlayConfig.First.Items[0].Id).ToList();
        var thermis = Menus.Thermis(ThermiConfig.New, state).ToList();
        return
        [
            async () =>
            {
                await mac.MenuClickAsync(thermi, pill, cancel);
                await MenuReader.ChooseAsync(mac.Session, thermi, rows, MenuEntry.Settings, cancel);
            },
            async () =>
            {
                await MenuReader.OpensAsync(thermi, () => MenuBarItems.ClickAsync(mac.Session, thermi, cancel), cancel);
                await MenuReader.ChooseAsync(mac.Session, thermi, thermis, MenuEntry.Settings, cancel);
            },
            () => mac.ClickAsync(thermi, pill, cancel, times: 2),
            () => mac.Session.RunAsync(Built.Thermi, ["settings"], cancel: cancel),
            () => mac.Session.RunAsync("open", [Built.App], cancel: cancel),
        ];
    }

    // The window, opened by thermi settings as a person's shell does, and what it shows once its page shows the button
    // it is told of: it comes to the front before its page draws, blank. One open before ends.
    private static async Task<(Picture Page, int Pid)> OpenWindowAsync(TestMac mac, string shows, CancellationToken cancel)
    {
        await mac.Session.RunAsync("pkill", ["-f", $"{Built.Thermi} settings"], cancel: cancel);
        var window = mac.Session.Start(Built.Thermi, ["settings", "--trace"]);
        await Traced.FirstAsync(window.Error, Traced.WindowShown, cancel);
        await WindowPage.CenterAsync(mac.Session, window.Id, shows, cancel);
        var (_, bounds) = (await Screen.WindowsAsync(mac.Session, window.Id, cancel))[0];
        return (await Screen.CaptureAsync(mac.Session, bounds, cancel), window.Id);
    }

    // The way opens the window in front of another app's, with the focus; again, with the window behind another app's, it
    // brings the same one to the front, and no other runs beside it; and closed, its process ends.
    private static async Task OpensInFrontAsync(
        TestMac mac, SessionProcess thermi, (int X, int Y, int Width, int Height) other, Func<Task> way, CancellationToken cancel)
    {
        int? window = null;
        for (var time = 0; time < 2; time++)
        {
            var shown = Traced.NextAsync(thermi.Error, Traced.WindowShown, cancel);
            var front = await Screen.ShowWindowAsync(mac.Session, other, fullScreen: false, cancel);
            await way();
            await shown;
            window ??= await WindowAsync(mac, thermi, cancel);
            await OthersEndAsync(mac, thermi.Id, window.Value, cancel);
            Assert.Equal(window, await Screen.FrontAsync(mac.Session, cancel));
            front.Kill();
        }

        await ClosedAsync(mac, window!.Value, cancel);
    }

    // Every thermi process of the session but the overlay's and the window's ends. The overlay's menu and the app opened
    // again start thermi settings even with the window open: that start hands its request to the window and ends as the
    // window takes it, which brings the window in front, so it may still be ending as the window shows. A second window
    // would run on.
    private static async Task OthersEndAsync(TestMac mac, int overlay, int window, CancellationToken cancel)
    {
        foreach (var pid in (await ThermisAsync(mac, cancel)).Except([overlay, window]))
        {
            Process start;
            try
            {
                start = Process.GetProcessById(pid);
            }
            catch (ArgumentException)
            {
                // It ended already.
                continue;
            }

            using (start)
            {
                await start.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel);
            }
        }
    }

    // The window's process, the one thermi's of the session that is not the overlay's, of which there is one.
    private static async Task<int> WindowAsync(TestMac mac, SessionProcess thermi, CancellationToken cancel) =>
        Assert.Single(await ThermisAsync(mac, cancel), pid => pid != thermi.Id);

    // ⌘W closes the window in front, whose process ends. The keys go to its process, as the window server, routing them by
    // the app in front, lost one now and then with the window in front.
    private static async Task ClosedAsync(TestMac mac, int window, CancellationToken cancel)
    {
        using var process = Process.GetProcessById(window);
        await Input.KeyAsync(mac.Session, Input.W, cancel, Input.Command, window);
        await process.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel);
    }

    // The window the overlay's agent starts outlives the overlay's end, where launchd ends the rest of the agent's process
    // group, so it can show the overlay stopped and offer to start it.
    private static async Task OutlivesTheOverlayAsync(TestMac mac, CancellationToken cancel)
    {
        await mac.Session.RunAsync(Built.Thermi, ["register"], cancel: cancel);
        var overlay = await Launchd.PidAsync(mac.Session, Launchd.OverlayLabel, 0, cancel);
        // An overlay that is not traced tells neither when it listens nor when it started the window.
        await LooksAsync(mac, $"lsof -a -U -Fn -p {overlay} | grep -q thermi-overlay.sock", cancel);
        await mac.Session.RunAsync(Built.Thermi, ["settings"], cancel: cancel);
        var child = await LooksAsync(mac, $"pgrep -P {overlay} -x thermi", cancel);
        // The window leaves the agent's group as it starts, a moment after the overlay started it, and only then outlives it.
        await LooksAsync(mac, $"[ \"$(ps -o pgid= -p {child} | tr -d ' ')\" = {child} ]", cancel);
        using var window = Process.GetProcessById(int.Parse(child, CultureInfo.InvariantCulture));
        try
        {
            var (gui, _) = await mac.Session.DomainsAsync(cancel);
            await mac.Session.RunAsync("kill", ["-TERM", $"{overlay}"], cancel: cancel);
            await Launchd.EndedAsync(mac.Session, gui, Launchd.OverlayLabel, cancel);
            // launchd ends what is left of the agent's group as it sees its process end; the window still runs a second later.
            string[] watch = ["-c", $"for i in $(seq 10); do kill -0 {window.Id} || exit 1; sleep 0.1; done"];
            var lives = await mac.Session.RunAsync("/bin/sh", watch, cancel: cancel);

            Assert.Equal(0, lives.Exit);
        }
        finally
        {
            // No process of the session's started it, so the session would leave it running.
            window.Kill();
        }
    }

    // What the shell's command writes once it succeeds, which it tries every tenth of a second, for a line's bound.
    private static async Task<string> LooksAsync(TestMac mac, string command, CancellationToken cancel)
    {
        string[] tries = ["-c", $"for i in $(seq {Bound.LineSeconds}0); do {command} && exit 0; sleep 0.1; done; exit 1"];
        var ran = await mac.Session.RunAsync("/bin/sh", tries, cancel: cancel);
        return ran.Exit == 0 ? ran.Out.Trim() : throw new TimeoutException($"{command} did not succeed in {Bound.Line.TotalSeconds:0} s.");
    }

    // thermi's processes in the session, by their pids: the overlay's, and the window's while it is open.
    private static async Task<int[]> ThermisAsync(TestMac mac, CancellationToken cancel)
    {
        var found = await mac.Session.RunAsync("pgrep", ["-f", Built.Thermi], cancel: cancel);
        return [.. found.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(pid => int.Parse(pid, CultureInfo.InvariantCulture)).Order()];
    }

    // The Mac's appearance as the row sets it in System Settings: Dark or Light, the purple accent, Increase contrast.
    private static async Task AppearanceAsync(TestMac mac, Look row, CancellationToken cancel)
    {
        const string Global = "NSGlobalDomain";
        const string Access = "com.apple.universalaccess";
        (string Verb, string Domain, string[] Setting)[] settings = row switch
        {
            Look.Dark or Look.ThemeChosen => [("write", Global, ["AppleInterfaceStyle", "Dark"])],
            Look.OtherAccent => [("delete", Global, ["AppleInterfaceStyle"]), ("write", Global, ["AppleAccentColor", "-int", "5"])],
            Look.IncreaseContrast => [("delete", Global, ["AppleInterfaceStyle"]), ("write", Access, ["increaseContrast", "-bool", "true"])],
            Look.Light =>
            [
                ("delete", Global, ["AppleInterfaceStyle"]), ("delete", Global, ["AppleAccentColor"]),
                ("write", Access, ["increaseContrast", "-bool", "false"]),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown look."),
        };
        foreach (var (verb, domain, setting) in settings)
        {
            await mac.PreferAsync(verb, domain, setting, cancel);
        }

        // Apps read the appearance when the Mac says it changed, as System Settings does.
        await Appearance.SetAsync(mac.Session, row is Look.Dark or Look.ThemeChosen, cancel);
        await mac.Session.RunAsync("notifyutil", ["-p", "AppleInterfaceThemeChangedNotification"], cancel: cancel);
        await mac.ThemeChangedAsync(cancel);
        await mac.ThemeChangedAsync(cancel, "AppleColorPreferencesChangedNotification");
    }
}
