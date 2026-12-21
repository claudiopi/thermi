using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Settings;
using Thermi.Linux.Agents;
using Thermi.Linux.Gnome;
using Thermi.Linux.Overlay;
using Thermi.Linux.Tests.Desktops;
using Thermi.Linux.Tests.Desktops.X11;
using Thermi.Linux.Tests.Frames;

namespace Thermi.Linux.Tests.Acceptance;

/// <summary>
/// The overlay where it cannot show: on GNOME while thermi's Shell extension is of another version or missing, and on a
/// Wayland desktop with no surface for it.
/// </summary>
public sealed partial class OverlayTests
{
    [Fact(Timeout = Bound.Test)]
    public async Task AnExtensionOfAnotherVersionShowsNothing()
    {
        var cancel = TestContext.Current.CancellationToken;
        // An extension without the overlay's own calls in thermi's shapes, as one before them: it declares no Show, sends
        // Ready and Pointer with nothing in them once thermi takes its name, and counts who asks its monitors over the bus,
        // apart from its own signal.
        var other = await ExtensionBeforeAsync(
            code =>
            {
                const string Appeared = "this._owner = owner;";
                const string Monitors = "    Monitors() {";
                const string Signal = "[this.Monitors()]";
                const string Show = "<method name=\"Show\">";
                Assert.All([Appeared, Monitors, Signal, Show], part => Assert.Contains(part, code, StringComparison.Ordinal));
                var sends = "['Ready', 'Pointer'].forEach(signal => this._emit(signal, '()', []));";
                var counts = "    Monitors(own) { if (!own) global.thermiMonitorsAsked = (global.thermiMonitorsAsked ?? 0) + 1;";
                return code.Replace(Appeared, $"{Appeared} {sends}", StringComparison.Ordinal)
                    .Replace(Signal, "[this.Monitors(true)]", StringComparison.Ordinal)
                    .Replace(Monitors, counts, StringComparison.Ordinal)
                    .Replace(Show, "<method name=\"Paint\">", StringComparison.Ordinal);
            },
            cancel);
        try
        {
            await AnotherVersionShowsNothingAsync(other, cancel);
            await NoneIsInstalledFromTheStoreAsync(cancel);
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }
    }

    // After a package updates thermi, the Shell runs the extension it read at sign-in until the next. One of the protocol
    // before thermi's, with no more than the overlay's own calls, as monitors of the parts every protocol had, still shows
    // the overlays, on the top bar and on a window, and its notice asks to sign in again, with no button.
    [Fact(Timeout = Bound.Test)]
    public async Task AnEarlierExtensionStillShowsTheOverlays()
    {
        var cancel = TestContext.Current.CancellationToken;
        const string Kept = "const keptBoxes = () => [Main.panel._centerBox, Main.panel._rightBox, Main.panel._leftBox];";
        var earlier = await ExtensionBeforeAsync(
            code =>
            {
                const string Parts = "ddddddbbdddddd";
                Assert.Contains(Parts, code, StringComparison.Ordinal);
                var floor = FloorOnly().Replace(code, "");
                Assert.All(["<method name=\"Menu\">", "<method name=\"Windows\">"], call => Assert.DoesNotContain(call, floor, StringComparison.Ordinal));
                return floor.Replace(Parts, "ddddddbbdddd", StringComparison.Ordinal);
            },
            cancel,
            screens =>
            {
                Assert.Contains(Kept, screens, StringComparison.Ordinal);
                return screens.Replace(Kept, "const keptBoxes = () => [Main.panel._centerBox, Main.panel._rightBox];", StringComparison.Ordinal);
            });
        try
        {
            await using var desktop = await TestDesktop.StartAsync(DesktopKind.Gnome, [Monitor], earlier, cancel);
            var notices = await NoticeWatch.StartAsync(desktop, cancel);
            var told = notices.NextAsync(notice => notice.Actions.Count == 0, cancel);
            var scene = await Scene.ShowAsync(desktop, 1, fullScreen: false, stopped: false, cancel);

            Assert.Equal(0, await scene.DifferingAtAsync(Scene.OnWindow, cancel));
            Assert.Equal(0, await scene.DifferingAtAsync(Scene.OnPanel, cancel));
            await told;
        }
        finally
        {
            Directory.Delete(earlier, recursive: true);
        }
    }

