using System.Diagnostics;
using System.Text;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// <c>thermi-sensors</c> on macOS (<c>docs/specs/008-macos/spec.md</c>, R5 to R8): what it reads from recordings of what
/// a Mac's IOKit answered, what its recordings hold, its socket, and the agents <c>thermi register</c> loads.
/// </summary>
[Trait("Page", "None")]
public sealed partial class ServiceTests
{
    public enum Mac
    {
        AtRest,
        UnderLoad,
        VanishingKeys,
        NotANumber,
        OtherChip,
        Fanless,
        VirtualMachine,
    }

    public enum Client
    {
        Person,
        OverSsh,
        AnotherUsersServer,
        AnotherUsersHeldServer,
        Writer,
        NamedSocket,
    }

    public enum FirstStart
    {
        Register,
        FromTheFinder,
        Unloaded,
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Mac.AtRest)]
    [InlineData(Mac.UnderLoad)]
    [InlineData(Mac.VanishingKeys)]
    [InlineData(Mac.NotANumber)]
    [InlineData(Mac.OtherChip)]
    [InlineData(Mac.Fanless)]
    [InlineData(Mac.VirtualMachine)]
    public async Task TheServiceReadsWhatTheMacGives(Mac mac)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var recording = await RecordingOfAsync(session, mac, cancel);
        var seconds = Directory.GetDirectories(recording).Length;
        var dump = Path.Combine(session.Temporary, "dump.jsonl");
        var raw = Path.Combine(session.Temporary, "raw");

        // It records what it reads too, as --raw does on a Mac, whatever the Mac gave.
        var ran = await session.RunAsync(
            Built.Program("thermi-sensors"), ["--replay", recording, "--raw", raw, "--dump", dump, "--seconds", $"{seconds}"], cancel: cancel);

        Assert.Equal(0, ran.Exit);
        var recorded = Snapshots(Built.Recording(Source(mac)) + ".json");
        var read = Snapshots(dump);
        Assert.Equal(seconds, read.Count);
        Metric[] counted = [Metrics.CpuTemperature, Metrics.CpuPower, Metrics.RamUsed];
        foreach (var (second, (was, now)) in recorded.Zip(read).Index())
        {
            var expected = SensorMap.Read(was, OverlayConfig.First);
            var readings = SensorMap.Read(now, OverlayConfig.First);
            foreach (var metric in Metrics.All.Where(metric => metric.Label != MetricLabel.Fps && !counted.Contains(metric)))
            {
                // A value the Mac does not give is missing, never a number: a vanished key, a fan that is not there. The
                // uptime and the clock read the moment the recording kept, as the Mac read them then.
                Assert.Equal(Missing(mac, metric, second) ? null : expected[metric.Id].Usable, readings[metric.Id].Usable);
            }

            // The CPU's temperature is its cores' hottest, its power the CPU's energy over the second, and the RAM used
            // Activity Monitor's, each as the recording itself holds it: none where it holds none.
            var (hottest, watts, used) = Counted(recording, second);
            Near(hottest, readings[Metrics.CpuTemperature.Id].Usable);
            Near(watts, readings[Metrics.CpuPower.Id].Usable);
            Near(used, readings[Metrics.RamUsed.Id].Usable);
            // Loopback, tunnels, bridges and Apple's peer-to-peer adapters are set apart, as Windows' virtual ones are.
            Assert.Equal(was.VirtualAdapters ?? [], now.VirtualAdapters ?? []);
            Assert.NotEmpty(now.VirtualAdapters ?? []);
        }
    }

    [Fact(Timeout = Bound.Test)]
    public async Task AMacRecordingReplaysAndNamesNoMac()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var mac = Raw.Copy(session, SensorFeed.MacMini);
        string[] names = ["robins-mac-mini", "robin", "C02ZK1ABCDEF", "a8:a1:59:12:34:56"];
        await Raw.NameTheMacAsync(mac, names, cancel);
        var raw = Path.Combine(session.Temporary, "raw");
        var dump = Path.Combine(session.Temporary, "dump.jsonl");
        var replayed = Path.Combine(session.Temporary, "replayed.jsonl");

        string[][] runs = [["--replay", mac, "--raw", raw], ["--replay", mac, "--dump", dump], ["--replay", raw, "--dump", replayed]];
        foreach (var args in runs)
        {
            Assert.Equal(0, (await session.RunAsync(Built.Program("thermi-sensors"), [.. args, "--seconds", "3"], cancel: cancel)).Exit);
        }

        Assert.Equal(await File.ReadAllLinesAsync(dump, cancel), await File.ReadAllLinesAsync(replayed, cancel));
        var written = Directory.EnumerateFiles(raw, "*", SearchOption.AllDirectories).Append(dump).Select(File.ReadAllText).ToList();
        Assert.All(names.Append(session.Home), name => Assert.DoesNotContain(written, text => text.Contains(name, StringComparison.OrdinalIgnoreCase)));
    }

    // launchd starts the service at its socket's first client, in the person's background session, which an SSH login
    // shares; another user's server stands where the service's socket would be, or where THERMI_SENSORS_SOCKET points, and
    // one whose socket launchd holds, as root, where it points.
    [Theory(Timeout = Bound.Test)]
    [InlineData(Client.Person)]
    [InlineData(Client.OverSsh)]
    [InlineData(Client.AnotherUsersServer)]
    [InlineData(Client.AnotherUsersHeldServer)]
    [InlineData(Client.Writer)]
    [InlineData(Client.NamedSocket)]
    public async Task TheSocketServesOnlyThePersonsService(Client client)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = OwnSession.OnScreen();
        await File.WriteAllTextAsync(Path.Combine(session.Temporary, "writer.py"), Writer, cancel);
        await using var impostor = client is Client.AnotherUsersServer or Client.NamedSocket ? await Impostor.StartAsync(session, cancel) : null;
        await using var held = client == Client.AnotherUsersHeldServer ? await HeldImpostor.StartAsync(session, cancel) : null;
        if (client == Client.AnotherUsersServer)
        {
            // Another user's server where the service's socket would be: the session's socket leads to it.
            File.CreateSymbolicLink(session.Socket, impostor!.Socket);
        }
        else
        {
            await Launchd.LoadServiceAsync(session, SensorFeed.MacMini, cancel);
        }

        // The last client closes between these two clocks: the service lingers at least from the first, and ends at most from
        // the second.
        var connected = TimeProvider.System.GetTimestamp();
        var said = await ConnectAsync(session, client, impostor?.Socket ?? held?.Socket ?? "", cancel);
        var left = TimeProvider.System.GetTimestamp();
        var (_, user) = await session.DomainsAsync(cancel);
        var service = await Launchd.PrintAsync(session, user, Launchd.ServiceLabel, cancel);
        var ended = service is null ? null : await EndedAfterAsync(session, user, service, (connected, left), cancel);

        // The person reads the service's lines, over SSH too, and refuses a server of another user's wherever it listens.
        var trusted = client is Client.Person or Client.OverSsh or Client.Writer;
        Assert.Equal(trusted ? 0 : 3, said.Exit);
        if (client == Client.Writer)
        {
            var lines = said.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(3, new SnapshotLines().Add(Encoding.UTF8.GetBytes(string.Join('\n', lines[..3]) + '\n')).Count);
            Assert.True(Unread(lines[3]) >= 7 * 1024, $"The service read what the client wrote: {lines[3]}");
        }
        else
        {
            Assert.Equal(trusted, said.Out.Contains($"\"{Metrics.CpuTemperature.Id}\"", StringComparison.Ordinal));
        }

        Assert.True(client == Client.AnotherUsersServer || service is not null, "launchd had no service to start at the socket.");
        Assert.True(!trusted || ended is { Lingered: >= 10, After: < 15 }, $"The service ended {ended} s after the last client left.");
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(FirstStart.Register)]
    [InlineData(FirstStart.FromTheFinder)]
    [InlineData(FirstStart.Unloaded)]
    public async Task TheAgentsAreThePersonsAlone(FirstStart start)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = OwnSession.OnScreen();
        var (gui, user) = await session.DomainsAsync(cancel);
        var agents = Path.Combine(session.Home, "Library", "LaunchAgents");
        var settings = Path.Combine(session.Home, "Library", "Application Support", "thermi", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.Copy(Built.Config("v6.json"), settings);

        var registered = await StartFirstAsync(session, start, cancel);
        var service = await Launchd.PrintAsync(session, user, Launchd.ServiceLabel, cancel);
        var overlay = await Launchd.PrintAsync(session, gui, Launchd.OverlayLabel, cancel);
        var overlayPid = await Launchd.PidAsync(session, Launchd.OverlayLabel, 0, cancel);
        // Opened again as the agent's overlay runs, the app leaves it be and has it open the settings window, its child, which
        // is no overlay.
        var again = await OpenAsync(session, cancel);
        const StringSplitOptions Split = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;
        var thermis = (await session.RunAsync("pgrep", ["-U", gui.Split('/')[1], "-x", "thermi"], cancel: cancel)).Out.Split('\n', Split);
        var windows = (await session.RunAsync("pgrep", ["-P", $"{overlayPid}", "-x", "thermi"], cancel: cancel)).Out.Split('\n', Split);
        var overlays = string.Join('\n', thermis.Except(windows, StringComparer.Ordinal));
        var unregistered = await session.RunAsync(Built.Thermi, ["unregister"], cancel: cancel);
        var left = Directory.Exists(agents) ? Directory.GetFiles(agents) : [];
        string?[] gone =
            [await Launchd.PrintAsync(session, user, Launchd.ServiceLabel, cancel), await Launchd.PrintAsync(session, gui, Launchd.OverlayLabel, cancel)];
        var off = await session.RunAsync(Built.Thermi, ["register", "--open-at-login", "off"], cancel: cancel);
        // launchd starts an agent that runs at load as it loads it, so a second later one that does not has never run.
        var overlayOff = await session.RunAsync("/bin/sh", ["-c", $"sleep 1; launchctl print {gui}/{Launchd.OverlayLabel}"], cancel: cancel);
        // The cask's reinstall: its uninstall unregisters, then its install registers again, with no choice given.
        var reinstalled = (await session.RunAsync(Built.Thermi, ["unregister"], cancel: cancel)).Exit
            + (await session.RunAsync(Built.Thermi, ["register"], cancel: cancel)).Exit;
        var kept = await PackageTests.PlistAsync(session, Path.Combine(agents, $"{Launchd.OverlayLabel}.plist"), cancel);

        // Both loaded with no prompt, each in its session: the service started by its socket and every 4 hours to check for
        // updates; the overlay kept alive when it crashes, and not once it exits, as Exit thermi does.
        Assert.Equal((0, 0, 0, 0), (registered.Exit, again.Exit, unregistered.Exit, off.Exit));
        Assert.NotNull(service);
        // Run as apps are, never as background work, which macOS holds back behind the person's own.
        Assert.Contains("spawn type = interactive", service, StringComparison.Ordinal);
        Assert.Contains("sensors.sock", service, StringComparison.Ordinal);
        Assert.Contains("run interval = 14400 seconds", service, StringComparison.Ordinal);
        Assert.NotNull(overlay);
        Assert.Contains("spawn type = interactive", overlay, StringComparison.Ordinal);
        Assert.Contains("after crash => 1", overlay, StringComparison.Ordinal);
        // One overlay runs, the agent's, which launchd starts again after a crash: the app the Finder opened left it to launchd.
        Assert.Equal($"{overlayPid}", overlays);
        // Unregister takes both out of launchd and their plists away, and keeps the person's settings.
        Assert.DoesNotContain(gone, printed => printed is not null);
        Assert.Empty(left);
        Assert.Equal(await File.ReadAllTextAsync(Built.Config("v6.json"), cancel), await File.ReadAllTextAsync(settings, cancel));
        // With Open at login off, the overlay's agent stays, so the window turns it on again, but launchd starts it at no
        // login: loading it is what a login does.
        Assert.Equal(0, overlayOff.Exit);
        Assert.Contains("runs = 0", overlayOff.Out, StringComparison.Ordinal);
        // A reinstall keeps it off, as the person left it.
        Assert.Equal(0, reinstalled);
        Assert.False((bool)kept["RunAtLoad"]!);
    }

    // thermi register from a shell; or thermi.app opened as the Finder opens it, by a person with no agents, or with the
    // overlay's taken out of launchd, as a bootout by hand leaves it, its plist kept.
    private static async Task<Ran> StartFirstAsync(OwnSession session, FirstStart start, CancellationToken cancel)
    {
        if (start == FirstStart.Register)
        {
            return await session.RunAsync(Built.Thermi, ["register"], cancel: cancel);
        }

        if (start == FirstStart.Unloaded)
        {
            await session.RunAsync(Built.Thermi, ["register"], cancel: cancel);
            var (gui, _) = await session.DomainsAsync(cancel);
            using var overlay = Process.GetProcessById(await Launchd.PidAsync(session, Launchd.OverlayLabel, 0, cancel));
            await session.RunAsync("launchctl", ["bootout", $"{gui}/{Launchd.OverlayLabel}"], cancel: cancel);
            await overlay.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel);
        }

        return await OpenAsync(session, cancel);
    }

    // A new copy of thermi.app opened through Launch Services, until it ends: with the session's environment, of which
    // launchd gives the app it starts none.
    private static Task<Ran> OpenAsync(OwnSession session, CancellationToken cancel)
    {
        string[] environment = [.. session.Variables.SelectMany(variable => new[] { "--env", $"{variable.Key}={variable.Value}" })];
        return session.RunAsync("open", ["-W", "-n", .. environment, Built.App], cancel: cancel);
    }

    private static List<Snapshot> Snapshots(string file) => [.. File.ReadLines(file).Select(line => SnapshotJson.Read(line)!)];
}
