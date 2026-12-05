using System.Globalization;
using System.Text.Json.Nodes;
using Thermi.Core;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.MacOS.Tests.Desktop;
using Thermi.Tests.Contract;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// AI agents and other programs on the Mac (<c>docs/specs/008-macos/spec.md</c>, R2, R22 and R23): <c>thermi-cli</c>
/// from each shell and over SSH, its MCP server, the SDK, and a settings file that crosses from Windows and Linux and back.
/// </summary>
public sealed partial class AgentTests
{
    // Each command of spec 003 a shell runs to its end, what it ends with when the service serves and no overlay runs, and
    // whether it writes: an edit and a look change the file as no overlay holds it, but over SSH, where they are refused.
    // watch, mcp, start-with-windows and find-cpu-fan are checked below.
    private static readonly (string Args, string? Schema, int Exit, bool Writes)[] Commands =
    [
        ("status --schema 1", "status", 0, false),
        ("read --schema 1", "read", 0, false),
        ("sensors --schema 1", "sensors", 0, false),
        ("config", null, 0, false),
        ("monitors", null, 0, false),
        ("looks", null, 0, false),
        ("look save mine --overlay 0", null, 0, true),
        ($"edit '{Resize}'", null, 0, true),
        ($"history {Metrics.CpuTemperature.Id} --last 3h --step 1h", "history", 0, false),
        ($"history {Metrics.CpuTemperature.Id} {Metrics.CpuLoad.Id} --last 400d", "history", 0, false),
        ("read no.such.metric", null, 2, false),
    ];

    public enum Cli
    {
        Zsh,
        Bash,
        OverSsh,
        OverlayRunning,
    }

