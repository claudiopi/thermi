using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Thermi.App.SettingsFile;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// <c>thermi-cli</c>'s commands as an agent runs them (<c>docs/specs/003-agents/spec.md</c>): one JSON document or nothing
/// on stdout, why on stderr, an exit code for each way a command ends, and edits written as the window writes them.
/// </summary>
public sealed partial class AgentCommandTests : IDisposable
{
    private const string TooHigh = """{"kind":"threshold","item":"cpu.temperature","warning":95,"critical":90}""";

    private readonly AgentRig _rig = new();

    public void Dispose() => _rig.Dispose();

    public enum Ending
    {
        Done,
        Stopped,
        Broken,
        Unpainted,
    }

    // The ways each command ends that no test of its own already holds: an edit's 0, 1 and 4, a look's, a read's past
    // 60 seconds, the start at sign-in's, monitors' and looks' 0, status's with the service stopped and a write's on a
    // broken file are theirs. A picture the host could not paint is said on stderr alone, as an elevated write's refusal.
    [Theory] // Rows: each a command and a way it ends, which its exit code alone tells an agent, and a scale past each end or in a comma
    [InlineData(Ending.Done, 0, "status", "--schema", "1")]
    [InlineData(Ending.Done, 2, "read", "no.such.metric")]
    [InlineData(Ending.Done, 2, "watch", "no.such.metric")]
    [InlineData(Ending.Done, 2, "edit", "not json")]
    [InlineData(Ending.Done, 2, "status", "--schema", "2")]
    [InlineData(Ending.Done, 2, "preview", "--overlay", "1")]
    [InlineData(Ending.Done, 2, "preview", "--scale", "1,5")]
    [InlineData(Ending.Done, 2, "preview", "--scale", "0.2")]
    [InlineData(Ending.Done, 2, "preview", "--scale", "8.5")]
    [InlineData(Ending.Unpainted, 1, "preview")]
    [InlineData(Ending.Stopped, 3, "read")]
    [InlineData(Ending.Stopped, 3, "sensors")]
    [InlineData(Ending.Stopped, 3, "preview")]
    [InlineData(Ending.Broken, 4, "config")]
    [InlineData(Ending.Broken, 4, "preview")]
    public async Task EveryCommandEndsWithItsCode(Ending ending, int exit, params string[] args)
    {
        if (ending == Ending.Stopped)
        {
            _rig.Sensors = () => new RecordedFeed([], ServiceState.Stopped);
        }

        if (ending == Ending.Broken)
        {
            _rig.Folder.Write("{ \"version\": ");
        }

        _rig.Unpaintable = ending == Ending.Unpainted;
        var end = await _rig.RunAsync(args);

        Assert.Equal(exit, end.Exit);
        Assert.Equal(exit == 0, end.Error.Length == 0);
        if (end.Out.Length > 0)
        {
            Assert.Single(end.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal(AgentSchema.Current, (int)end.Json["schema"]!);
        }

        Assert.Equal((exit is 0 or 1 && ending != Ending.Unpainted) || args[0] == "config", end.Out.Length > 0);
    }

    // From an elevated terminal, a command that may write the settings, a look, the finder's mark or the start at sign-in
    // is refused before it writes anything, as a link in the user's folders could send an elevated write anywhere; one
    // that only reads still answers. An MCP session's writes are refused one by one, as AgentsOnlyReadWhenThePersonSaysSo
    // shows.
    [Theory] // Rows: each one operand of Writes or its other side, which Stryker makes no mutant of; a security check holds each
    [InlineData(true, "edit", """{"kind":"item","item":"cpu.load","field":"name","value":"Load"}""")]
    [InlineData(true, "look", "save", "Mine", "--overlay", "0")]
    [InlineData(true, "start-with-windows", "on")]
    [InlineData(false, "start-with-windows")]
    public async Task AnElevatedCliOnlyReads(bool writes, params string[] args)
    {
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var before = _rig.Folder.Text();
        _rig.Raised = true;

        var end = await _rig.RunAsync(args);

        Assert.Equal(
            (writes ? 1 : 0, writes ? Texts.Key(Refusal.RaisedReadsOnly) : null, before),
            (end.Exit, (string?)end.Json["refusal"], _rig.Folder.Text()));
    }

    // The service as status finds it, with no overlay running, or a per-user install's own host, which runs only while thermi
    // does; what the commands answer does not hang on an overlay.
    [Theory] // Rows: each an arm of the status's problems, whose answer Stryker makes no mutant of
    [InlineData(TestRecordings.Admin, ServiceState.Running, false, true, null)]
    [InlineData(TestRecordings.NoAdmin, ServiceState.Running, false, true, AgentProblem.DriverMissing)]
    [InlineData(null, ServiceState.Stopped, false, true, AgentProblem.ServiceStopped)]
    [InlineData(null, ServiceState.Stale, false, true, AgentProblem.ServiceStale)]
    [InlineData(null, ServiceState.Stopped, true, true, AgentProblem.PipeTaken)]
    [InlineData(null, ServiceState.Stopped, false, false, AgentProblem.ServiceMissing)]
    [InlineData(TestRecordings.NoAdmin, ServiceState.Running, false, false, AgentProblem.DriverMissing, true)]
    [InlineData(null, ServiceState.Stopped, false, false, AgentProblem.NotRunning, true)]
    public async Task AgentsNeedNoOverlay(string? recording, ServiceState state, bool taken, bool installed, AgentProblem? problem, bool perUser = false)
    {
        _rig.PerUser = perUser;
        IReadOnlyList<Snapshot> snapshots = recording is null ? [] : [TestRecordings.Read(recording)];
        _rig.Sensors = () => new RecordedFeed(snapshots, state, taken);
        _rig.Installed = installed;
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));

