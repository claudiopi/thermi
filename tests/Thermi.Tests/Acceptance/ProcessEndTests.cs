using System.Text.Json;
using System.Text.Json.Nodes;
using Thermi.App.Logging;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Processes;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Agents;
using static Thermi.Tests.Acceptance.Edited;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// What agents may do with the busiest processes (<c>docs/specs/015-processes/spec.md</c>, R11 to R14): <c>thermi-cli top</c>
/// and <c>end</c> over the processes Windows listed a second apart while a <c>cmd</c> ran <c>thermi-cli record-processes</c>,
/// which spun one core, and the person's switch that lets agents end them.
/// </summary>
public sealed class ProcessEndTests
{
    // The recording's spinner, thermi-cli, the cmd that runs it, and the console Windows gave that cmd.
    private const int Spinner = 59772;
    private const int Shell = 55388;
    private const int Console = 51468;

    // By CPU, the default, and by memory with a count and seconds, the programs as the page counts them, each with its
    // processes' ids and starts, the spinner among the first by CPU, each kept from an end with why; from elsewhere or elevated, none
    // may be ended. A count, seconds or sort out of range is a bad argument. The MCP tool answers and refuses as the command.
    // record-processes writes the two listings it read as the tests read them back, any home folder made the system's own
    // account's, on Linux and a Mac alike; a path no file has is refused, saying why.
    [Fact]
    public async Task AnAgentReadsTheBusiestPrograms()
    {
        using var rig = new AgentRig();
        var listed = rig.Listed;

        string[] memory = ["--sort", "memory", "--count", "50", "--seconds", "10"];
        foreach (var (sort, count, args) in new[] { (ProgramSort.Cpu, 10, Array.Empty<string>()), (ProgramSort.Memory, 50, memory) })
        {
            var programs = await TopAsync(rig, args);
            var counted = BusyPrograms.Count(listed.Before, listed.After, listed.Between, HostOs.Windows, sort, count).Programs;

            Assert.Equal(counted.Select(row => (row.Name, Ids(row.Processes.Select(process => process.Id)))), programs.Select(each => (Name(each), Ids(each))));
            Assert.Equal(counted.Select(row => row.Kept is null), programs.Select(each => (bool)each["mayEnd"]!));
            Assert.All(
                programs.Where(each => !(bool)each["mayEnd"]!),
                each => Assert.StartsWith("Refusal.Process", (string)each["refusal"]!, StringComparison.Ordinal));
        }

        var spinner = (await TopAsync(rig)).Take(2).Single(each => Name(each) == "thermi-cli");
        Assert.Equal((false, Texts.Key(Refusal.ProcessProtected)), ((bool)spinner["mayEnd"]!, (string?)spinner["refusal"]));
        Assert.Equal(listed.After.ById()[Spinner].Started, ((DateTimeOffset)spinner["processes"]![0]!["started"]!).UtcTicks);

        foreach (var (remote, raised, administrator, refusal) in new[]
        {
            (true, false, false, Refusal.RemoteReadsOnly), (false, true, false, Refusal.RaisedReadsOnly), (false, false, true, Refusal.RaisedReadsOnly),
        })
        {
            (rig.Remote, rig.Raised, rig.Administrator) = (remote, raised, administrator);
            Assert.All(await TopAsync(rig), each => Assert.Equal((false, Texts.Key(refusal)), ((bool)each["mayEnd"]!, (string?)each["refusal"])));
        }

        foreach (var wrong in new[] { new[] { "--count", "51" }, ["--count", "0"], ["--seconds", "11"], ["--sort", "name"] })
        {
            Assert.Equal(2, (await rig.RunAsync(["top", .. wrong])).Exit);
        }

        (rig.Remote, rig.Administrator) = (false, false);
        var byCommand = (await TopAsync(rig, memory)).Select(each => (Name(each), Ids(each)));
        await McpSession.RunAsync(rig, async session =>
        {
            var (_, top) = await session.CallAsync("top", new() { ["sort"] = "memory", ["count"] = 50, ["seconds"] = 10 });
            var byTool = McpSession.Answer(top)["programs"]!.AsArray().Select(each => each!.AsObject()).Select(each => (Name(each), Ids(each)));
            Assert.Equal(byCommand, byTool);
            foreach (var (name, value) in new (string, object)[] { ("sort", "name"), ("count", 51), ("count", 0), ("seconds", 11) })
            {
                Assert.True((await session.CallAsync("top", new() { [name] = value })).Error);
            }
        });

        rig.Listed = Homed(TestFiles.Processes(HostOs.Linux), "/home/ana");
        var made = await rig.RunAsync("record-processes", "linux.json");
        var file = Path.Combine(rig.Here, "linux.json");
        var written = RecordedProcesses.Read(await System.IO.File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));
        var linux = Homed(TestFiles.Processes(HostOs.Linux), "/root");
        Assert.Equal((0, HostOs.Linux, linux.After.Processors), (made.Exit, written.Os, written.After.Processors));
        Assert.Equal(linux.Before.Processes.Concat(linux.After.Processes), written.Before.Processes.Concat(written.After.Processes));
        var mac = RecordedProcesses.Read(Homed(TestFiles.Processes(HostOs.MacOS), "/System/Volumes/Data/Users/ana").Write());
        Assert.Equal(Homed(TestFiles.Processes(HostOs.MacOS), "/var/root").After.Processes, mac.After.Processes);
        var empty = await rig.RunAsync("record-processes", "");
        Assert.Equal(1, empty.Exit);
        Assert.NotEmpty(empty.Error);
    }

    // Each end refused, in R12's order, each before what comes after it: while the person has not let agents end processes,
    // while agents only read, from elsewhere and elevated, as an administrator whose rights need no raising too, then a
    // program the OS needs, another user's, a shell's many rows, a console on its own, a name of the person's and another
    // user's, a program not running, ends nothing and says why; let, the spinner's shell ends with its console, never the
    // spinner, thermi's own, and the agents' log says each, the end among the last changes, and one that reached none says what it left.
    // A console whose app is gone ends. The MCP tool takes a program or a process. An agent turns the switch off, never on,
    // by an edit or an undo.
    [Fact]
    public async Task AnAgentEndsAProgramOnlyWhenThePersonLetsIt()
    {
        using var rig = new AgentRig();
        var log = Path.Combine(Path.GetDirectoryName(rig.Folder.File)!, "thermi-agents.log");
        var on = new ThermiConfig { AgentsEnd = true };
        var listed = rig.Listed;
        string[] shell = ["--pid", $"{Shell}"];
        (ThermiConfig Settings, bool Remote, bool Raised, string[] Named, Refusal Refusal)[] refused =
        [
            (new ThermiConfig(), false, false, shell, Refusal.AgentsMayNotEnd),
            (new ThermiConfig { Agents = AgentAccess.Read }, false, false, shell, Refusal.AgentsReadOnly),
            (new ThermiConfig { Agents = AgentAccess.Read }, true, true, shell, Refusal.RemoteReadsOnly),
            (new ThermiConfig(), false, true, shell, Refusal.RaisedReadsOnly),
            (on, false, false, ["CSRSS"], Refusal.ProcessProtected),
            (on, false, false, ["svchost"], Refusal.ProcessAmbiguous),
            (on, false, false, ["MsMpEng"], Refusal.ProcessNotYours),
            (on, false, false, ["pwsh"], Refusal.ProcessAmbiguous),
            (on, false, false, ["--pid", "4"], Refusal.ProcessProtected),
            (on, false, false, ["--pid", $"{Console}"], Refusal.ProcessProtected),
            (on, false, false, ["notepad"], Refusal.ProcessNotFound),
        ];

        JsonObject ended;
        using (var logs = ThermiLog.Create(log, rig.Folder.Clock, trace: false))
        {
            rig.Log = logs.CreateLogger("Thermi.Cli");
            foreach (var (settings, remote, raised, named, refusal) in refused)
            {
                rig.Folder.Write(ThermiConfigJson.Write(settings));
                (rig.Remote, rig.Raised) = (remote, raised);
                var end = await rig.RunAsync(["end", .. named]);
                Assert.Equal((1, Texts.Key(refusal), false), (end.Exit, (string?)end.Json["refusal"], (bool)end.Json["done"]!));
            }

            rig.Folder.Write(ThermiConfigJson.Write(on));
            (rig.Remote, rig.Raised, rig.Administrator) = (false, false, true);
            Assert.Equal(Texts.Key(Refusal.RaisedReadsOnly), (string?)(await rig.RunAsync(["end", .. shell])).Json["refusal"]);
            rig.Listed = TestFiles.Processes(HostOs.Linux);
            (rig.Raised, rig.Administrator) = (false, false);
            Assert.Equal(Texts.Key(Refusal.ProcessProtected), (string?)(await rig.RunAsync("end", "kthreadd")).Json["refusal"]);
            (rig.Listed, rig.ProcessId) = (listed, Spinner);
            var asking = (await rig.RunAsync(["end", .. shell])).Json;
            Assert.Equal((true, 1), ((bool)asking["done"]!, (int)asking["left"]!));
            Assert.Empty(rig.Ended);
            rig.ProcessId = 0;
            ended = (await rig.RunAsync(["end", .. shell])).Json;
        }

        rig.Log = null;
        Assert.Equal((true, 0), ((bool)ended["done"]!, (int)ended["left"]!));
        Assert.Equal(Ids([Console, Shell]), Ids(rig.Ended.Order()));
        Assert.Equal(Shell, rig.Ended[^1]);
        Assert.All(ended["processes"]!.AsArray(), each => Assert.Equal("ended", (string?)each!["outcome"]));
        var lines = AgentsLog.Lines(log);
        Assert.Equal(refused.Length + 2, lines.Count(line => line.Contains("An agent's end of", StringComparison.Ordinal)));
        Assert.Equal(2, lines.Count(line => line.Contains("Ending ", StringComparison.Ordinal)));
        Assert.Equal(
            [$"cmd ({Shell}), 0 of 1 processes ended", $"cmd ({Shell}), 2 of 2 processes ended"],
            AgentActivity.Changes(lines).Where(change => change.Did == AgentDid.End).Select(change => change.What).Order(StringComparer.Ordinal));

        await McpSession.RunAsync(rig, async session =>
        {
            Assert.True((await session.CallAsync("end", new() { ["program"] = "cmd", ["pid"] = Shell })).Error);
            Assert.True((await session.CallAsync("end")).Error);
            var (error, notFound) = await session.CallAsync("end", new() { ["program"] = "notepad" });
            var answer = McpSession.Answer(notFound[notFound.IndexOf('{', StringComparison.Ordinal)..]);
            Assert.Equal((true, Texts.Key(Refusal.ProcessNotFound)), (error, (string?)answer["refusal"]));
        });

        // A console whose app is gone is its row alone, which ends as the page ends it.
        static ProcessListing Orphaned(ProcessListing listing)
        {
            return listing with { Processes = [.. listing.Processes.Where(each => each.Id is not (Shell or Spinner))] };
        }

        rig.Ended.Clear();
        rig.Listed = listed with { Before = Orphaned(listed.Before), After = Orphaned(listed.After) };
        var console = (await rig.RunAsync("end", "--pid", $"{Console}")).Json;
        Assert.Equal((true, Ids([Console])), ((bool)console["done"]!, Ids(rig.Ended)));
        rig.Listed = listed;

        await AgentsTurnItOffNeverOnAsync(rig);
    }

    // Turned on and off by the person, each one step that undo takes back whole; and a file with agentsEnd read and written
    // back with it, as a version that does not know it keeps it.
    [Fact]
    public void TheAgentsEndSwitchIsOneStepAndAnEarlierVersionKeepsIt()
    {
        var snapshot = TestRecordings.Read(TestRecordings.Admin);
        EditResult Page(ThermiConfig config, string value)
        {
            var edit = new ThermiFieldEdit("agentsEnd", JsonDocument.Parse(value).RootElement);
            return PageEdits.Of(edit, snapshot, Texts.English, () => new HashSet<int>(), HostOs.Windows)(config);
        }

        var history = new UndoHistory();
        var start = new ThermiConfig();
        var on = Done(history, start, config => Page(config, "true"));
        var off = Done(history, on, config => Page(config, "false"));
        var steps = new List<(ChangedField?, string)>();
        for (var config = off; history.UndoName is { } name;)
        {
            config = history.Undo(config)!.Config;
            steps.Add((name.Field, File(config)));
        }

        Assert.Equal((true, false), (on.AgentsEnd, off.AgentsEnd));
        Assert.Equal([(ChangedField.AgentsEnd, File(on)), (ChangedField.AgentsEnd, File(start))], steps);
        var file = """{"version":6,"agentsEnd":true,"overlays":[{"size":1}]}""";
        Assert.True((bool)JsonNode.Parse(File(ThermiConfigJson.Read(file).Config))!["agentsEnd"]!);
    }

    // In one session, as an MCP server keeps one: turning it on is refused, off is made, and undoing that is refused.
    private static async Task AgentsTurnItOffNeverOnAsync(AgentRig rig)
    {
        using var commands = new AgentCommands(rig.Environment, rig.Folder.Clock);
        async Task<AgentReply> StepAsync(Func<Task<AgentReply>> step)
        {
            var run = step();
            await rig.Folder.StepWhileAsync(run);
            return await run;
        }

        Task<AgentReply> Edit(bool value)
        {
            var edit = $$"""{"kind":"thermi","field":"agentsEnd","value":{{(value ? "true" : "false")}}}""";
            return commands.RunAsync(new AgentRequest(AgentVerb.Edit) { Text = edit }, TestContext.Current.CancellationToken);
        }

        rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var onRefused = await StepAsync(() => Edit(true));
        rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig { AgentsEnd = true }));
        var off = await StepAsync(() => Edit(false));
        var undone = await StepAsync(() => commands.UndoAsync(TestContext.Current.CancellationToken));

        var refusal = Texts.Key(Refusal.AgentsEndOnlyByPerson);
        Assert.Equal((AgentExit.Refused, refusal), (onRefused.Exit, (string?)JsonNode.Parse(onRefused.Json!)!["refusal"]));
        Assert.Equal(AgentExit.Done, off.Exit);
        Assert.Equal((AgentExit.Refused, refusal), (undone.Exit, (string?)JsonNode.Parse(undone.Json!)!["refusal"]));
        Assert.False(ThermiConfigJson.Read(rig.Folder.Text()).Config.AgentsEnd);
    }

    // The recording with its last process's program moved into a home folder.
    private static RecordedProcesses Homed(RecordedProcesses recorded, string home)
    {
        var moved = recorded.After.Processes[^1].Id;
        ProcessListing Move(ProcessListing listing)
        {
            var processes = listing.Processes.Select(process => process.Id == moved ? process with { Path = $"{home}/bin/{process.Name}" } : process);
            return listing with { Processes = [.. processes] };
        }

        return recorded with { Before = Move(recorded.Before), After = Move(recorded.After) };
    }

    private static async Task<List<JsonObject>> TopAsync(AgentRig rig, params string[] args)
    {
        var end = await rig.RunAsync(["top", .. args]);
        Assert.Equal((0, ""), (end.Exit, end.Error));
        return [.. end.Json["programs"]!.AsArray().Select(each => each!.AsObject())];
    }

    private static string Name(JsonObject program) => (string)program["name"]!;

    private static string Ids(JsonObject program) => Ids(program["processes"]!.AsArray().Select(each => (int)each!["id"]!));

    private static string Ids(IEnumerable<int> ids) => string.Join(' ', ids.Order());
}