    public enum MacHotkey
    {
        CommandOption,
        OptionLetter,
        CommandQ,
        ControlUp,
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Cli.Zsh)]
    [InlineData(Cli.Bash)]
    [InlineData(Cli.OverSsh)]
    [InlineData(Cli.OverlayRunning)]
    public async Task TheCliAnswersOnMacOS(Cli row)
    {
        var cancel = TestContext.Current.CancellationToken;
        if (row == Cli.OverlayRunning)
        {
            await FromTheOverlayAsync(cancel);
            return;
        }

        // A shell, and ssh, start whatever they are told, so only a session made for tests runs them. thermi is registered,
        // as the cask does, with Open at login off, and the service a recording's in place of launchd's.
        await using var session = OwnSession.OnScreen();
        Assert.Equal(0, (await session.RunAsync(Built.Thermi, ["register", "--open-at-login", "off"], cancel: cancel)).Exit);
        await Launchd.StopServiceAsync(session, cancel);
        await SensorFeed.ServeAsync(session, SensorFeed.MacMini, cancel);
        File.CreateSymbolicLink(Path.Combine(Directory.CreateDirectory(Links(session)).FullName, "thermi-cli"), Built.Program("thermi-cli"));
        await WriteHistoryAsync(session, cancel);

        // Each command by the name thermi-cli has on the PATH, a link into the build as the cask's in Homebrew's bin is one
        // into the app; over SSH, in a login of the person's, which macOS gives no window server. The test's user stays
        // signed in at the screen all the while, so a Mac with no one at it, whose graphical session is none, never runs here.
        foreach (var (args, schema, exit, writes) in Commands)
        {
            var refused = writes && row == Cli.OverSsh;
            var said = await RunAsync(session, row, $"thermi-cli {args}; echo \"ended $?\"", cancel);
            var lines = said.Out.TrimEnd().Split('\n');
            Assert.Equal($"ended {(refused ? 1 : exit)}", lines[^1]);
            var json = string.Join('\n', lines[..^1]);
            var document = json.Length == 0 ? null : JsonNode.Parse(json);
            Assert.Equal(exit == 0, document is not null);
            Assert.Empty(schema is null ? [] : SchemaCheck.Findings(AgentSchemas.Current[schema], document));
            Assert.True(!refused || RemoteRefusal(json), said.Out);
        }

        var monitors = JsonNode.Parse((await RunAsync(session, row, "thermi-cli monitors", cancel)).Out)!;
        Assert.Equal("overlay-not-running", NotMeasured(monitors));
        Assert.Equal(("running", false), await session.SdkStatusAsync(cancel));
        await ReadsTheHistoryAsync(session, row, cancel);
        await WatchesAsync(session, row, cancel);
        await ServesMcpAsync(session, row, cancel);
        await (row == Cli.OverSsh ? OnlyReadsAsync(session, cancel) : WritesAsync(session, row, cancel));
    }

    // At the Mac, the changes go to the agents' log where a Mac keeps it, and the writes that touch no settings land.
    private static async Task WritesAsync(OwnSession session, Cli row, CancellationToken cancel)
    {
        var log = Path.Combine(session.Home, "Library", "Logs", "thermi", "thermi-agents.log");
        Assert.True(File.Exists(log), "The agents' changes went to no log where a Mac keeps them.");
        await StartsAtLoginAsync(session, row, cancel);
        await ReachesThePerformanceCoresAsync(session, row, cancel);
    }

    [Fact(Timeout = Bound.Test)]
    public async Task AFileLosesNothingOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = OwnSession.AtTheMac();
        await SensorFeed.ServeAsync(session, SensorFeed.MacMini, cancel);
        var settings = Path.Combine(session.Home, "Library", "Application Support", "thermi", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        var frames = AgentStatus.Said(AgentProblem.FramesNotRead, os: HostOs.MacOS);

        // A file Windows wrote, with hotkeys, tray icons and what only Windows does, and one Linux wrote, each with FPS and frame
        // time items, which macOS does not read, and a field of a later thermi's: an agent's edit writes them back with
        // nothing lost.
        foreach (var name in new[] { "v6.json", "linux.json" })
        {
            var file = JsonNode.Parse(await File.ReadAllTextAsync(Built.Config(name), cancel))!;
            file.AsObject().Remove("agents");
            file["later"] = new JsonObject { ["kept"] = true };
            var items = file["overlays"]![0]!["items"]!.AsArray();
            items.Add(new JsonObject { ["id"] = Metrics.Fps.Id, ["metric"] = Metrics.Fps.Id });
            items.Add(new JsonObject { ["id"] = Metrics.FrameTime.Id, ["metric"] = Metrics.FrameTime.Id });
            await File.WriteAllTextAsync(settings, file.ToJsonString(), cancel);

            var edited = await session.RunAsync("thermi-cli", ["edit", """{"kind":"overlay","overlay":0,"field":"size","value":1.75}"""], cancel: cancel);
            var written = JsonNode.Parse(await File.ReadAllTextAsync(settings, cancel))!;
            var status = JsonNode.Parse((await session.RunAsync("thermi-cli", ["status", "--schema", "1"], cancel: cancel)).Out)!;
            var fps = JsonNode.Parse((await session.RunAsync("thermi-cli", ["read", $"item:{Metrics.Fps.Id}"], cancel: cancel)).Out)!;

            Assert.Equal(0, edited.Exit);
            var expected = file.DeepClone();
            expected["overlays"]![0]!["size"] = 1.75;
            Assert.True(JsonNode.DeepEquals(expected, written), $"The file lost or changed what it held:\n{written}");
            Assert.Null(ThermiConfigJson.Read(written.ToJsonString()).Problem);
            var problem = Assert.Single(status["problems"]!.AsArray(), problem => (string?)problem!["code"] == "frames-not-read")!;
            Assert.Equal(frames.Cause, (string?)problem["cause"]);
            Assert.Equal("frames-unread", (string?)Assert.Single(fps["values"]!.AsArray())!["why"]);
        }

        await TakesNoRoomAsync(await File.ReadAllTextAsync(settings, cancel), cancel);
    }

    // The FPS and frame time items take no room: thermi preview paints the file the Mac wrote the same with them and without
    // them, which only thermi's painter tells.
    private static async Task TakesNoRoomAsync(string written, CancellationToken cancel)
    {
        await using var mac = await TestMac.StartAsync(null, cancel);
        Directory.CreateDirectory(Path.GetDirectoryName(mac.SettingsFile)!);
        await File.WriteAllTextAsync(mac.SettingsFile, written, cancel);
        var with = await mac.PreviewAsync(1, cancel, SensorFeed.Snapshots(SensorFeed.MacMini));
        var without = await mac.ReadSettingsAsync(cancel);
        var overlays = without.Overlays.Select(overlay => overlay with { Items = [.. overlay.Items.Where(item => !OverlayLayout.ReadsFrames(item))] });
        await mac.WriteSettingsAsync(without with { Overlays = [.. overlays] }, cancel);
        Assert.Equal(0, (await mac.PreviewAsync(1, cancel, SensorFeed.Snapshots(SensorFeed.MacMini))).Differing(with));
    }

    // Each as the file writes it, ⌘ as Win so it crosses from Windows and Linux: ⌘⌥F9 types nothing and macOS keeps nothing on
    // it; ⌥ with a letter types a character, ⌘Q quits the app in front, and ⌃↑ is Mission Control's.
    [Theory(Timeout = Bound.Test)]
    [InlineData(MacHotkey.CommandOption, "Win+Alt+F9")]
    [InlineData(MacHotkey.OptionLetter, "Alt+K")]
    [InlineData(MacHotkey.CommandQ, "Win+Q")]
    [InlineData(MacHotkey.ControlUp, "Ctrl+Up")]
    public async Task HotkeysFollowTheMacsRules(MacHotkey row, string combination)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = OwnSession.AtTheMac();
        var edit = new JsonObject { ["kind"] = "thermi", ["field"] = "hotkeys.toggle", ["value"] = combination };

        var edited = await session.RunAsync("thermi-cli", ["edit", edit.ToJsonString()], cancel: cancel);
        var config = JsonNode.Parse((await session.RunAsync("thermi-cli", ["config"], cancel: cancel)).Out)!;

        // Taken, it is the toggle's; refused, the edit ends with 1 and the reason's key, and the file keeps no toggle.
        var taken = row == MacHotkey.CommandOption;
        Assert.Equal(taken ? 0 : 1, edited.Exit);
        var refusal = taken ? null : (string?)JsonNode.Parse(edited.Out)!["refusal"];
        Assert.True(taken || refusal?.StartsWith($"{nameof(HotkeyRefusal)}.", StringComparison.Ordinal) == true, edited.Out);
        Assert.Equal(taken ? combination : null, (string?)config["settings"]?["hotkeys"]?["toggle"]);
    }

    // A command line in zsh or bash on the Mac, or in the person's login over SSH, which finds thermi-cli by its link first
    // and reads the session's socket as the shell's own would; the login takes the session's home and temporary folder,
    // where an edit and a look write, never the person's, and where .NET is, which the build's programs need and a login's
    // environment does not say.
    private static (string Program, string[] Args) Command(OwnSession session, Cli row, string line) => row switch
    {
        Cli.OverSsh => (
            "ssh",
            [
                "-o", "BatchMode=yes", "localhost",
                $"export HOME='{session.Home}' TMPDIR='{session.Temporary}' LANG=en_US.UTF-8 THERMI_SENSORS_SOCKET='{session.Socket}' "
                    + (session.Variables.TryGetValue("DOTNET_ROOT", out var dotnet) ? $"DOTNET_ROOT='{dotnet}' " : "")
                    + $"PATH='{Links(session)}':$PATH; {line}",
            ]),
        Cli.Bash => ("/bin/bash", ["-c", $"PATH='{Links(session)}':$PATH; {line}"]),
        Cli.Zsh or Cli.OverlayRunning => ("/bin/zsh", ["-c", $"PATH='{Links(session)}':$PATH; {line}"]),
        _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown shell."),
    };

    // The session's folder of links on the PATH, as Homebrew's bin.
    private static string Links(OwnSession session) => Path.Combine(session.Home, "bin");

    private static Task<Ran> RunAsync(OwnSession session, Cli row, string line, CancellationToken cancel)
    {
        var (program, args) = Command(session, row, line);
        return session.RunAsync(program, args, cancel: cancel);
    }

    // watch prints read's document a line a second, each valid, until its input closes, and then ends with 0.
    private static async Task WatchesAsync(OwnSession session, Cli row, CancellationToken cancel)
    {
        var (program, args) = Command(session, row, "thermi-cli watch; echo \"ended $?\"");
        var watch = session.Start(program, args);
        for (var line = 0; line < 2; line++)
        {
            Assert.Empty(SchemaCheck.Findings(AgentSchemas.Current["read"], JsonNode.Parse((await watch.Out.ReadLineAsync(cancel))!)));
        }

        var ended = await watch.ToEndAsync(cancel);
        Assert.Equal("ended 0", ended.Out.TrimEnd().Split('\n')[^1]);
    }

    // The MCP server answers its tools over the shell's own stdio, a JSON-RPC message a line: status as the command's
    // document, once the client said who it is.
    private static async Task ServesMcpAsync(OwnSession session, Cli row, CancellationToken cancel)
    {
        var (program, args) = Command(session, row, "thermi-cli mcp");
        var mcp = session.Start(program, args);
        await HelloAsync(mcp, cancel);
        var status = await CallAsync(mcp, 2, "status", new JsonObject(), cancel);

        Assert.NotEqual(true, (bool?)status["isError"]);
        Assert.Empty(SchemaCheck.Findings(AgentSchemas.Current["status"], JsonNode.Parse((string)status["content"]![0]!["text"]!)));
        Assert.Equal(0, (await mcp.ToEndAsync(cancel)).Exit);
    }

    // The client says who it is, as each must before it calls a tool.
    private static async Task HelloAsync(SessionProcess mcp, CancellationToken cancel)
    {
        var hello = new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "thermi-tests", ["version"] = "1" },
        };
        await SendAsync(mcp, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "initialize", ["params"] = hello });
        await AnswerAsync(mcp, 1, cancel);
        await SendAsync(mcp, new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
    }

    private static async Task<JsonNode> CallAsync(SessionProcess mcp, int id, string tool, JsonObject arguments, CancellationToken cancel)
    {
        var call = new JsonObject { ["name"] = tool, ["arguments"] = arguments };
        await SendAsync(mcp, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "tools/call", ["params"] = call });
        return await AnswerAsync(mcp, id, cancel);
    }

    private static async Task SendAsync(SessionProcess mcp, JsonObject message)
    {
        await mcp.Input.WriteLineAsync(message.ToJsonString());
        await mcp.Input.FlushAsync();
    }

    // The result of request <paramref name="id"/>, past whatever the server notifies before it.
    private static async Task<JsonNode> AnswerAsync(SessionProcess mcp, int id, CancellationToken cancel)
    {
        while (await mcp.Out.ReadLineAsync(cancel) is { } line)
        {
            if (JsonNode.Parse(line) is { } message && (int?)message["id"] == id)
            {
                return message["result"] ?? throw new InvalidOperationException($"The MCP server refused request {id}: {line}");
            }
        }

        throw new InvalidOperationException($"The MCP server ended before it answered request {id}.");
    }

    // start-with-windows keeps its name on the Mac and sets Open at login, the overlay's agent's start at login, without
    // starting the overlay, for the program the link on the PATH leads to. Where the person's desktop holds no agent of the
    // overlay's, which launchd shows alike after a login where the person turned thermi off under Allow in the Background,
    // after a bootout, and after a register whose load launchd refused, it reads off and refuses on, writing nothing.
    private static async Task StartsAtLoginAsync(OwnSession session, Cli row, CancellationToken cancel)
    {
        var agent = Path.Combine(session.Home, "Library", "LaunchAgents", $"{Launchd.OverlayLabel}.plist");
        var (gui, _) = await session.DomainsAsync(cancel);
        foreach (var on in new[] { true, false })
        {
            Assert.Equal(0, (await RunAsync(session, row, $"thermi-cli start-with-windows {(on ? "on" : "off")}", cancel)).Exit);
            var plist = await PackageTests.PlistAsync(session, agent, cancel);
            Assert.Equal((on, Built.Program("thermi")), ((bool?)plist["RunAtLoad"] == true, (string?)plist["ProgramArguments"]![0]));
            Assert.Equal(on, (bool)JsonNode.Parse((await RunAsync(session, row, "thermi-cli start-with-windows", cancel)).Out)!["on"]!);
            Assert.DoesNotContain("pid = ", await Launchd.PrintAsync(session, gui, Launchd.OverlayLabel, cancel) ?? "", StringComparison.Ordinal);
        }

        // Taken out of launchd while on; then written off and never loaded, as a register whose load launchd refused leaves it.
        Assert.Equal(0, (await RunAsync(session, row, "thermi-cli start-with-windows on", cancel)).Exit);
        await session.RunAsync("launchctl", ["bootout", $"{gui}/{Launchd.OverlayLabel}"], cancel: cancel);
        var read = await RunAsync(session, row, "thermi-cli start-with-windows", cancel);
        var refused = await RunAsync(session, row, "thermi-cli start-with-windows on", cancel);
        var off = await RunAsync(session, row, "thermi-cli start-with-windows off", cancel);
        var unloaded = await RunAsync(session, row, "thermi-cli start-with-windows on", cancel);
        Assert.False((bool)JsonNode.Parse(read.Out)!["on"]!);
        Assert.Equal((1, 0, 1), (refused.Exit, off.Exit, unloaded.Exit));
        Assert.False((bool?)(await PackageTests.PlistAsync(session, agent, cancel))["RunAtLoad"]);
    }

    // find-cpu-fan's load takes more of the CPU than the efficiency cores alone give, where macOS keeps a background thread:
    // the load's process, which the command starts, busy for more cores than there are of them, as ps says its CPU time
    // over three seconds of its run; a Mac of one kind of core, as a virtual machine, has none of them.
    private static async Task ReachesThePerformanceCoresAsync(OwnSession session, Cli row, CancellationToken cancel)
    {
        const int Seconds = 3;
        var line = "sysctl -n hw.perflevel1.logicalcpu 2>/dev/null | grep . || echo 0;thermi-cli find-cpu-fan >/dev/null 2>&1 & f=$!; "
            + "for i in $(seq 400); do p=$(pgrep -P $f | head -n 1); [ -n \"$p\" ] && break; sleep 0.1; done; "
            + $"sleep 1; ps -o time= -p $p; sleep {Seconds}; ps -o time= -p $p; kill $f $p; wait $f";
        var said = (await RunAsync(session, row, line, cancel)).Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var efficiency = int.Parse(said[0], CultureInfo.InvariantCulture);
        var busy = (CpuTime(said[2]) - CpuTime(said[1])).TotalSeconds / Seconds;
        Assert.True(busy > Math.Max(efficiency, 1), $"find-cpu-fan's load kept {busy:0.0} cores busy, where the Mac has {efficiency} efficiency cores.");
    }

    // A process's CPU time as ps writes it, minutes and seconds to the hundredth, as 1:02.50.
    private static TimeSpan CpuTime(string said) =>
        said.Split(':') is [var minutes, var seconds]
            ? TimeSpan.FromMinutes(int.Parse(minutes, CultureInfo.InvariantCulture)) + TimeSpan.FromSeconds(double.Parse(seconds, CultureInfo.InvariantCulture))
            : throw new FormatException($"ps wrote no CPU time: {said}");

    // The monitors as the running overlay places its overlays in their visible frames, at the main monitor's scale, which is
    // Retina on the test Mac; and none once it ended as a crash ends it, leaving what it wrote with the pid of no thermi.
    private static async Task FromTheOverlayAsync(CancellationToken cancel)
    {
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0];
        await mac.WriteSettingsAsync(ThermiConfig.New, cancel);
        var thermi = await mac.ShowThermiAsync([], cancel);

        var status = JsonNode.Parse((await mac.Session.RunAsync("thermi-cli", ["status", "--schema", "1"], cancel: cancel)).Out)!;
        var monitors = JsonNode.Parse((await mac.Session.RunAsync("thermi-cli", ["monitors"], cancel: cancel)).Out)!;
        await BesideItsSettingsAsync(mac, cancel);
        thermi.Kill();
        await thermi.WaitForExitAsync(cancel);
        var ended = JsonNode.Parse((await mac.Session.RunAsync("thermi-cli", ["monitors"], cancel: cancel)).Out)!;

        Assert.True((bool)status["overlay"]!);
        Assert.Null(monitors["problem"]);
        var monitor = monitors["monitors"]!.AsArray()[0]!;
        Assert.Equal(
            (main.Visible.Width, main.Visible.Height, main.Scale),
            ((int)monitor["workArea"]!["width"]!, (int)monitor["workArea"]!["height"]!, (double)monitor["scale"]!));
        Assert.Equal("overlay-not-running", NotMeasured(ended));
    }

    // A build tried with a profile of its own, its settings where APPDATA says, runs beside the installed one, as one overlay
    // runs per settings; its thermi-cli reads its monitors, and the installed one's thermi-cli still the installed one's.
    private static async Task BesideItsSettingsAsync(TestMac mac, CancellationToken cancel)
    {
        var folder = Path.Combine(mac.Session.Temporary, "profile");
        var profile = new Dictionary<string, string>(StringComparer.Ordinal) { ["APPDATA"] = folder, ["LOCALAPPDATA"] = folder };
        Directory.CreateDirectory(Path.Combine(folder, "thermi"));
        await File.WriteAllTextAsync(Path.Combine(folder, "thermi", "config.json"), ThermiConfigJson.Write(ThermiConfig.New), cancel);
        var tried = mac.Session.Start(Built.Thermi, ["--trace"], profile);
        await Traced.FirstAsync(tried.Error, Traced.Shown, cancel);

        Assert.True(File.Exists(Path.Combine(folder, "thermi", "overlay.json")), "The tried build wrote its monitors elsewhere than beside its settings.");
        Assert.Null(JsonNode.Parse((await mac.Session.RunAsync("thermi-cli", ["monitors"], profile, cancel)).Out)!["problem"]);
        tried.Kill();
        await tried.WaitForExitAsync(cancel);
        Assert.Null(JsonNode.Parse((await mac.Session.RunAsync("thermi-cli", ["monitors"], cancel: cancel)).Out)!["problem"]);
    }

    // The problem monitors answers with no monitor, which only a running overlay measures.
    private static string? NotMeasured(JsonNode monitors)
    {
        Assert.Empty(monitors["monitors"]!.AsArray());
        return (string?)monitors["problem"]?["code"];
    }
}