    // A package puts thermi's extension in place, which GNOME reads at the next sign-in and leaves off: thermi turns it on,
    // and the overlays show at once. One the person turned off stays off, and its notice says how to turn it on, with no
    // button.
    [Theory(Timeout = Bound.Test)]
    [InlineData(ExtensionStart.NeverOn, true)]
    [InlineData(ExtensionStart.TurnedOff, false)]
    public async Task ThePackagesExtensionShowsTheOverlaysUnlessTurnedOff(ExtensionStart start, bool shows)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var desktop = await TestDesktop.StartAsync(DesktopKind.Gnome, [Monitor], TestShell.Thermi, cancel, start: start);
        var notices = await NoticeWatch.StartAsync(desktop, cancel);
        await desktop.WriteSettingsAsync(ThermiConfig.New with { Overlays = [Scene.Overlay with { Position = Scene.OnWindow }] }, cancel);
        await SensorFeed.ServeSteadyAsync(desktop.Session, SensorFeed.Desktop, cancel);
        Task off = notices.NextAsync(notice => notice.Actions.Count == 0, cancel);
        var thermi = await desktop.StartThermiAsync(["--trace"], cancel);
        Task shown = Traced.FirstAsync(thermi.Error, Traced.Shown, cancel);
        var first = await Task.WhenAny(shown, off);
        var enabled = await ShellGetAsync(desktop, "enabled-extensions", cancel);

