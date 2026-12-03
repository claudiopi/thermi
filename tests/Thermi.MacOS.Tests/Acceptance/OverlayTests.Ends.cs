using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// How thermi ends on the Mac (R28): asked to quit, at logout, where it cannot show and as root; what thermi register and
/// unregister leave of it (R27, R1); and its second, which nothing macOS does to save energy holds back (R29).
/// </summary>
public sealed partial class OverlayTests
{
    public enum End
    {
        QuitEvent,
        Terminated,
        OverSsh,
        AsRoot,
        Unregistered,
        RegisteredAgain,
        Unchanged,
    }

    public enum Beat
    {
        Hidden,
        Loaded,
    }

    // Waits until the app of a pid finished launching, for a line's bound, and then asks it to quit, as Activity Monitor's
    // Quit and the Dock do, with an Apple Event that needs no permission; true once it was asked, or launched for "wait".
    private const string Quit = """
        ObjC.import('AppKit');
        function run([pid, what]) {
          for (let tries = 0; tries < 100; tries++) {
            const app = $.NSRunningApplication.runningApplicationWithProcessIdentifier(Number(pid));
            if (!app.isNil() && app.finishedLaunching) {
              return what === 'quit' ? app.terminate : true;
            }
            delay(0.1);
          }
          return false;
        }
        """;

    [Theory(Timeout = Bound.Test)]
    [InlineData(End.QuitEvent)]
    [InlineData(End.Terminated)]
    [InlineData(End.OverSsh)]
    [InlineData(End.AsRoot)]
    [InlineData(End.Unregistered)]
    [InlineData(End.RegisteredAgain)]
    [InlineData(End.Unchanged)]
    public async Task ThermiEndsAsExitDoesOnMacOS(End row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        await mac.WriteSettingsAsync(ThermiConfig.New, cancel);
        Func<Task> end = row switch
        {
            End.QuitEvent or End.Terminated => () => QuitsAsExitDoesAsync(mac, row == End.QuitEvent, cancel),
            End.OverSsh or End.AsRoot => () => RefusesWhereItCannotShowAsync(mac, row == End.AsRoot, cancel),
            End.Unregistered => () => UnregisterEndsTheWindowAsync(mac, cancel),
            End.RegisteredAgain => () => RegisterKeepsOpenAtLoginAsync(mac, cancel),
            End.Unchanged => () => RegisterLeavesTheAgentsAsync(mac, cancel),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown end."),
        };
        await end();
    }

    // Asked to quit, or sent SIGTERM as at logout, the overlay of thermi's agent ends with 0, and launchd leaves it ended.
    private static async Task QuitsAsExitDoesAsync(TestMac mac, bool quitEvent, CancellationToken cancel)
    {
        await mac.Session.RunAsync(Built.Thermi, ["register"], cancel: cancel);
        var pid = await Launchd.PidAsync(mac.Session, Launchd.OverlayLabel, 0, cancel);
        // Once AppKit runs, as a person's thermi does long before they quit it or log out.
        var script = Path.Combine(mac.Session.Temporary, "quit.js");
        await File.WriteAllTextAsync(script, Quit, cancel);
        var asked = await mac.Session.RunAsync("osascript", ["-l", "JavaScript", script, $"{pid}", quitEvent ? "quit" : "wait"], cancel: cancel);
        if (!quitEvent)
        {
            await mac.Session.RunAsync("kill", ["-TERM", $"{pid}"], cancel: cancel);
        }

        var (gui, _) = await mac.Session.DomainsAsync(cancel);
        await Launchd.EndedAsync(mac.Session, gui, Launchd.OverlayLabel, cancel);
        var ended = await Launchd.PrintAsync(mac.Session, gui, Launchd.OverlayLabel, cancel);

        Assert.Equal("true", asked.Out.Trim());
        Assert.Contains("last exit code = 0", ended, StringComparison.Ordinal);
        Assert.DoesNotContain("pid = ", ended, StringComparison.Ordinal);
        // thermi-cli's monitors then tell of no overlay running.
        Assert.False(File.Exists(Path.Combine(mac.Session.Home, "Library", "Application Support", "thermi", "overlay.json")));
    }