        var asked = await _rig.RunAsync("status");
        Assert.Equal((0, ""), (asked.Exit, asked.Error));
        var status = asked.Json;

        Assert.False((bool)status["overlay"]!);
        Assert.Equal(problem is { } code ? [System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(code.ToString())] : [],
            status["problems"]!.AsArray().Select(each => (string)each!["code"]!));

        // With the sensors alone, there is no menu or window to send the person to, so a fix that names one says otherwise.
        _rig.SensorsOnly = true;
        var sensorsOnly = (await _rig.RunAsync("status")).Json;
        _rig.SensorsOnly = false;
        Assert.Equal(
            problem is AgentProblem.ServiceStopped or AgentProblem.DriverMissing,
            (string?)sensorsOnly["problems"]!.AsArray().FirstOrDefault()?["fix"] != (string?)status["problems"]!.AsArray().FirstOrDefault()?["fix"]);
        if (recording is not null)
        {
            string[][] commands = [["read"], ["sensors"], ["config"], ["edit", """{"kind":"item","item":"cpu.load","field":"name","value":"Load"}"""]];
            foreach (var command in commands)
            {
                var alone = await _rig.RunAsync(command);
                _rig.Overlay = true;
                var beside = await _rig.RunAsync(command);
                _rig.Overlay = false;
                Assert.Equal((0, WithoutTime(alone.Out)), (beside.Exit, WithoutTime(beside.Out)));
            }
        }
    }

    // On macOS no frame is read, nor on Linux from a service that sends no frame slots, and with no overlay running no
    // monitor is measured. On Linux a CPU with no temperature lacks the kernel's module for it, as a virtual machine's
    // always does, and a session the overlay cannot show in says so, in status and in monitors; the missing module's cause
    // and fix are Linux's own, as are GNOME's when its Shell reads thermi's extension only at the next sign-in. An overlay
    // that ended where gtk4-layer-shell is missing, so none runs to measure the monitors, has a cause and fix of its own:
    // the desktop could show it once the library is there. A Mac's virtual machine gives no CPU temperature, and the Mac
    // needs no driver for one; the Mac says each problem of its service, its frames and its monitors in words of its own,
    // never Windows' or Linux's. The Mac's rows, spec 008's R22, sit in no step's budget: A9 runs its commands end to end
    // with its service serving, where no such problem is staged.
    [Theory] // Rows: Linux's desktops, which show, show none, lack the library or sign in again; a Mac's VM, and each problem of its service.
    [InlineData(HostOs.Linux, true, null, null)]
    [InlineData(HostOs.Linux, false, NoOverlayCause.Desktop, null)]
    [InlineData(HostOs.Linux, true, NoOverlayCause.LayerShellMissing, null)]
    [InlineData(HostOs.Linux, true, NoOverlayCause.SignInAgain, null)]
    [InlineData(HostOs.MacOS, false, null, null)]
    [InlineData(HostOs.MacOS, false, null, AgentProblem.ServiceMissing)]
    [InlineData(HostOs.MacOS, false, null, AgentProblem.ServiceStopped)]
    [InlineData(HostOs.MacOS, false, null, AgentProblem.ServiceStale)]
    [InlineData(HostOs.MacOS, false, null, AgentProblem.PipeTaken)]
    public async Task StatusSaysWhatEachOsLacks(HostOs os, bool cpuTemperature, NoOverlayCause? cannotShow, AgentProblem? service)
    {
        Serve(os, cpuTemperature, service);
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        _rig.Os = os;
        _rig.OverlayCannotShow = cannotShow;
        _rig.Screens = os == HostOs.Linux && cannotShow is null ? _rig.Screens : [];
        _rig.WhyNoScreens = (os, cannotShow) switch
        {
            (HostOs.Linux, null) => null,
            (_, NoOverlayCause.Desktop or NoOverlayCause.SignInAgain) => AgentProblem.OverlayCannotShow,
            _ => AgentProblem.OverlayNotRunning,
        };

        var problems = (await _rig.RunAsync("status")).Json["problems"]!.AsArray().Select(problem => problem!.AsObject()).ToList();
        var monitors = (await _rig.RunAsync("monitors")).Json;

        string[] expected =
        [
            .. service is { } unserved ? [Code(unserved)] : Array.Empty<string>(),
            .. os == HostOs.Linux && !cpuTemperature ? ["driver-missing"] : Array.Empty<string>(),
            "frames-not-read",
            .. cannotShow is null ? [] : new[] { "overlay-cannot-show" },
        ];
        Assert.Equal(expected, problems.Select(problem => (string)problem["code"]!));
        Assert.Equal(_rig.WhyNoScreens is { } why ? Code(why) : null, (string?)monitors["problem"]?["code"]);
        Assert.Equal(_rig.Screens.Count, monitors["monitors"]!.AsArray().Count);
        var windows = AgentStatus.Said(AgentProblem.DriverMissing);
        Assert.All(problems.Where(problem => (string)problem["code"]! == "driver-missing"),
            problem => Assert.Equal((false, false), ((string)problem["cause"]! == windows.Cause, (string)problem["fix"]! == windows.Fix)));
        var desktop = AgentStatus.Said(AgentProblem.OverlayCannotShow, os: HostOs.Linux);
        Assert.All(problems.Where(problem => (string)problem["code"]! == "overlay-cannot-show"),
            problem => Assert.Equal(
                (cannotShow == NoOverlayCause.Desktop, cannotShow == NoOverlayCause.Desktop),
                ((string)problem["cause"]! == desktop.Cause, (string)problem["fix"]! == desktop.Fix)));
        List<JsonObject> mac = os == HostOs.MacOS ? [.. problems, monitors["problem"]!.AsObject()] : [];
        Assert.All(mac, SaidAsTheMacSays);
    }

    // The service as each row has it: a Mac's virtual machine, the PC's recording with or without its CPU's temperature, or
    // one of the service's problems, which sends nothing.
    private void Serve(HostOs os, bool cpuTemperature, AgentProblem? service)
    {
        var admin = TestRecordings.Read(TestRecordings.Admin);
        IReadOnlyList<Snapshot> snapshots = (os, service) switch
        {
            (_, not null) => [],
            (HostOs.MacOS, _) => TestRecordings.Series(TestRecordings.MacVm),
            _ when cpuTemperature => [admin],
            _ => [admin with { Sensors = [.. admin.Sensors.Where(sensor => sensor is not { HardwareType: "Cpu", Type: nameof(SensorKind.Temperature) })] }],
        };
        var state = service == AgentProblem.ServiceStale ? ServiceState.Stale : ServiceState.Stopped;
        _rig.Sensors = () => new RecordedFeed(snapshots, state, taken: service == AgentProblem.PipeTaken);
        _rig.Installed = service != AgentProblem.ServiceMissing;
    }

    // A problem in the Mac's own words, which name neither Windows' nor Linux's menus, tools, services or OS.
    private static void SaidAsTheMacSays(JsonObject problem)
    {
        var code = Enum.GetValues<AgentProblem>().Single(each => Code(each) == (string)problem["code"]!);
        var said = new ProblemAnswer(code, (string)problem["cause"]!, (string)problem["fix"]!);
        Assert.DoesNotContain(said, new[] { AgentStatus.Said(code), AgentStatus.Said(code, os: HostOs.Linux) });
    }

    private static string Code(AgentProblem problem) => System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(problem.ToString());

    [Fact]
    public async Task ReadSamplesGiveMinMaxAverage()
    {
        // The recording holds the CPU's load and the fans; its tenth second reads nothing, as when every sensor dropped out.
        var series = TestRecordings.Series(TestRecordings.CpuLoad).Select((sample, at) => at == 9 ? new Snapshot([]) : sample).ToList();
        _rig.Sensors = () => new RecordedFeed(series);
        var ids = new[] { "cpu.load", "/lpc/it8689e/0/fan/0", AgentReads.ItemPrefix + "cpu.load" };

        var end = await _rig.RunAsync(["read", "--seconds", "10", .. ids]);

        Assert.Equal(0, end.Exit);
        var config = new ThermiConfig();
        foreach (var (id, value) in ids.Zip(end.Json["values"]!.AsArray()))
        {
            var each = series.Take(10)
                .Select(sample => AgentReads.Read([sample], config, [id], HostOs.Windows) is { Values: [var one] } ? one.Value : null)
                .OfType<double>()
                .ToList();
            Assert.Equal(9, each.Count);
            Assert.Equal(each.Count, (int)value!["samples"]!);
            Assert.Equal(each.Min(), (double)value["min"]!, 6);
            Assert.Equal(each.Max(), (double)value["max"]!, 6);
            Assert.Equal(each.Average(), (double)value["average"]!, 6);
        }

        Assert.Equal(
            (2, 2, 2),
            ((await _rig.RunAsync("read", "--seconds", "0")).Exit, (await _rig.RunAsync("read", "--seconds", "61")).Exit,
                (await _rig.RunAsync("read", "--seconds", "many")).Exit));
    }

    // A watch of the same series, with stdin kept open: a line each second, the sensor that dropped out of one read as
    // missing, and once the service goes quiet, its end with why.
    [Fact]
    public async Task AWatchGoesOnUntilTheServiceGoesQuiet()
    {
        var series = TestRecordings.Series(TestRecordings.CpuLoad).Take(12).Select((sample, at) => at == 9 ? new Snapshot([]) : sample).ToList();
        _rig.Sensors = () => new RecordedFeed(series, pace: _rig.Folder.Clock);

        var end = await _rig.RunAsync("watch", "/lpc/it8689e/0/fan/0");

        var lines = end.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!["values"]![0]!).ToList();
        Assert.Equal((3, series.Count), (end.Exit, lines.Count));
        Assert.Equal([.. Enumerable.Range(0, series.Count).Select(at => at == 9)], lines.Select(value => value["value"] is null));
        Assert.Equal("reads-nothing", (string)lines[9]["why"]!);
        Assert.NotEmpty(end.Error);
    }

    // Core decides each edit as the window does (AgentEditTests); here, what is written to the file, and that a refusal
    // writes nothing.
    [Fact]
    public async Task AgentEditsWriteTheFileOrLeaveIt()
    {
        // An item added from the service's reading, so the edit reads it as the window does.
        var snapshot = TestRecordings.Read(TestRecordings.Admin);
        var clock = snapshot.Sensors.First(sensor => sensor.Type == "Clock").Id;
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var added = PageEdits.Of(new AddItemEdit(0, clock), snapshot, Texts.English, () => new HashSet<int>(), HostOs.Windows)(new ThermiConfig()).Config;

        Assert.Equal(0, (await _rig.RunAsync("edit", $$"""{"kind":"addItem","overlay":0,"sensor":"{{clock}}"}""")).Exit);
        Assert.Equal(ThermiConfigJson.Write(added), ThermiConfigJson.Write(_rig.Folder.Read()));

        var written = _rig.Folder.Text();
        Assert.Equal(1, (await _rig.RunAsync("edit", TooHigh)).Exit);
        Assert.Equal(written, _rig.Folder.Text());
    }

    // The overlay's own writes, as a drop, go out through its throttle as changes of whatever the file holds then, and an
    // agent's edit is made over the file as it is then: neither loses the other's, and the overlay shows the agent's.
    [Fact]
    public async Task AgentEditsKeepOthersChanges()
    {
        var folder = _rig.Folder;
        await using var overlay = await folder.LoadedAsync(new ThermiConfig());
        using var watcher = overlay.Watch(folder.Log)!;
        for (var round = 0; round < 10; round++)
        {
            var dropped = new Position(10 * round, 20);
            overlay.Edit(config => OverlayEdits.Drop(config, 0, dropped).Config);
            var agent = _rig.RunAsync("edit", $$"""{"kind":"threshold","item":"cpu.temperature","warning":{{60 + round}},"critical":95}""");
            var sync = overlay.SyncAsync();
            await folder.StepWhileAsync(sync);
            await sync;
            Assert.Equal(0, (await agent).Exit);
            var after = overlay.SyncAsync();
            await folder.StepWhileAsync(after);
            await after;

            var written = folder.Read().Overlays[0];
            Assert.Equal((dropped, 60.0 + round), (written.Position!, written.Items[0].Threshold!.Warning!.Value));
        }

        var before = ThermiConfigJson.Write(folder.Read());
        Assert.Equal(0, (await _rig.RunAsync("edit", """{"kind":"item","item":"cpu.load","field":"name","value":"Agent's"}""")).Exit);
        // The change is in the log, and the settings as they were stay beside them, so a person can see it and take it back.
        Assert.Contains(folder.Log.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("Agent's", StringComparison.Ordinal));
        // An edit that changes nothing keeps the copy of the last one that did.
        Assert.Equal(0, (await _rig.RunAsync("edit", """{"kind":"item","item":"cpu.load","field":"name","value":"Agent's"}""")).Exit);
        Assert.Equal(before, await File.ReadAllTextAsync(Path.ChangeExtension(folder.File, ".before-agent.json"), TestContext.Current.CancellationToken));
        var shown = false;
        for (var waited = TimeSpan.Zero; waited <= TimeSpan.FromSeconds(1) && !shown; waited += Settings.Interval)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), TimeProvider.System, TestContext.Current.CancellationToken);
            folder.Clock.Advance(Settings.Interval);
            shown = overlay.Config.Overlays[0].Items.Any(item => item.Name == "Agent's");
        }

        Assert.True(shown, "The overlay did not show the agent's edit within a second.");
    }

    [Fact]
    public async Task ABrokenFileRefusesAgentEdits()
    {
        const string Broken = "{ \"version\": 3, \"overlays\": [ ";
        _rig.Folder.Write(Broken);

        var end = await _rig.RunAsync("edit", """{"kind":"threshold","item":"cpu.temperature","warning":70,"critical":90}""");

        Assert.Equal(4, end.Exit);
        Assert.NotEmpty(end.Error);
        Assert.Equal(Broken, _rig.Folder.Text());

        // With the sensors alone, no settings window offers to restore the file, so the fix says otherwise.
        var full = (await _rig.RunAsync("status")).Json["problems"]!.AsArray().Single(each => (string?)each!["code"] == "settings-broken")!;
        _rig.SensorsOnly = true;
        var alone = (await _rig.RunAsync("status")).Json["problems"]!.AsArray().Single(each => (string?)each!["code"] == "settings-broken")!;
        _rig.SensorsOnly = false;
        Assert.NotEqual((string?)full["fix"], (string?)alone["fix"]);

        // A file whose lock another thermi process holds through every try is the same: nothing written, and 4.
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var written = _rig.Folder.Text();
        using (LockHolder.Holding(_rig.Folder.LockPath))
        {
            Assert.Equal(4, (await _rig.RunAsync("edit", """{"kind":"threshold","item":"cpu.temperature","warning":70}""")).Exit);
        }

        Assert.Equal(written, _rig.Folder.Text());
    }

    private static string WithoutTime(string answer)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(answer)!.AsObject();
        json.Remove("at");
        return json.ToJsonString();
    }
}