        Assert.Equal(shows, first == shown);
        Assert.Equal(shows, enabled.Contains(ShellLink.Uuid, StringComparison.Ordinal));
    }

    // A copy of thermi's extension that says the protocol before its own, with its code changed as the test says.
    private static async Task<string> ExtensionBeforeAsync(
        Func<string, string> change, CancellationToken cancel, Func<string, string>? screensChange = null)
    {
        var copy = Directory.CreateTempSubdirectory("thermi-extension-").FullName;
        foreach (var file in Directory.EnumerateFiles(TestShell.Thermi))
        {
            File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        }

        var metadata = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(copy, "metadata.json"), cancel))!;
        metadata["thermi-protocol"] = (int)metadata["thermi-protocol"]! - 1;
        await File.WriteAllTextAsync(Path.Combine(copy, "metadata.json"), metadata.ToJsonString(), cancel);
        var code = Path.Combine(copy, "extension.js");
        await File.WriteAllTextAsync(code, change(await File.ReadAllTextAsync(code, cancel)), cancel);
        var screens = Path.Combine(copy, "screens.js");
        await File.WriteAllTextAsync(screens, (screensChange ?? (same => same))(await File.ReadAllTextAsync(screens, cancel)), cancel);
        return copy;
    }

    // What the Shell's interface declares past the overlay's own calls, which an extension before them lacks.
    [GeneratedRegex(
        @"<method name=""(Fade|Menu|Cursor|Copy|Watch|Activation|Windows)"">.*?</method>|<signal name=""(Key|Chosen)"">.*?</signal>",
        RegexOptions.Singleline | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex FloorOnly();

    private static async Task AnotherVersionShowsNothingAsync(string other, CancellationToken cancel)
    {
        await using var desktop = await TestDesktop.StartAsync(DesktopKind.Gnome, [Monitor], other, cancel);
        var notices = await NoticeWatch.StartAsync(desktop, cancel);
        await desktop.WriteSettingsAsync(ThermiConfig.New with { Overlays = [Scene.Overlay with { Position = Scene.OnWindow }] }, cancel);
        await SensorFeed.ServeSteadyAsync(desktop.Session, SensorFeed.Desktop, cancel);
        var before = await desktop.ScreenshotAsync(cancel);
        var update = notices.NextAsync("update-extension", cancel);
        var thermi = await desktop.StartThermiAsync([], cancel);

        var told = await update;
        var after = await desktop.ScreenshotAsync(cancel);
        // Its button is heard after the extension's Ready: thermi that read it still runs and asks GNOME for the update.
        var checking = notices.NextUpdateCheckAsync(cancel);
        await notices.ClickAsync(told, "update-extension", cancel);
        var asked = await Task.WhenAny(checking, thermi.WaitForExitAsync(cancel)) == checking;
        // The window takes the monitors the Shell tells only from an extension of its own protocol, as the overlay does, and
        // asks this one none: its map draws GDK's.
        var window = await desktop.Session.StartAsync(Built.Program("thermi"), ["settings", "--trace"], cancel: cancel);
        await Traced.FirstAsync(window.Error, Traced.WindowShown, cancel);
        var monitors = await desktop.Session.RunAsync(
            "gdbus", TestDesktop.Call("org.gnome.Shell", "/org/gnome/Shell", "Eval", "global.thermiMonitorsAsked ?? 0"), cancel: cancel);
        Assert.Equal(0, await Pictures.ChangedAsync(desktop.Session, before, after, UnderTheBar, cancel));
        Assert.True(asked, thermi.Error.Text);
        Assert.Equal("(true, '0')", monitors.Out.Trim());
    }

    // With no extension, thermi asks the Shell to install its own from extensions.gnome.org, which GNOME confirms itself,
    // and its notice offers to ask again. With its files in place that the running Shell has not read, as right after a
    // package put them there, it asks the same; the Shell, offline, installs nothing, so its notice says to sign in again,
    // with no button, and the person's settings turn the copy on for that sign-in. The first start's settings window offers
    // that sign-in alone, never a second install of what the package installed, and no notice says it again.
    private static async Task NoneIsInstalledFromTheStoreAsync(CancellationToken cancel)
    {
        await using var desktop = await TestDesktop.StartAsync(DesktopKind.Gnome, [Monitor], extension: null, cancel);
        var notices = await NoticeWatch.StartAsync(desktop, cancel);
        await desktop.WriteSettingsAsync(ThermiConfig.New, cancel);
        var asked = notices.NextInstallAsync(cancel);
        var offered = notices.NextAsync(ExtensionArrival.InstallAction, cancel);
        var missing = await desktop.StartThermiAsync([], cancel);
        var uuid = (string)JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(TestShell.Thermi, "metadata.json"), cancel))!["uuid"]!;
        Assert.Equal(uuid, await asked);
        await offered;
        missing.Kill();
        await missing.WaitForExitAsync(cancel);

        var placed = Directory.CreateDirectory(Path.Combine(desktop.Session.Variables["XDG_DATA_HOME"], "gnome-shell", "extensions", uuid)).FullName;
        foreach (var file in Directory.EnumerateFiles(TestShell.Thermi))
        {
            File.Copy(file, Path.Combine(placed, Path.GetFileName(file)));
        }

        var again = notices.NextInstallAsync(cancel);
        var told = notices.NextAsync(notice => notice.Actions.Count == 0, cancel);
        var unread = await desktop.StartThermiAsync([], cancel);
        Assert.Equal(uuid, await again);
        await told;
        unread.Kill();
        await unread.WaitForExitAsync(cancel);
        var enabled = await ShellGetAsync(desktop, "enabled-extensions", cancel);

        // The first start, as right after the package, which put the overlay's unit, opens the settings window on that
        // sign-in, which no notice repeats.
        var units = Directory.CreateDirectory(Path.Combine(desktop.Session.Variables["XDG_CONFIG_HOME"], "systemd", "user")).FullName;
        File.Copy(UserUnits.Unit, Path.Combine(units, UserUnit.Name));
        File.Delete(Settings.PathOf(desktop.Session));
        var repeated = notices.NextAsync(notice => notice.Actions.Count == 0, cancel);
        var logged = Path.Combine(desktop.Session.Variables["XDG_STATE_HOME"], "thermi", "thermi.log");
        var before = new FileInfo(logged).Length;
        var first = await desktop.StartFirstThermiAsync(["--trace"], cancel);
        var fix = await Traced.FirstAsync(first.Error, Traced.ExtensionFix, cancel);
        var where = await Traced.FirstAsync(first.Error, Traced.ExtensionUnread, cancel);
        await notices.SyncAsync(cancel);
        Assert.Contains($"'{uuid}'", enabled, StringComparison.Ordinal);
        Assert.Equal("next-sign-in", fix.About);
        Assert.Equal("window", where.About);
        Assert.False(repeated.IsCompleted, first.Error.Text);
        // The window opens with no call to an extension the Shell has yet to run, as at each sign-in before GNOME loads it.
        await Traced.FirstAsync(first.Error, Traced.WindowShown, cancel);
        var log = Encoding.UTF8.GetString((await File.ReadAllBytesAsync(logged, cancel))[(int)before..]);
        Assert.DoesNotContain(" ERR ", log, StringComparison.Ordinal);
        first.Kill();
        await first.WaitForExitAsync(cancel);
        await TurnedOffIsNotLookedUpAsync(desktop, notices, uuid, cancel);
    }

    // What the person turned off thermi never asks GNOME to install on its own: GNOME would look it up on extensions.gnome.org
    // before it asks anything. The copy the Shell has yet to read, turned off itself, gets a notice with no button; a missing
    // one, with every extension of theirs off, one whose button asks GNOME, which is the person's own asking.
    private static async Task TurnedOffIsNotLookedUpAsync(TestDesktop desktop, NoticeWatch notices, string uuid, CancellationToken cancel)
    {
        await ShellSetAsync(desktop, "disabled-extensions", $"['{uuid}']", cancel);
        await NotLookedUpAsync(desktop, notices, notice => notice.Actions.Count == 0, cancel);
        await OffEverywhereAsync(desktop, cancel);
        await TurnedOnByTheWindowAsync(desktop, uuid, cancel);
        Directory.Delete(Path.Combine(desktop.Session.Variables["XDG_DATA_HOME"], "gnome-shell", "extensions", uuid), recursive: true);
        await NotLookedUpAsync(desktop, notices, notice => notice.Actions.Contains(ExtensionArrival.InstallAction), cancel);
    }

    // A sign-in would not show the overlays of a copy turned off, so nothing says to sign in again: a first start keeps no
    // welcome for after one, its window offers to turn the copy on, and an agent hears that the desktop shows no overlay.
    private static async Task OffEverywhereAsync(TestDesktop desktop, CancellationToken cancel)
    {
        File.Delete(Settings.PathOf(desktop.Session));
        var first = await desktop.StartFirstThermiAsync(["--trace"], cancel);
        var fix = await Traced.FirstAsync(first.Error, Traced.ExtensionFix, cancel);
        var owed = File.Exists(Path.Combine(desktop.Session.Variables["XDG_STATE_HOME"], "thermi", "welcome-owed"));
        var status = JsonNode.Parse((await desktop.Session.RunAsync("thermi-cli", ["status", "--schema", "1"], cancel: cancel)).Out)!;
        first.Kill();
        await first.WaitForExitAsync(cancel);
        var problems = status["problems"]!.AsArray();
        var said = AgentStatus.Said(AgentProblem.OverlayCannotShow, os: HostOs.Linux, noOverlay: NoOverlayCause.Desktop).Fix;
        Assert.Multiple(
            () => Assert.Equal("disabled", fix.About),
            () => Assert.False(owed, "The first start held the welcome back for a sign-in that shows no overlay."),
            () => Assert.Equal(said, (string?)Assert.Single(problems, problem => (string?)problem!["code"] == "overlay-cannot-show")!["fix"]));
    }

    // The window's button turns the copy on in the person's settings, for the next sign-in, which the window offers then.
    // With every extension of theirs off, a switch of theirs that nothing of thermi's turns on, its bar says so, with no
    // button. The extensions on start empty, so only the press can add thermi's.
    private static async Task TurnedOnByTheWindowAsync(TestDesktop desktop, string uuid, CancellationToken cancel)
    {
        await ShellSetAsync(desktop, "enabled-extensions", "[]", cancel);
        var (window, _) = await WindowAsync(desktop, cancel);
        var turned = Traced.NextAsync(window.Error, Traced.ExtensionFix, cancel);
        await Accessible.PressAsync(desktop.Session, "t-extension-fix", cancel);
        var fix = await turned;
        window.Kill();
        await window.WaitForExitAsync(cancel);
        var disabled = await ShellGetAsync(desktop, "disabled-extensions", cancel);
        var enabled = await ShellGetAsync(desktop, "enabled-extensions", cancel);
        await ShellSetAsync(desktop, "disable-user-extensions", "true", cancel);
        var (allOff, explained) = await WindowAsync(desktop, cancel);
        allOff.Kill();
        await allOff.WaitForExitAsync(cancel);
        Assert.Multiple(
            () => Assert.Equal("next-sign-in", fix.About),
            () => Assert.DoesNotContain($"'{uuid}'", disabled, StringComparison.Ordinal),
            () => Assert.Contains($"'{uuid}'", enabled, StringComparison.Ordinal),
            () => Assert.Equal("all-off", explained.About));
    }

    // A settings window of its own, once it said the extension's fix it offers.
    private static async Task<(SessionProcess Window, Traced Fix)> WindowAsync(TestDesktop desktop, CancellationToken cancel)
    {
        var window = await desktop.Session.StartAsync(Built.Program("thermi"), ["settings", "--trace"], cancel: cancel);
        return (window, await Traced.FirstAsync(window.Error, Traced.ExtensionFix, cancel));
    }

    private static async Task ShellSetAsync(TestDesktop desktop, string key, string value, CancellationToken cancel)
    {
        var set = await desktop.Session.RunAsync("gsettings", ["set", "org.gnome.shell", key, value], cancel: cancel);
        Assert.True(set.Exit == 0, set.Error);
    }

    // An empty answer would pass for a list without thermi's extension, so a read that failed fails the test.
    private static async Task<string> ShellGetAsync(TestDesktop desktop, string key, CancellationToken cancel)
    {
        var got = await desktop.Session.RunAsync("gsettings", ["get", "org.gnome.shell", key], cancel: cancel);
        Assert.True(got.Exit == 0, got.Error);
        return got.Out;
    }

    private static async Task NotLookedUpAsync(TestDesktop desktop, NoticeWatch notices, Func<SentNotice, bool> told, CancellationToken cancel)
    {
        var lookedUp = notices.NextInstallAsync(cancel);
        var notice = notices.NextAsync(told, cancel);
        var thermi = await desktop.StartThermiAsync([], cancel);
        await notice;
        await notices.SyncAsync(cancel);
        thermi.Kill();
        await thermi.WaitForExitAsync(cancel);
        Assert.False(lookedUp.IsCompleted, $"GNOME was asked to install a turned-off extension. {thermi.Error.Text}");
    }

    // Weston offers neither the extension nor layer surfaces: thermi shows nothing, says why in one notice, and not again
    // the next time it starts. A start with no notices to say it on says nothing, so the next says it; one whose GTK cannot
    // start, with no display, is no desktop without surfaces, and says nothing of them. Its unit does not start it again.
    // Weston's DISPLAY names no X server until the test starts one.
    private static async Task NeitherSurfaceShowsAsync(TestDesktop desktop, CancellationToken cancel)
    {
        await desktop.WriteSettingsAsync(ThermiConfig.New, cancel);
        async Task EndsAsync(Dictionary<string, string>? variables, int code = OverlayStart.CannotShowCode)
        {
            var thermi = await desktop.Session.StartAsync(Built.Program("thermi"), [], variables, cancel);
            await thermi.WaitForExitAsync(cancel);
            Assert.Equal(code, thermi.ExitCode);
        }

        // Failed, with no start pending, where a restart would wait in auto-restart.
        var units = await UserUnits.StartAsync(desktop.Session, cancel);
        await (await units.StartWaitingAsync(cancel)).WaitForExitAsync(cancel);
        Assert.Equal("failed", await units.SystemctlAsync(["show", "-p", "SubState", "--value", "thermi.service"], cancel));
        var notices = await NoticeWatch.StartAsync(desktop, cancel);
        await EndsAsync(new Dictionary<string, string> { ["WAYLAND_DISPLAY"] = "", ["DISPLAY"] = "" }, 1);
        await notices.SyncAsync(cancel);
        var noDisplay = notices.Count("no-overlay");
        for (var start = 0; start < 2; start++)
        {
            await EndsAsync(null);
        }

        await notices.SyncAsync(cancel);
        Assert.Equal((0, 1), (noDisplay, notices.Count("no-overlay")));

        // With an X server on its DISPLAY too, as Xwayland in ChromeOS's Linux, the overlay shows there, through X11.
        // Not where Sway or Hyprland runs, which tile an X client's docks and would make it cover the screen.
        await XServers.StartXvfbAsync(desktop.Session, [Monitor], cancel);
        var sway = Path.Combine(desktop.Session.RuntimeFolder, "sway-ipc.sock");
        await File.WriteAllTextAsync(sway, "", cancel);
        await EndsAsync(new Dictionary<string, string> { ["SWAYSOCK"] = sway });
        File.Delete(sway);
        await TiledByHyprlandAsync(desktop.Session, EndsAsync, cancel);
        var shown = await desktop.ShowThermiAsync([], cancel);
        shown.Kill();
        await shown.WaitForExitAsync(cancel);
    }

    // A Hyprland that runs, as thermi finds one: its instance's folder, whose lock names a process called Hyprland.
    private static async Task TiledByHyprlandAsync(OwnSession session, Func<Dictionary<string, string>?, int, Task> ends, CancellationToken cancel)
    {
        var hyprland = await DesktopSocketTests.RunningAsAsync(session, "Hyprland", cancel);
        var instance = Directory.CreateDirectory(Path.Combine(session.RuntimeFolder, "hypr", "tiled")).FullName;
        await File.WriteAllTextAsync(Path.Combine(instance, "hyprland.lock"), $"{hyprland.Id}\nwayland-1\n", cancel);
        await ends(null, OverlayStart.CannotShowCode);
        hyprland.Kill();
        await hyprland.WaitForExitAsync(cancel);
        Directory.Delete(instance, recursive: true);
    }
}
