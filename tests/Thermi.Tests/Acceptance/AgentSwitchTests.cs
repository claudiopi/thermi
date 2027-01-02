using System.Globalization;
using System.Text.Json.Nodes;
using Thermi.App.Logging;
using Thermi.App.SettingsFile;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The person's say over what agents do (<c>docs/specs/003-agents/spec.md</c>, R30 to R32): a switch that lets them only
/// read, which no agent turns back on, and the window's AI agents section, which says how to connect one and what they did.
/// </summary>
public sealed class AgentSwitchTests : IDisposable
{
    private const string Rename = """{"kind":"item","item":"cpu.load","field":"name","value":"Load"}""";

    private static readonly Texts Spanish = Texts.Of("es");

    private readonly AgentRig _rig = new();

    public void Dispose() => _rig.Dispose();

    // Every command that would write something, the settings, a look's file, the start at sign-in or the finder's load, is
    // refused before it does while agents only read, or run in a logon made from elsewhere, as SSH's, and so are an MCP
    // session's edit and undo, an elevated one's too, which still reads; an agent may stop agents changing anything, never
    // let them. A file that cannot be read says nothing of what the person lets them do, so every
    // change is refused there too, as for a broken file, and a look's file stays. A file missing while an editor saves it
    // is waited out, so its switch holds for a change that writes no settings as well.
    [Theory] // Rows: each an operand of Writes' || or a refusal's own source, which Stryker cannot judge
    [InlineData(AgentAccess.Read, Refusal.AgentsReadOnly, "edit", Rename)]
    [InlineData(AgentAccess.Read, Refusal.AgentsReadOnly, "look", "save", "Mine", "--overlay", "0")]
    [InlineData(AgentAccess.Read, Refusal.AgentsReadOnly, "look", "wear", "Calm")]
    [InlineData(AgentAccess.Read, Refusal.AgentsReadOnly, "find-cpu-fan")]
    [InlineData(AgentAccess.Read, Refusal.AgentsReadOnly, "saving", "start-with-windows", "on")]
    [InlineData(AgentAccess.Read, Refusal.AgentsReadOnly, "mcp")]
    [InlineData(AgentAccess.Change, Refusal.RemoteReadsOnly, "edit", Rename)]
    [InlineData(AgentAccess.Change, Refusal.RaisedReadsOnly, "mcp")]
    [InlineData(AgentAccess.Read, Refusal.SettingsBroken, "look", "delete", "Calm")]
    [InlineData(AgentAccess.Change, Refusal.AgentsOnlyByPerson, "edit", """{"kind":"thermi","field":"agents","value":"change"}""")]
    [InlineData(AgentAccess.Change, null, "edit", """{"kind":"thermi","field":"agents","value":"read"}""")]
    public async Task AgentsOnlyReadWhenThePersonSaysSo(AgentAccess access, Refusal? refusal, params string[] args)
    {
        var looks = new SavedStyles(ConfigStore.StylesFolder(_rig.Folder.File));
        Assert.Null(looks.Save(new StyleConfig(Gap: 12), "Calm"));
        var broken = refusal == Refusal.SettingsBroken;
        var before = broken ? """{ "version": 6, "agents": "read", """ : ThermiConfigJson.Write(new ThermiConfig { Agents = access });
        var saving = args is ["saving", ..];
        var command = saving ? args[1..] : args;
        using var editor = Written(before, saving);
        _rig.Remote = refusal == Refusal.RemoteReadsOnly;
        _rig.Raised = refusal == Refusal.RaisedReadsOnly;

        if (command is ["mcp"])
        {
            await RefusedOverMcpAsync(refusal!.Value);
        }
        else if (broken)
        {
            var end = await _rig.RunAsync(command);

            Assert.Equal((4, ""), (end.Exit, end.Out));
            Assert.NotEmpty(end.Error);
        }
        else
        {
            var end = await _rig.RunAsync(command);

            Assert.Equal(refusal is null ? 0 : 1, end.Exit);
            Assert.Equal(refusal is { } key ? Texts.Key(key) : null, (string?)end.Json["refusal"]);
            Assert.Equal(refusal is { } said ? Texts.English.All[Texts.Key(said)] : "", end.Error.Trim());
            Assert.Equal(refusal is null ? AgentAccess.Read : access, ThermiConfigJson.Read(_rig.Folder.Text()).Config.Agents);
        }

        Assert.Equal(refusal is not null, before == _rig.Folder.Text());
        Assert.Equal((false, 0, 1), (_rig.Startup.On, _rig.Loads.Count, looks.List().Count));
        Assert.Equal(broken ? 4 : 0, (await _rig.RunAsync("config")).Exit);
    }