    // Over SSH, where no window server is, and as root, thermi says why once and ends with 2, before writing anything.
    private static async Task RefusesWhereItCannotShowAsync(TestMac mac, bool asRoot, CancellationToken cancel)
    {
        var session = mac.Session;
        if (asRoot)
        {
            Assert.SkipWhen((await session.RunAsync("sudo", ["-n", "true"], cancel: cancel)).Exit != 0, "This user may not use sudo without a password.");
        }

        // A login of ssh's own, which sets SSH_CONNECTION as any does, in the session made for tests, whose screen answers.
        string[] login = ["-o", "BatchMode=yes", "localhost", $"export HOME='{session.Home}' TMPDIR='{session.Temporary}'; '{Built.Thermi}'"];
        var ran = asRoot ? await session.RunAsync("sudo", ["-n", "-E", Built.Thermi], cancel: cancel) : await session.RunAsync("ssh", login, cancel: cancel);
        var owned = await session.RunAsync("find", [session.Home, "-user", "root"], cancel: cancel);

        Assert.Equal(2, ran.Exit);
        Assert.Single(ran.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Empty(owned.Out.Trim());
        Assert.Equal(1, (await session.RunAsync("pgrep", ["-U", Environment.UserName, "-x", "thermi"], cancel: cancel)).Exit);
    }

    // thermi unregister ends every process of thermi's: the window opened from the Finder as the overlay runs, too.
    private static async Task UnregisterEndsTheWindowAsync(TestMac mac, CancellationToken cancel)
    {
        await mac.Session.RunAsync(Built.Thermi, ["register"], cancel: cancel);
        var overlay = await Launchd.PidAsync(mac.Session, Launchd.OverlayLabel, 0, cancel);
        await mac.Session.RunAsync("open", [Built.App], cancel: cancel);
        // Launch Services tells a program of plain .NET of no app's start, so the shell looks every tenth of a second, for a line's
        // bound, for the window the overlay starts as the app asks it to.
        string[] wait = ["-c", $"for i in $(seq {Bound.LineSeconds}0); do pgrep -P {overlay} -x thermi && exit 0; sleep 0.1; done; exit 1"];
        var started = await mac.Session.RunAsync("/bin/sh", wait, cancel: cancel);
        Assert.True(started.Exit == 0, $"The overlay of launchd's agent, {overlay}, started no window in {Bound.Line.TotalSeconds:0} s.");
        var window = int.Parse(started.Out.Trim(), CultureInfo.InvariantCulture);
        using var running = Process.GetProcessById(window);
        await mac.Session.RunAsync(Built.Thermi, ["unregister"], cancel: cancel);

        await running.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel);
        Assert.Equal(1, (await mac.Session.RunAsync("pgrep", ["-U", Environment.UserName, "-x", "thermi"], cancel: cancel)).Exit);
    }

    // The cask's reinstall runs thermi register again, which leaves Open at login off where the person turned it off.
    private static async Task RegisterKeepsOpenAtLoginAsync(TestMac mac, CancellationToken cancel)
    {
        await mac.Session.RunAsync(Built.Thermi, ["register", "--open-at-login", "off"], cancel: cancel);
        await mac.Session.RunAsync(Built.Thermi, ["register"], cancel: cancel);
        var agent = Path.Combine(mac.Session.Home, "Library", "LaunchAgents", $"{Launchd.OverlayLabel}.plist");

        Assert.NotEqual(true, (bool?)(await PackageTests.PlistAsync(mac.Session, agent, cancel))["RunAtLoad"]);
    }

