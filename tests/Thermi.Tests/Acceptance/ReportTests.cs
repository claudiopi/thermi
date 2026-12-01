using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Thermi.Cli.Reports;
using Thermi.Core.Bridge;
using Thermi.Core.Privacy;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.Tests.Agents;
using Thermi.Tests.Contract;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// <c>thermi-cli report</c> (<c>docs/specs/010-crash-reports/spec.md</c>, R14 to R21 and R24): one zip of what a bug needs,
/// from recorded event logs, logs of the test's own and a recorded service, naming no PC, person or network.
/// </summary>
public sealed partial class ReportTests : IDisposable
{
    private readonly AgentRig _rig = new();

    public void Dispose() => _rig.Dispose();

    [Fact]
    public async Task TheReportGathersWhatABugNeeds()
    {
        // The PC's sensors with the address Windows gives it, which says where the PC is.
        var located = SystemSensors.With(TestRecordings.Read(TestRecordings.Admin), new SystemFacts(TimeSpan.FromHours(3), 0x0700000A, null));
        _rig.Sensors = () => new RecordedFeed([located]);
        _rig.Events = Recorded("events.xml");
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        Log(_rig.UserLogs, "thermi.log", "2026-11-22 15:30:40.000 +00:00 81.000123 4242 INF Thermi.Overlay: started\n");
        _rig.PcLogs = Log(Path.Combine(_rig.Here, "..", "pc-logs"), "thermi-sensors.log", "a line\n");
        Log(_rig.PcLogs, "thermi-elevated.log", "a line\n");

        // The service holds its log as Serilog does, sharing reads; another program may hold one no reader shares.
        AgentEnd served;
        await using (new FileStream(Path.Combine(_rig.PcLogs, "thermi-sensors.log"), FileMode.Open, FileAccess.Write, FileShare.Read))
        await using (new FileStream(Path.Combine(_rig.PcLogs, "thermi-elevated.log"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            served = await _rig.RunAsync("report");
        }

        Assert.Equal(0, served.Exit);
        var answer = Checked(served);
        var zip = Zip(answer);
        Assert.Equal(Path.GetFullPath(_rig.Here), Path.GetDirectoryName((string)answer["path"]!));
        Assert.Equal(
            ["events.log", "logs/pc/thermi-sensors.log", "logs/user/thermi.log", "report.json", "settings.json", "snapshot.json", "status.json"],
            zip.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["logs/pc/thermi-elevated.log"], Parts(answer));
        Assert.Equal(new FileInfo((string)answer["path"]!).Length, (long)answer["bytes"]!);
        if (!OperatingSystem.IsWindows())
        {
            // Only its person reads the zip, which holds their logs, where the folder lets others read.
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode((string)answer["path"]!));
        }

        // Only thermi's events of the week: the service's warning, and Windows' crash events of thermi.exe and thermi-cli.exe.
        var events = zip["events.log"].Split('\n').Where(line => line.Length > 0 && !line.StartsWith(' ')).ToList();
        Assert.Equal(4, events.Count);
        Assert.DoesNotContain("Thermi.Windows.Tests.exe", zip["events.log"], StringComparison.Ordinal);
        Assert.DoesNotContain("LiveKernelEvent", zip["events.log"], StringComparison.Ordinal);
        var snapshot = SnapshotJson.Read(zip["snapshot.json"])!;
        Assert.DoesNotContain(snapshot.Sensors, sensor => SensorMap.KindOf(sensor) == SensorKind.Address);
        Assert.Equal(located.Sensors.Count - 1, snapshot.Sensors.Count);

        // With the sensors stopped, the settings broken and the event log refused, as to a network logon, the rest is
        // gathered, and status's answer says why.
        _rig.Sensors = () => new RecordedFeed([], ServiceState.Stopped);
        _rig.Folder.Write("""{ "overlays": [""");
        _rig.EventsRefused = true;
        var stopped = await _rig.RunAsync("report", "--out", "stopped.zip");
        Assert.Equal(0, stopped.Exit);
        var held = Zip(Checked(stopped));
        Assert.DoesNotContain("snapshot.json", held.Keys);
        Assert.Equal(["events.log", "snapshot.json"], Parts(Checked(stopped)).Order(StringComparer.Ordinal));
        Assert.Equal(_rig.Folder.Text(), held["settings.json"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse((await _rig.RunAsync("status")).Out), JsonNode.Parse(held["status.json"])));

        // A file at --out is never written over.
        var before = await File.ReadAllBytesAsync(Path.Combine(_rig.Here, "stopped.zip"), TestContext.Current.CancellationToken);
        var again = await _rig.RunAsync("report", "--out", "stopped.zip");
        Assert.Equal((1, ""), (again.Exit, again.Out));
        Assert.Equal(before, await File.ReadAllBytesAsync(Path.Combine(_rig.Here, "stopped.zip"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AReportIsRefusedOnlyToARaisedCaller()
    {
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig { Agents = AgentAccess.Read }));
        _rig.Raised = true;
        var raised = await _rig.RunAsync("report");
        Assert.Equal((1, false), (raised.Exit, (bool)raised.Json["done"]!));
        Assert.Empty(Directory.EnumerateFiles(_rig.Here));

        _rig.Raised = false;
        _rig.Remote = true;
        var remote = await _rig.RunAsync("report");
        Assert.Equal(0, remote.Exit);
        Assert.True(File.Exists((string)Checked(remote)["path"]!));
    }

    [Fact]
    public async Task AReportNamesNoPcUserOrNetwork()
    {
        var settings = new ThermiConfig { PingHost = "game.example.net" };
        var snapped = settings.Overlays[0] with { Snap = new SnapConfig(SnapSpot.TopLeft, "GSM-5B7F-0001A2B3") };
        _rig.Folder.Write(ThermiConfigJson.Write(settings with { Overlays = [snapped] }));
        var user = "C:" + @"\Users\rowan";
        _rig.Personal = new PersonalFacts
        {
            Pc = "ORCHARD-7",
            Hosts = ["orchard-7.corp.example.com", "corp.example.com"],
            User = "rowan",
            Folders = [user, "C:" + @"\Users\ROWAN~1"],
            WiFi = ["Blue Heron"],
        };
        Directory.CreateDirectory(_rig.UserLogs);
        File.Copy(Recording("personal.log"), Path.Combine(_rig.UserLogs, "personal-rowan.log"));

        // A file's name in the zip is a text too.
        var scrubbed = Zip(Checked(await _rig.RunAsync("report", "--out", "scrubbed.zip")));
        var expected = await File.ReadAllTextAsync(Recording("personal.scrubbed.log"), TestContext.Current.CancellationToken);
        Assert.Equal(expected, scrubbed["logs/user/personal-[user-1].log"]);

        // The same ping host and monitor are the same placeholders in the settings as in the log.
        Assert.Contains("\"[ping-host-1]\"", scrubbed["settings.json"], StringComparison.Ordinal);
        Assert.Contains("\"[monitor-1]\"", scrubbed["settings.json"], StringComparison.Ordinal);
        Assert.Empty(scrubbed.Values.SelectMany(PersonalData.Found));

        var kept = Checked(await _rig.RunAsync("report", "--out", "kept.zip", "--keep-names"));
        Assert.True((bool)kept["namesKept"]!);
        Assert.Equal(await File.ReadAllTextAsync(Recording("personal.log"), TestContext.Current.CancellationToken), Zip(kept)["logs/user/personal-rowan.log"]);
    }

    [Fact]
    public async Task TheServicesDumpsAreCopiedByAnAdministrator()
    {
        _rig.Os = HostOs.Windows;
        _rig.Events = [];
        _rig.PcLogs = Log(Path.Combine(_rig.Here, "..", "programdata", "logs"), "thermi-sensors.log", "a line\n");
        Log(Path.Combine(_rig.Here, "..", "programdata", "dumps"), "thermi-sensors.exe.4120.dmp", "MDMP");

        // Three logs of 8 MB each, the oldest first, which no 20 MB holds together.
        var line = "2026-11-22 15:30:40.000 +00:00 81.000123 4242 INF Thermi.Sensors.Reading: 48 sensors read in 12 ms\n";
        var logs = Enumerable.Range(0, 3).Select(day =>
        {
            var log = Log(_rig.UserLogs, $"thermi-202611{18 + day}.log", string.Concat(Enumerable.Repeat(line, 8 * 1024 * 1024 / line.Length)));
            File.SetLastWriteTimeUtc(Path.Combine(log, $"thermi-202611{18 + day}.log"), new DateTime(2026, 11, 18 + day, 12, 0, 0, DateTimeKind.Utc));
            return $"logs/user/thermi-202611{18 + day}.log";
        }).ToList();

        // A folder named with a typographic quote, which PowerShell takes as a single quote too.
        var quoted = Directory.CreateDirectory(Path.Combine(_rig.Here, "o’brien")).FullName;
        var asked = await _rig.RunAsync("report", "--out", Path.Combine(quoted, "dumps.zip"), "--dumps");
        var dumps = Checked(asked);
        var without = Checked(await _rig.RunAsync("report", "--out", Path.Combine(quoted, "without.zip")));
        Assert.True(JsonNode.DeepEquals(dumps["holds"], without["holds"]));
        Assert.True(JsonNode.DeepEquals(dumps["missing"], without["missing"]));
        Assert.Equal(Unstamped((string?)dumps["copyDumps"]), Unstamped((string?)without["copyDumps"]));

        var holds = dumps["holds"]!.AsArray().Select(name => (string)name!).ToList();
        Assert.DoesNotContain(holds, name => name.StartsWith("dumps/", StringComparison.Ordinal));
        Assert.Equal([logs[2], logs[1]], holds.Where(logs.Contains));
        Assert.Contains(logs[0], Parts(dumps));
        Assert.InRange(new FileInfo((string)dumps["path"]!).Length, 1, ReportZip.Budget);

        // Into a folder beside the zip that the command makes, from the service's dumps and every folder of them set aside,
        // each folder's own dumps alone, as a user may plant a link in one set aside; and on stderr as it is, to paste.
        var copy = (string)dumps["copyDumps"]!;
        var to = Path.Combine(quoted.Replace("’", "’’", StringComparison.Ordinal), "thermi-dumps-");
        Assert.StartsWith($"$to = New-Item -ItemType Directory -Path '{to}", copy, StringComparison.Ordinal);
        Assert.Contains("-Directory -Attributes !ReparsePoint", copy, StringComparison.Ordinal);
        Assert.Contains("-File -Filter *.dmp -Attributes !ReparsePoint", copy, StringComparison.Ordinal);
        Assert.DoesNotContain("-Recurse", copy, StringComparison.Ordinal);
        Assert.Contains(copy, asked.Error, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateDirectories(quoted));
    }

    [Fact]
    public async Task TheMcpServerOffersTheReport()
    {
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var paths = new List<string>();
        await McpSession.RunAsync(_rig, async session =>
        {
            var tool = (await session.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Single(each => each.Name == "report");
            Assert.Empty(tool.ProtocolTool.InputSchema.TryGetProperty("properties", out var arguments) ? arguments.EnumerateObject() : default);

            for (var call = 0; call < 4; call++)
            {
                var (error, said) = await session.CallAsync("report");
                Assert.False(error, said);
                var answer = McpSession.Answer(said);
                Assert.False((bool)answer["namesKept"]!);
                Assert.Null((string?)answer["dumpsHold"]);
                paths.Add((string)answer["path"]!);
            }
        });

        var folder = Path.Combine(_rig.UserLogs, "reports");
        Assert.All(paths, path => Assert.Equal(Path.GetFullPath(folder), Path.GetDirectoryName(path)));
        Assert.Equal(paths.Skip(1).Order(StringComparer.Ordinal), Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal));
    }

    private static string Recording(string name) => TestRecordings.Path(Path.Combine("Reports", name));

    // Each event of a recording, as the event log's reader gives one.
    private static List<string> Recorded(string name) =>
        [.. XDocument.Load(Recording(name)).Root!.Elements().Select(each => each.ToString(SaveOptions.DisableFormatting))];

    private static string Log(string folder, string name, string text)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, name), text);
        return Path.GetFullPath(folder);
    }

    // The answer, which its schema must take.
    private static JsonObject Checked(AgentEnd end)
    {
        Assert.True(end.Exit == 0, end.Error);
        var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(TestFiles.Root, "docs", "agents", "schema", "report.schema.json")))!;
        Assert.Empty(SchemaCheck.Findings(schema, JsonNode.Parse(end.Out), "report"));
        return end.Json;
    }

    // A command without the time its folder is named for, which moves on between two reports.
    private static string? Unstamped(string? command) => command is null ? null : Stamp().Replace(command, "");

    [GeneratedRegex(@"\d{8}-\d{6}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Stamp();

    private static List<string> Parts(JsonObject answer) => [.. answer["missing"]!.AsArray().Select(gap => (string)gap!["part"]!)];

    // Each text of the report's zip, by its name in it.
    private static Dictionary<string, string> Zip(JsonObject answer)
    {
        using var zip = ZipFile.OpenRead((string)answer["path"]!);
        return zip.Entries.ToDictionary(entry => entry.FullName, entry =>
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        });
    }
}