    // The file as a person left it, or as an editor saves it: missing a moment, then written.
    private ITimer? Written(string text, bool saving)
    {
        if (saving)
        {
            return _rig.Folder.Clock.CreateTimer(_ => _rig.Folder.Write(text), null, TimeSpan.FromMilliseconds(200), Timeout.InfiniteTimeSpan);
        }

        _rig.Folder.Write(text);
        return null;
    }

    // The settings window's section on a log thermi-cli wrote: six edits, one refused, and an undo, each said in the window's
    // language as its Undo button says it; thermi-cli by its name where its folder is on the PATH, else by its full path,
    // which a client takes quoted for its space.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task TheWindowSaysHowToConnectAndWhatAgentsDid(bool onPath, bool acted)
    {
        var folder = Path.Combine(Path.GetDirectoryName(_rig.Folder.File)!, "Program Files", "thermi");
        var log = Path.Combine(Path.GetDirectoryName(_rig.Folder.File)!, "thermi-agents.log");
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        string[] edits = [.. Enumerable.Range(1, 6).Select(each => Rename.Replace("\"Load\"", $"\"Load {each}\"", StringComparison.Ordinal))];
        if (acted)
        {
            await ActAsync(log, edits);
        }

        string[] path = onPath ? [Path.GetTempPath(), folder + Path.DirectorySeparatorChar] : [Path.GetTempPath()];
        var command = AgentSetup.Command(Path.Combine(folder, "thermi-cli.exe"), path);
        var view = AgentActivity.View(
            command,
            AgentActivity.Changes(AgentsLog.Lines(log)),
            new ValueFormat(Spanish, CultureInfo.InvariantCulture),
            TimeZoneInfo.Utc);

        var named = onPath ? "thermi-cli" : Path.Combine(folder, "thermi-cli.exe");
        Assert.Equal($"claude mcp add thermi -- {(onPath ? named : $"\"{named}\"")} mcp", view.Command);
        Assert.Equal(named, (string?)JsonNode.Parse(view.File)!["mcpServers"]!["thermi"]!["command"]);
        Assert.Equal("mcp", (string?)JsonNode.Parse(view.File)!["mcpServers"]!["thermi"]!["args"]![0]);
        Assert.Equal(
            acted ? [Spanish.Of(AgentDid.Undo), .. Enumerable.Repeat(Spanish.Of(AgentDid.Edit), 4)] : [],
            view.Changes.Select(change => change.Did));
        Assert.Equal(acted ? [Renamed(6), .. Enumerable.Range(3, 4).Reverse().Select(Renamed)] : [], view.Changes.Select(change => change.What));
        Assert.All(view.Changes, change => Assert.NotEmpty(change.When));
    }

    // The rename to "Load <n>", from the name the one before it gave.
    private static string Renamed(int edit) =>
        Spanish.Format(CultureInfo.InvariantCulture, UndoText.Change, Spanish.Of(ChangedField.ItemName), $"Load {edit - 1}", $"Load {edit}");

    private Task RefusedOverMcpAsync(Refusal refusal) => McpSession.RunAsync(_rig, async session =>
    {
        foreach (var (tool, arguments) in new (string, Dictionary<string, object?>)[] { ("edit", new() { ["edit"] = McpSession.Json(Rename) }), ("undo", []) })
        {
            var (error, why) = await session.CallAsync(tool, arguments);
            Assert.True(error);
            Assert.Contains(Texts.Key(refusal), why, StringComparison.Ordinal);
        }

        Assert.False((await session.CallAsync("config")).Error);
    });

    // An edit of each kind of value, a choice, a reading's number, a count, a switch and the name of an item that had none, by
    // its metric or its sensor, says in the window's language what it changed, as the Undo button names that step, and a
    // switch says where it went, but for hiding an overlay, which is the button's act.
    [Theory] // Rows: each a kind of value the log keeps and the window words.
    [InlineData("""{"kind":"thermi","field":"history","value":"off"}""", false)]
    [InlineData("""{"kind":"threshold","item":"cpu.temperature","warning":80}""", false)]
    [InlineData("""{"kind":"item","item":"cpu.temperature","field":"smooth","value":3}""", false)]
    [InlineData("""{"kind":"item","item":"cpu.temperature","field":"notify","value":true}""", true)]
    [InlineData("""{"kind":"overlay","overlay":0,"field":"hidden","value":true}""", false)]
    [InlineData(Rename, false)]
    [InlineData("""{"kind":"item","item":"fan","field":"name","value":"Fan"}""", false)]
    public async Task AnAgentsEditSaysWhatItChangedInTheWindowsLanguage(string edit, bool turnedOn)
    {
        var log = Path.Combine(Path.GetDirectoryName(_rig.Folder.File)!, "thermi-agents.log");
        var known = TestRecordings.Read(TestRecordings.Admin);
        var settings = new ThermiConfig();
        var fan = new ItemConfig { Id = "fan", Sensor = known.Sensors.First(sensor => sensor.Type == nameof(SensorKind.Fan)).Id };
        _rig.Folder.Write(ThermiConfigJson.Write(settings with { Overlays = [settings.Overlays[0] with { Items = [.. settings.Overlays[0].Items, fan] }] }));
        StepName? step;
        using (var logs = ThermiLog.Create(log, _rig.Folder.Clock, trace: false))
        {
            _rig.Log = logs.CreateLogger("Thermi.Cli");
            using var commands = new AgentCommands(_rig.Environment, _rig.Folder.Clock);
            var run = commands.RunAsync(new AgentRequest(AgentVerb.Edit) { Text = edit }, TestContext.Current.CancellationToken);
            await _rig.Folder.StepWhileAsync(run);
            Assert.Equal(AgentExit.Done, (await run).Exit);
            step = commands.History.UndoName;
        }

        _rig.Log = null;
        var format = new ValueFormat(Spanish, CultureInfo.InvariantCulture) { Known = known };
        var view = AgentActivity.View("", AgentActivity.Changes(AgentsLog.Lines(log)), format, TimeZoneInfo.Utc);

        Assert.NotNull(step);
        var said = turnedOn
            ? Spanish.Format(CultureInfo.InvariantCulture, UndoText.Change, Spanish.Of(step.Field), Spanish.Of(UndoText.Off), Spanish.Of(UndoText.On))
            : StepTexts.Of(step, format);
        Assert.Equal(said, Assert.Single(view.Changes).What);
    }

    // A line the window cannot word says what it logged: a change of another kind, as a look's name, or one the file's reader
    // edited past reading; an edit an earlier thermi-cli logged without its step says no more than its kind.
    [Theory] // Rows: words that are no edit, an edit cut short, and one logged before its step was.
    [InlineData("Dark", "Dark")]
    [InlineData("""{"step":{"field":"Size",""", """{"step":{"field":"Size",""")]
    [InlineData("""{"kind":"thermi","field":"history","value":"off"}""", "")]
    public void ALineTheWindowCannotWordSaysWhatItLogged(string logged, string said)
    {
        var log = Path.Combine(Path.GetDirectoryName(_rig.Folder.File)!, "thermi-agents.log");
        using (var logs = ThermiLog.Create(log, _rig.Folder.Clock, trace: false))
        {
            var cli = logs.CreateLogger("Thermi.Cli");
            AgentRun.Changed(cli, AgentDid.Edit, logged);
        }

        var format = new ValueFormat(Spanish, CultureInfo.InvariantCulture);
        var view = AgentActivity.View("", AgentActivity.Changes(AgentsLog.Lines(log)), format, TimeZoneInfo.Utc);
        Assert.Equal(said, Assert.Single(view.Changes).What);
    }

    // Each command as its own process would write it to the agents' log, then a session's undo of the last.
    private async Task ActAsync(string log, string[] edits)
    {
        using (var logs = ThermiLog.Create(log, _rig.Folder.Clock, trace: false))
        {
            _rig.Log = logs.CreateLogger("Thermi.Cli");
            foreach (var edit in edits[..^1])
            {
                Assert.Equal(0, (await _rig.RunAsync("edit", edit)).Exit);
            }

            Assert.Equal(1, (await _rig.RunAsync("edit", """{"kind":"threshold","item":"cpu.temperature","warning":95,"critical":90}""")).Exit);
            using var commands = new AgentCommands(_rig.Environment, _rig.Folder.Clock);
            foreach (var step in new Func<Task<AgentReply>>[]
            {
                () => commands.RunAsync(new AgentRequest(AgentVerb.Edit) { Text = edits[^1] }, TestContext.Current.CancellationToken),
                () => commands.UndoAsync(TestContext.Current.CancellationToken),
            })
            {
                var run = step();
                await _rig.Folder.StepWhileAsync(run);
                Assert.Equal(AgentExit.Done, (await run).Exit);
            }
        }

        _rig.Log = null;
    }
}