    // thermi register again as the cask's reinstall runs it, with nothing changed, writes no plist and takes no agent out of
    // launchd: macOS's Background Task Management tells the person again that thermi runs in the background on each change,
    // where one notice of a first install is all they should see. It records no agent loaded from a home other than the
    // user's own, as the session's, so what the test sees is the files and launchd.
    private static async Task RegisterLeavesTheAgentsAsync(TestMac mac, CancellationToken cancel)
    {
        var session = mac.Session;
        await session.RunAsync(Built.Thermi, ["register"], cancel: cancel);
        using var running = Process.GetProcessById(await Launchd.PidAsync(session, Launchd.OverlayLabel, 0, cancel));
        var agents = Path.Combine(session.Home, "Library", "LaunchAgents");
        string[] plists = [Path.Combine(agents, $"{Launchd.ServiceLabel}.plist"), Path.Combine(agents, $"{Launchd.OverlayLabel}.plist")];
        var written = plists.Select(File.GetLastWriteTimeUtc).ToList();
        var registered = await session.RunAsync(Built.Thermi, ["register"], cancel: cancel);

        Assert.Equal(0, registered.Exit);
        Assert.Equal(written, plists.Select(File.GetLastWriteTimeUtc));
        Assert.False(running.HasExited, "thermi register took the overlay's agent out of launchd, which ended its overlay.");
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Beat.Hidden)]
    [InlineData(Beat.Loaded)]
    public async Task TheSecondKeepsItsBeatOnMacOS(Beat row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(null, cancel);
        await ServeAsRegisteredAsync(mac, SensorFeed.MacMini, cancel);
        if (row == Beat.Loaded)
        {
            // The person's own work at normal priority on every core, which a service macOS takes for background work yields
            // to: from before launchd starts the service, so its start runs under it too.
            var cores = int.Parse((await mac.Session.RunAsync("sysctl", ["-n", "hw.logicalcpu"], cancel: cancel)).Out.Trim(), CultureInfo.InvariantCulture);
            for (var core = 0; core < cores; core++)
            {
                mac.Session.Start("/bin/sh", ["-c", "while :; do :; done"]);
            }
        }

        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        // Every overlay off the screen, as Hide overlays leaves them, which macOS naps an app for: one shown only over an
        // app full screen, with none.
        var shown = row == Beat.Hidden ? Visibility.OnlyInFullscreen : Visibility.Always;
        var overlay = OverlayConfig.First with { Position = new(main.X + 200, main.Y + 200), Visibility = shown };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [overlay] }, cancel);
        // thermi shows once launchd started the service for it and it served its first second; a client of its seconds then,
        // which ends with 3 once one comes more than 3 s after the last.
        var thermi = await mac.ShowThermiAsync([], cancel);
        var served = mac.Session.Start("thermi-cli", ["watch", Metrics.CpuTemperature.Id]);

        // A minute of the service's seconds and of thermi's, each armed now, so none passes unseen.
        var lines = Task.WhenAll(Enumerable.Range(1, 60).Select(count => SeenAsync(served.Out, count, cancel)));
        var paints = await Task.WhenAll(Enumerable.Range(1, 60).Select(count => Traced.NextAsync(thermi.Error, Traced.Paint, cancel, count)));
        var seen = (await lines).OfType<double>().ToList();

        if (seen.Count < 60)
        {
            Assert.Fail($"The service served {seen.Count} seconds of 60: {served.Error.Late("ended").Message}");
        }

        Assert.All(Gaps(seen), gap => Assert.True(gap < 2, $"The service served {gap:0.0} s after its last second."));
        Assert.All(Gaps(paints.Select(paint => paint.At)), gap => Assert.True(gap < 2, $"thermi painted {gap:0.0} s after its last second."));
    }

    // When the count-th line of readings came, in seconds, as thermi-cli stamped it when it wrote it, so the test's own
    // scheduling under the load never reads as a late second; null once the watch ended or went quiet first.
    private static async Task<double?> SeenAsync(Lines lines, int count, CancellationToken cancel)
    {
        string line;
        try
        {
            line = await lines.NextAsync(each => each.StartsWith('{'), "a line of readings", cancel, count);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            return null;
        }

        return JsonNode.Parse(line)!["at"]!.GetValue<DateTimeOffset>().ToUnixTimeMilliseconds() / 1e3;
    }

    private static List<double> Gaps(IEnumerable<double> times)
    {
        var all = times.ToList();
        return [.. all.Zip(all.Skip(1), (first, next) => next - first)];
    }

    // The service's agent as thermi register writes it, its priority and session among it, but the build's service, which the
    // build's app does not hold as the .dmg's does, on the session's socket and replaying a recording, so its second is the
    // recording's on any Mac.
    private static async Task ServeAsRegisteredAsync(TestMac mac, string recording, CancellationToken cancel)
    {
        var session = mac.Session;
        await session.RunAsync(Built.Thermi, ["register", "--open-at-login", "off"], cancel: cancel);
        var (_, user) = await session.DomainsAsync(cancel);
        await session.RunAsync("launchctl", ["bootout", $"{user}/{Launchd.ServiceLabel}"], cancel: cancel);
        var plist = Path.Combine(session.Home, "Library", "LaunchAgents", $"{Launchd.ServiceLabel}.plist");
        string[][] changes =
        [
            ["-replace", "Sockets.Listener.SockPathName", "-string", session.Socket],
            ["-replace", "ProgramArguments.0", "-string", Built.Program("thermi-sensors")],
            ["-insert", "ProgramArguments.1", "-string", "--replay"],
            ["-insert", "ProgramArguments.2", "-string", Built.Recording(recording)],
        ];
        foreach (var change in changes)
        {
            await session.RunAsync("plutil", [.. change, plist], cancel: cancel);
        }

        if (session.Variables.TryGetValue("DOTNET_ROOT", out var dotnet))
        {
            await session.RunAsync("plutil", ["-insert", "EnvironmentVariables", "-dictionary", plist], cancel: cancel);
            await session.RunAsync("plutil", ["-insert", "EnvironmentVariables.DOTNET_ROOT", "-string", dotnet, plist], cancel: cancel);
        }

        if (Screen.KeptPath("thermi-sensors-stderr") is { } stderr)
        {
            await session.RunAsync("plutil", ["-insert", "StandardErrorPath", "-string", stderr, plist], cancel: cancel);
        }

        var loaded = await session.RunAsync("launchctl", ["bootstrap", user, plist], cancel: cancel);
        Assert.True(loaded.Exit == 0, $"launchd did not load the service as thermi register writes it: {loaded.Error}");
    }
}
