using System.IO.Compression;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;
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
        // As the event log's reader gives them, and one cut short.
        _rig.Events = [.. Recorded("events.xml"), "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System>"];
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        Log(_rig.UserLogs, "thermi.log", "2026-11-22 15:30:40.000 +00:00 81.000123 4242 INF Thermi.Overlay: started\n");
        _rig.PcLogs = Log(Path.Combine(_rig.Here, "..", "pc-logs"), "thermi-sensors.log", "a line\n");
        Log(_rig.PcLogs, "thermi-elevated.log", "a line\n");

        // A link among the logs leads to a file of anyone's, which no report takes: where the OS lets the test make one,
        // as Linux does and Windows does an administrator.
        try
        {
            var secret = Path.Combine(Log(Path.Combine(_rig.Here, "..", "elsewhere"), "secret.txt", "a line\n"), "secret.txt");
            File.CreateSymbolicLink(Path.Combine(_rig.PcLogs, "linked.log"), secret);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Windows lets only an administrator, or a PC in developer mode, make one.
        }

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
        // Only its person reads the zip, which holds their logs, where the folder lets others read.
        if (OperatingSystem.IsWindows())
        {
            var rules = new FileInfo((string)answer["path"]!).GetAccessControl();
            Assert.True(rules.AreAccessRulesProtected);
            var only = (FileSystemAccessRule)Assert.Single(rules.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))!;
            Assert.Equal(WindowsIdentity.GetCurrent().User, only.IdentityReference);
        }
        else
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode((string)answer["path"]!));
        }

        // Only thermi's events of the week: the service's critical, warning and verbose ones, and Windows' crash events of
        // thermi.exe and thermi-cli.exe; none short of a time.
        var events = zip["events.log"].Split('\n').Where(line => line.Length > 0 && !line.StartsWith(' ')).ToList();
        Assert.Equal(6, events.Count);
        Assert.DoesNotContain("Thermi.Windows.Tests.exe", zip["events.log"], StringComparison.Ordinal);
        Assert.DoesNotContain("LiveKernelEvent", zip["events.log"], StringComparison.Ordinal);
        var snapshot = SnapshotJson.Read(zip["snapshot.json"])!;
        Assert.DoesNotContain(snapshot.Sensors, sensor => SensorMap.KindOf(sensor) == SensorKind.Address);
        Assert.Equal(located.Sensors.Count - 1, snapshot.Sensors.Count);

        // With the sensors stopped, the settings broken, the event log refused, as to a network logon, and the PC's log
        // folder one another user could change, the rest is gathered, and status's answer says why.
        _rig.Sensors = () => new RecordedFeed([], ServiceState.Stopped);
        _rig.Folder.Write("""{ "overlays": [""");
        _rig.EventsRefused = true;
        _rig.PcLogsUnread = "Another user could change it.";
        var stopped = await _rig.RunAsync("report", "--out", "stopped.zip");
        Assert.Equal(0, stopped.Exit);
        var held = Zip(Checked(stopped));
        Assert.DoesNotContain("snapshot.json", held.Keys);
        Assert.DoesNotContain(held.Keys, name => name.StartsWith("logs/pc/", StringComparison.Ordinal));
        Assert.Equal(["events.log", "logs/pc", "snapshot.json"], Parts(Checked(stopped)).Order(StringComparer.Ordinal));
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
        await McpSession.RunAsync(_rig, async session => Assert.True((await session.CallAsync("report")).Error));
        Assert.False(Directory.Exists(Path.Combine(_rig.UserLogs, "reports")));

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
        // thermi's own four-part version, as Windows' crash events give it, stays, though an address's form matches it.
        var runs = $"thermi {typeof(ReportZip).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()!.Version} runs\n";
        var log = await File.ReadAllTextAsync(Recording("personal.log"), TestContext.Current.CancellationToken);
        Directory.CreateDirectory(_rig.UserLogs);
        _rig.PcLogs = user + @"\AppData\Local\thermi\logs";
        await File.WriteAllTextAsync(Path.Combine(_rig.UserLogs, "personal-rowan.log"), log + runs, TestContext.Current.CancellationToken);

        // A file's name in the zip is a text too.
        var scrubbed = Zip(Checked(await _rig.RunAsync("report", "--out", "scrubbed.zip")));
        var expected = await File.ReadAllTextAsync(Recording("personal.scrubbed.log"), TestContext.Current.CancellationToken);
        Assert.Equal(expected + runs, scrubbed["logs/user/personal-[user-1].log"]);

        // The same ping host and monitor are the same placeholders in the settings as in the log.
        Assert.Contains("\"[ping-host-1]\"", scrubbed["settings.json"], StringComparison.Ordinal);
        Assert.Contains("\"[monitor-1]\"", scrubbed["settings.json"], StringComparison.Ordinal);
        Assert.Empty(scrubbed.Values.SelectMany(PersonalData.Found));

        // The report's own summary is shared too: where a part it could not take was, in the person's folder, is named so.
        var gaps = JsonNode.Parse(scrubbed["report.json"])!["missing"]!.AsArray().Select(gap => (string)gap!["where"]!);
        Assert.Contains(@"[folder-1]\AppData\Local\thermi\logs", gaps);

        var kept = Checked(await _rig.RunAsync("report", "--out", "kept.zip", "--keep-names"));
        Assert.True((bool)kept["namesKept"]!);
        Assert.Equal(log + runs, Zip(kept)["logs/user/personal-rowan.log"]);
    }

    [Fact]
    public async Task TheServicesDumpsAreCopiedByAnAdministrator()
    {
        _rig.Os = HostOs.Windows;
        _rig.Events = [];
        _rig.PcLogs = Log(Path.Combine(_rig.Here, "..", "programdata", "logs"), "thermi-sensors.log", "a line\n");

        // The service's dumps, beside its logs and among them, where a report that took a folder whole would take them; and
        // the folders they were in before they were set aside, more than a report names one by one.
        Log(Path.Combine(_rig.PcLogs, "..", "dumps"), "thermi-sensors.exe.4120.dmp", "MDMP");
        Log(_rig.PcLogs, "thermi-sensors.exe.4121.dmp", "MDMP");
        _rig.AsideDumps = [.. Enumerable.Range(0, 7).Select(each => Path.Combine(_rig.PcLogs, "..", $"dumps.aside-{each:X16}"))];

        // Three logs of 13 MB, the oldest first, that compress to 8 MB each, which no 20 MB holds together: random symbols,
        // which no personal value's form starts with, so the scrub is quick.
        var logs = Enumerable.Range(0, 3).Select(day =>
        {
            var log = Log(_rig.UserLogs, $"thermi-202611{18 + day}.log", Scrambled(13 * 1024 * 1024));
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
        Assert.Equal(((string)dumps["copyDumps"]!).Replace("dumps-dumps", "dumps-without", StringComparison.Ordinal), (string?)without["copyDumps"]);
        Assert.True(dumps["dumpsHold"] is not null && without["dumpsHold"] is not null);

        var holds = dumps["holds"]!.AsArray().Select(name => (string)name!).ToList();
        Assert.DoesNotContain(holds, name => name.StartsWith("dumps/", StringComparison.Ordinal) || name.EndsWith(".dmp", StringComparison.Ordinal));
        Assert.Equal([logs[2], logs[1]], holds.Where(logs.Contains));
        var aside = dumps["missing"]!.AsArray().Where(gap => (string)gap!["part"]! == "dumps").Select(gap => (string)gap!["where"]!);
        Assert.Equal([.. _rig.AsideDumps.Take(5), "2 more folders set aside"], aside);
        Assert.Contains(logs[0], Parts(dumps));
        Assert.InRange(new FileInfo((string)dumps["path"]!).Length, 1, ReportZip.Budget);

        // Into a folder beside the zip that the command makes, which Thermi.Windows.Tests' WindowsReportTests runs; on stderr
        // as it is, to paste.
        var copy = (string)dumps["copyDumps"]!;
        Assert.Contains($"'{Path.Combine(quoted.Replace("’", "’’", StringComparison.Ordinal), "thermi-dumps-dumps")}'", copy, StringComparison.Ordinal);
        Assert.Contains(copy, asked.Error, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateDirectories(quoted));
    }

    [Fact]
    public async Task TheMcpServerOffersTheReport()
    {
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));

        // One made later in the day, as before the PC's time zone moved west, which sorts after every new one: kept, but
        // never over the one just made.
        var folder = Path.Combine(_rig.UserLogs, "reports");
        var later = Log(folder, "thermi-report-20261122-235959.zip", "");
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
                Assert.Equal(answer["copyDumps"] is not null, answer["dumpsHold"] is not null);
                Assert.True(File.Exists((string)answer["path"]!));
                paths.Add((string)answer["path"]!);
            }
        });

        Assert.All(paths, path => Assert.Equal(later, Path.GetDirectoryName(path)));
        Assert.Equal(
            paths.Skip(2).Append(Path.Combine(later, "thermi-report-20261122-235959.zip")).Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal));
    }

    private static string Recording(string name) => TestRecordings.Path(Path.Combine("Reports", name));

    // Each event of a recording, as the event log's reader gives one.
    private static List<string> Recorded(string name) =>
        [.. XDocument.Load(Recording(name)).Root!.Elements().Select(each => each.ToString(SaveOptions.DisableFormatting))];

    // Lines of 100 random symbols, which compress to some 62 % of their size.
    private static string Scrambled(int length) => string.Create(length, RandomNumberGenerator.GetBytes(length), (text, random) =>
    {
        const string Symbols = " !#$%&'()*+,-.;<=>?@[]^_`{|}~";
        for (var at = 0; at < text.Length; at++)
        {
            text[at] = at % 100 == 99 ? '\n' : Symbols[random[at] % Symbols.Length];
        }
    });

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
