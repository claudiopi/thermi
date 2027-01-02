using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using Thermi.App.SettingsFile;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// What an agent finds and changes as the settings window does (<c>docs/specs/003-agents/spec.md</c>): the sensors and the
/// settings, the saved looks, the monitors and a point on them, the CPU fan's finder and the start at sign-in.
/// </summary>
public sealed class AgentSettingsTests : IDisposable
{
    private readonly AgentRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private string Looks => ConfigStore.StylesFolder(_rig.Folder.File);

    [Fact]
    public async Task SensorsAndConfigAnswerAsTheWindow()
    {
        // With no file yet, the settings are those thermi starts with, which the first edit writes.
        var defaults = (await _rig.RunAsync("config")).Json["settings"];
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(ThermiConfigJson.Write(ThermiConfig.New)), defaults));

        var snapshot = TestRecordings.Read(TestRecordings.Admin);
        var config = OverlayEdits.Add(new ThermiConfig()).Config;
        _rig.Folder.Write(ThermiConfigJson.Write(config));

        var sensors = (await _rig.RunAsync("sensors", "--search", "cpu", "--type", "Temperature")).Json;
        var expected = AgentViews.Sensors(snapshot, config, "cpu", [SensorKind.Temperature]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(AgentJson.Write(expected)), sensors));
        Assert.NotEmpty(expected.Devices);
        Assert.All(expected.Devices.SelectMany(device => device.Sensors), sensor => Assert.Equal(SensorKind.Temperature, sensor.Type));

        var settings = (await _rig.RunAsync("config")).Json["settings"]!;
        Assert.Equal(2, settings["overlays"]!.AsArray().Count);
        Assert.Equal(
            config.Overlays.SelectMany(overlay => overlay.Items).Select(item => item.Id),
            settings["overlays"]!.AsArray().SelectMany(overlay => overlay!["items"]!.AsArray()).Select(item => (string)item!["id"]!));
    }

    [Fact]
    public async Task AgentLooksAreTheWindowsLooks()
    {
        var saved = new SavedStyles(Looks);
        var config = OverlayEdits.Add(new ThermiConfig()).Config;
        config = StyleEdits.Restyle(config, 1, style => style with { Gap = 3 }).Config;
        _rig.Folder.Write(ThermiConfigJson.Write(config));
        Assert.Null(saved.Save(new StyleConfig(Gap: 12), "Calm"));
        Assert.Null(saved.Save(new StyleConfig(Gap: 10, Units: false), "Loud"));

        var looks = await _rig.RunAsync("looks");
        Assert.Equal((0, ""), (looks.Exit, looks.Error));
        Assert.Equal(["Calm", "Loud"], looks.Json["looks"]!.AsArray().Select(name => (string)name!));
        // A name that starts with @ is a name, never a file of arguments to read.
        Assert.Equal(0, (await _rig.RunAsync("look", "save", "@Mine", "--overlay", "1")).Exit);
        Assert.Equal(3, saved.Named("@Mine")!.Gap);

        Assert.Equal(0, (await _rig.RunAsync("look", "wear", "Calm")).Exit);
        config = StyleEdits.Wear(config, overlay: null, saved.Named("Calm")!).Config;
        Assert.Equal(ThermiConfigJson.Write(config), ThermiConfigJson.Write(_rig.Folder.Read()));

        using (Unrenamable(Path.Combine(Looks, "Calm" + StyleFile.Extension)))
        {
            Assert.Equal(4, (await _rig.RunAsync("look", "rename", "Calm", "Quiet")).Exit);
        }

        Assert.Equal(["@Mine", "Calm", "Loud"], saved.List().Select(style => style.Name));

        // A rename the settings cannot follow, the file read-only, gives the look its old name back, as it was written.
        using (Unwritable(_rig.Folder.File))
        {
            Assert.Equal(4, (await _rig.RunAsync("look", "rename", "calm", "Quiet")).Exit);
        }

        Assert.Equal(["@Mine", "Calm", "Loud"], saved.List().Select(style => style.Name));

        var taken = await _rig.RunAsync("look", "rename", "Calm", "Loud");
        Assert.Equal((1, Texts.Key(Refusal.StyleNameTaken)), (taken.Exit, (string)taken.Json["refusal"]!));

        var exported = (string)(await _rig.RunAsync("look", "export", "Loud")).Json["file"]!;
        Assert.Equal(StyleFile.Write(saved.Named("Loud")!), exported);
        Assert.Equal(0, (await _rig.RunAsync("look", "delete", "Loud")).Exit);
        Assert.Null(saved.Named("Loud"));

        Assert.Equal(0, (await _rig.RunAsync("look", "import", exported, "--overlay", "0")).Exit);
        config = StyleEdits.Import(config, 0, exported).Config;
        Assert.Equal(ThermiConfigJson.Write(config), ThermiConfigJson.Write(_rig.Folder.Read()));
        var broken = await _rig.RunAsync("look", "import", "{ not a look");
        Assert.Equal((1, Texts.Key(StyleEdits.Import(config, 0, "{ not a look").Refused!.Value)), (broken.Exit, (string)broken.Json["refusal"]!));

        // Beside the settings, only what they were before the agent's last change.
        Assert.Equal(["config.before-agent.json", "config.json"], _rig.Folder.Files.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AgentsPlaceOverlaysOnMonitors()
    {
        _rig.Screens =
        [
            new Screen("DISPLAY1", Primary: true, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1032), Scale: 1)
            {
                Taskbar = new PixelRect(0, 1032, 1920, 1080),
            },
            new Screen("DISPLAY2", Primary: false, new PixelRect(1920, 0, 4480, 1440), new PixelRect(1920, 0, 4480, 1440), Scale: 1.5),
        ];
        var config = OverlayEdits.Add(new ThermiConfig()).Config;
        _rig.Folder.Write(ThermiConfigJson.Write(config));

        var listed = await _rig.RunAsync("monitors");
        Assert.Equal((0, ""), (listed.Exit, listed.Error));
        var monitors = listed.Json["monitors"]!.AsArray();
        Assert.Equal(["DISPLAY1", "DISPLAY2"], monitors.Select(monitor => (string)monitor!["id"]!));
        Assert.Equal((2560, true, false), ((int)monitors[1]!["bounds"]!["width"]!, (bool)monitors[0]!["taskbar"]!, (bool)monitors[1]!["taskbar"]!));

        Assert.Equal(0, (await _rig.RunAsync("edit", """{"kind":"place","overlay":1,"x":2400,"y":300}""")).Exit);
        Assert.Equal(ThermiConfigJson.Write(OverlayEdits.Drop(config, 1, new Position(2400, 300)).Config), ThermiConfigJson.Write(_rig.Folder.Read()));
    }

    // An agent's mirror is the window's own field (docs/specs/014-mirror/spec.md): every monitor, one, then off, each written as
    // the window's edit writes it, what a later version added to the mirror kept, and config shows it.
    [Fact]
    public async Task AnAgentMirrorsAnOverlay()
    {
        var config = OverlayEdits.Add(new ThermiConfig()).Config;
        _rig.Folder.Write(ThermiConfigJson.Write(config));
        var written = new List<string>();
        var shown = new List<JsonNode?>();
        foreach (var value in new[] { "{}", """{"monitors":["DISPLAY2"]}""", "null" })
        {
            var edit = await _rig.RunAsync("edit", $$"""{"kind":"overlay","overlay":1,"field":"mirror","value":{{value}}}""");
            Assert.Equal((0, ""), (edit.Exit, edit.Error));
            written.Add(ThermiConfigJson.Write(_rig.Folder.Read()));
            shown.Add((await _rig.RunAsync("config")).Json["settings"]!["overlays"]![1]!["mirror"]?.DeepClone());
        }

        var every = OverlayEdits.SetMirror(config, 1, new MirrorConfig()).Config;
        var one = OverlayEdits.SetMirror(every, 1, new MirrorConfig { Monitors = ["DISPLAY2"] }).Config;
        Assert.Equal([ThermiConfigJson.Write(every), ThermiConfigJson.Write(one), ThermiConfigJson.Write(config)], written);
        Assert.Equal(["{}", """{"monitors":["DISPLAY2"]}""", null], shown.Select(node => node?.ToJsonString()));

        _rig.Folder.Write("""{"version":6,"overlays":[{"mirror":{"later":true}}]}""");
        Assert.Equal(0, (await _rig.RunAsync("edit", """{"kind":"overlay","overlay":0,"field":"mirror","value":{"monitors":["DISPLAY2"]}}""")).Exit);
        var kept = _rig.Folder.Read().Overlays[0].Mirror!;
        Assert.Equal(["DISPLAY2"], kept.Monitors!);
        Assert.True(kept.Unknown!.ContainsKey("later"));
    }

    // The Intel desktop's board fan answers its load; the Ryzen's, its fans held where they were before it, answers nothing.
    [Theory] // Rows: a fan that answers the load, and none that does.
    [InlineData(TestRecordings.IntelCpuLoad, true)]
    [InlineData(TestRecordings.CpuLoad, false)]
    public async Task AgentsFindTheCpuFan(string recording, bool answers)
    {
        var recorded = TestRecordings.Series(recording);
        // Its readings go on after the recording, for the fans to be watched once the load ends.
        var series = answers ? recorded
            :
            [
                .. recorded.Select(snapshot => Held(snapshot, recorded[0])),
                .. Enumerable.Repeat(Held(recorded[^1], recorded[0]), (int)FanFinder.Afterwards.TotalSeconds),
            ];
        _rig.Sensors = () => new RecordedFeed(series, pace: _rig.Folder.Clock);
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var before = _rig.Folder.Text();

        var found = await _rig.RunAsync("find-cpu-fan", "--use");

        Assert.Equal(answers ? 0 : 1, found.Exit);

        // An agent's loop cannot keep the CPU busy: a run so soon after the last loads nothing and says when the next can.
        var resting = await _rig.RunAsync("find-cpu-fan");
        Assert.Equal((1, true, 1), (resting.Exit, (int?)resting.Json["runsAgainIn"] > 0, _rig.Loads.Count));
        _rig.Folder.Clock.Advance(TimeSpan.FromMinutes(2));

        // Nor can two runs at once: one another process runs holds the file, and this one rests.
        var stamp = Path.Combine(Path.GetDirectoryName(_rig.Folder.File)!, "fan-finder-ran.txt");
        using (File.Open(stamp, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var atOnce = await _rig.RunAsync("find-cpu-fan");
            Assert.Equal((1, true, 1), (atOnce.Exit, (int?)atOnce.Json["runsAgainIn"] > 0, _rig.Loads.Count));
        }

        if (answers)
        {
            // A PC whose board reports no fan: the finder cannot start, says why, and loads nothing.
            _rig.Sensors = () => new RecordedFeed([new Snapshot([.. series[0].Sensors.Where(sensor => sensor.Type != nameof(SensorKind.Fan))])]);
            var none = await _rig.RunAsync("find-cpu-fan");
            Assert.Equal((1, false), (none.Exit, none.Json["cannotStart"] is null));
            _rig.Sensors = () => new RecordedFeed(series, pace: _rig.Folder.Clock);
        }

        var (started, ended) = Assert.Single(_rig.Loads);
        Assert.InRange(_rig.Folder.Clock.GetElapsedTime(started, ended!.Value), TimeSpan.Zero, FanFinder.MaxRun);
        if (!answers)
        {
            Assert.NotEqual(nameof(FanFinderOutcome.Found), (string?)found.Json["outcome"], StringComparer.OrdinalIgnoreCase);
            Assert.Equal(before, _rig.Folder.Text());
            return;
        }

        var fan = (string)found.Json["fan"]!;
        // The fan is the CPU fan item's, as the window's Use it makes it.
        var used = ItemEdits.ChangeSensor(new ThermiConfig(), Metrics.CpuFan.Id, series[^1], fan).Config;
        Assert.Equal(ThermiConfigJson.Write(used), ThermiConfigJson.Write(_rig.Folder.Read()));

        // Settings with no CPU fan item to take it: the finder still says which fan it found, and why it was not used.
        var defaults = new ThermiConfig();
        var noFanItem = defaults.Overlays[0] with { Items = [.. defaults.Overlays[0].Items.Where(item => (item.Metric ?? item.Auto) != Metrics.CpuFan.Id)] };
        _rig.Folder.Write(ThermiConfigJson.Write(defaults with { Overlays = [noFanItem] }));
        var unused = await _rig.RunAsync("find-cpu-fan", "--use");
        Assert.Equal(
            (1, fan, false, Texts.Key(Refusal.NotFound)),
            (unused.Exit, (string?)unused.Json["fan"], (bool)unused.Json["used"]!, (string?)unused.Json["refusal"]));

        // The finder is a change as the others are: one called while it runs waits for it.
        _rig.Folder.Clock.Advance(TimeSpan.FromMinutes(2));
        using var commands = new AgentCommands(_rig.Environment, _rig.Folder.Clock);
        var finding = commands.RunAsync(new AgentRequest(AgentVerb.FindCpuFan), TestContext.Current.CancellationToken);
        var redo = commands.RedoAsync(TestContext.Current.CancellationToken);
        for (var step = 0; !redo.IsCompleted && step < 2000; step++)
        {
            _rig.Folder.Clock.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(TimeSpan.FromMilliseconds(2), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        Assert.True(finding.IsCompleted);
        Assert.Equal(AgentExit.Done, (await finding).Exit);
    }

    private static Snapshot Held(Snapshot snapshot, Snapshot before) => snapshot with
    {
        Sensors = [.. snapshot.Sensors.Select(sensor => sensor.Type == nameof(SensorKind.Fan) ? before.Sensors.Single(each => each.Id == sensor.Id) : sensor)],
    };

    [Fact]
    public async Task AgentsSetStartWithWindows()
    {
        var steps = new[] { ("off", false), (null, false), ("on", true), (null, true) };
        foreach (var (said, on) in steps)
        {
            var end = await _rig.RunAsync(said is null ? ["start-with-windows"] : ["start-with-windows", said]);
            Assert.Equal((0, on, on), (end.Exit, (bool)end.Json["on"]!, _rig.Startup.On));
        }

        // The OS refusing the switch, as systemctl with no user manager to reach: a refusal with its reason, the switch as it is.
        _rig.Startup.Refuses = true;
        var unchanged = await _rig.RunAsync("start-with-windows", "off");
        Assert.Equal((1, true, true), (unchanged.Exit, (bool)unchanged.Json["on"]!, unchanged.Error.Contains("ended with 1", StringComparison.Ordinal)));
        _rig.Startup.Refuses = false;

        _rig.SensorsOnly = true;
        var refused = await _rig.RunAsync("start-with-windows", "off");
        Assert.Equal((1, false, true), (refused.Exit, (bool)refused.Json["overlay"]!, _rig.Startup.On));
    }

    // A file the OS will not let anyone rename: held open on Windows, which then refuses a move; on Linux, which moves any
    // file of a folder it may write, whatever the file's own mode, one of a folder that grants no writing.
    private static IDisposable Unrenamable(string file) =>
        OperatingSystem.IsWindows() ? File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read) : Unwritable(file);

    // A file the OS will not let anyone write or replace: read-only on Windows; on Linux, one of a folder that grants no writing.
    internal static IDisposable Unwritable(string file)
    {
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(file, FileAttributes.ReadOnly);
            return new Restored(() => File.SetAttributes(file, FileAttributes.Normal));
        }

        return ReadOnlyFolder(Path.GetDirectoryName(file)!);
    }

    [UnsupportedOSPlatform("windows")]
    private static Restored ReadOnlyFolder(string folder)
    {
        var mode = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return new Restored(() => File.SetUnixFileMode(folder, mode));
    }

    private sealed class Restored(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }
}
