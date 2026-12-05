using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Thermi.Core.Agents;
using Thermi.Core.Archive;
using Thermi.Core.Bridge;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.Tests.Agents;
using Thermi.Tests.Contract;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// <c>thermi-cli history</c> and its MCP tool (<c>docs/specs/012-history/spec.md</c>, R19 to R23): a history recorded from a
/// real PC's series, read with neither the sensors nor thermi running, on the rig's clock, 15:30:45 UTC, in a zone 3 hours
/// behind UTC.
/// </summary>
public sealed class AgentHistoryTests : IDisposable
{
    private static readonly DateTimeOffset Recorded = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);

    private readonly AgentRig _rig = new() { Sensors = () => new RecordedFeed([], ServiceState.Stopped) };

    public AgentHistoryTests()
    {
        _rig.Folder.Clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Three behind", TimeSpan.FromHours(-3), "Three behind", "Three behind"));
    }

    public void Dispose() => _rig.Dispose();

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(0, true, false, "cpu.temperature", "item:cpu.temperature", "--step", "5m")]
    [InlineData(0, false, true, "cpu.load", "--last", "7d", "--to", "2026-11-22T15:30Z", "--step", "1m")]
    [InlineData(0, true, true, "gpu.load", "--from", "2026-11-22T10:00", "--to", "2026-11-22T12:00", "--step", "1h")]
    [InlineData(0, false, false, "cpu.temperature", "--last", "30d", "--step", "1m")]
    [InlineData(2, false, false, "--last", "1h", "--from", "2026-11-22T10:00")]
    [InlineData(2, false, false, "--last", "0m")]
    [InlineData(2, false, false, "--step", "5x")]
    [InlineData(2, false, false, "--from", "yesterday")]
    [InlineData(2, false, false, "--from", "2026-11-22T12:00", "--to", "2026-11-22T10:00")]
    [InlineData(2, false, false, "item:nobody")]
    public async Task TheAgentsReadTheHistory(int exit, bool raised, bool remote, params string[] args)
    {
        // Two hours of 8 days ago, whose minutes are no longer kept, before the afternoon's.
        RecordedArchive.Write(_rig.HistoryFolder, _rig.Folder.Clock, Recorded.AddDays(-8), Recorded.AddDays(-8).AddHours(2));
        RecordedArchive.Write(_rig.HistoryFolder, _rig.Folder.Clock, Recorded, Recorded.AddHours(3.5));
        var overlay = new ThermiConfig().Overlays[0];
        var offset = overlay with { Items = [.. overlay.Items.Select(item => item.Id == "cpu.temperature" ? item with { Offset = 5 } : item)] };
        var agents = remote ? AgentAccess.Read : AgentAccess.Change;
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig { Overlays = [offset], Agents = agents }));
        var kept = Kept();
        (_rig.Raised, _rig.Remote) = (raised, remote);

        var end = await _rig.RunAsync(["history", .. args]);

        Assert.Equal(exit, end.Exit);
        Assert.Equal(kept, Kept());
        if (exit != 0)
        {
            Assert.Equal("", end.Out);
            return;
        }

        var answer = end.Json;
        Assert.Empty(SchemaCheck.Findings(AgentSchemas.Current["history"], answer));
        var (from, to, step) = ((DateTimeOffset)answer["from"]!, (DateTimeOffset)answer["to"]!, TimeSpan.FromSeconds((long)answer["stepSeconds"]!));
        Assert.True(step.Ticks % (step < ArchiveSpan.Hour ? ArchiveSpan.Minute : ArchiveSpan.Hour).Ticks == 0, $"{step} is no whole minute or hour");
        var series = answer["series"]!.AsArray().Select(each => each!.AsObject()).ToList();
        string[] asked = [.. args.TakeWhile(arg => !arg.StartsWith("--", StringComparison.Ordinal))];
        string[] every = [.. Metrics.All.Where(metric => metric.Kind is not (SensorKind.Address or SensorKind.Time)).Select(metric => metric.Id)];
        Assert.Equal(asked.Length > 0 ? asked : every, series.Select(each => (string)each["id"]!));
        foreach (var each in series)
        {
            var points = each["points"]?.AsArray().Select(point => point!.AsObject()).ToList();
            Assert.Equal(args.Contains("--step"), points is not null);
            Assert.InRange(points?.Count ?? 0, 0, HistoryReads.MostPoints);
            Assert.All(points ?? [], point => Assert.Equal(ArchiveSpan.StartOf((DateTimeOffset)point["at"]!, step), (DateTimeOffset)point["at"]!));
            Assert.All(points ?? [], point => Assert.InRange((DateTimeOffset)point["at"]!, ArchiveSpan.StartOf(from, step), to));
            Assert.Equal(points?.Sum(point => (int)point["readings"]!) ?? (int)each["readings"]!, (int)each["readings"]!);

            // The recording gives a reading each 10 s, so a shorter period holding more is an hour's record cut into it, with a
            // gap beside it that the PC never had.
            Assert.All(points ?? [], point => Assert.True(step >= ArchiveSpan.Hour || (int)point["readings"]! <= step.TotalMinutes * 6));
            var (min, average, max) = ((double?)each["min"], (double?)each["average"], (double?)each["max"]);
            Assert.True(each["readings"]!.GetValue<int>() == 0 || (min <= average && average <= max));
        }

        // The item reads its meter's series, with the offset it adds.
        if (series.Find(each => (string)each["id"]! == "item:cpu.temperature") is { } item)
        {
            var metric = series.Single(each => (string)each["id"]! == "cpu.temperature");
            Assert.Equal((double)metric["max"]! + 5, (double)item["max"]!, precision: 3);
            Assert.Equal(metric["highestAt"]!.ToJsonString(), item["highestAt"]!.ToJsonString());
        }
    }

    [Fact]
    public async Task TheHistorySaysWhyItIsEmpty()
    {
        RecordedArchive.Write(_rig.HistoryFolder, _rig.Folder.Clock, Recorded, Recorded.AddHours(2.5));
        var sensor = MinuteBook.ReadingsOf(TestRecordings.Read(TestRecordings.Admin)).First(each => each.Series.Kind == SensorKind.Temperature).Series.Id;
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig { History = HistoryMode.Off }));
        string[] args = ["history", "--last", "10m", "--step", "1m", "cpu.temperature", sensor, Metrics.LocalIp.Id];

        var off = (await _rig.RunAsync(args)).Json;
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var on = (await _rig.RunAsync(args)).Json;
        // A broken file has the overlay record nothing, though its fields read as the defaults.
        _rig.Folder.Write("{ \"history\": ");
        var broken = (await _rig.RunAsync(args)).Json;
        _rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        // A Mac's overlay records it as the others do, so its history is on as the settings say.
        _rig.Os = HostOs.MacOS;
        var mac = (await _rig.RunAsync(args)).Json;
        _rig.Os = HostOs.Windows;
        Directory.Delete(_rig.HistoryFolder, recursive: true);
        var none = (await _rig.RunAsync(args)).Json;

        JsonObject[] answers = [off, on, broken, mac, none];
        Assert.Equal((false, true, false, true), ((bool)off["on"]!, (bool)on["on"]!, (bool)broken["on"]!, (bool)mac["on"]!));
        Assert.Equal(Recorded.AddHours(2.5).AddMinutes(-1), (DateTimeOffset)on["lastRecorded"]!);
        Assert.Null(none["lastRecorded"]);
        Assert.All(answers, answer => Assert.Equal(_rig.HistoryFolder, (string)answer["folder"]!));
        Assert.All(answers, answer => Assert.Empty(SchemaCheck.Findings(AgentSchemas.Current["history"], answer)));
        Assert.All(answers, answer => Assert.All(Series(answer), each => Assert.Equal((0, 0), ((int)each["readings"]!, each["points"]!.AsArray().Count))));
        Assert.Equal([true, true, false], Series(on).Select(each => (bool)each["recorded"]!));
        Assert.Equal([false, false, false], Series(none).Select(each => (bool)each["recorded"]!));
        Assert.False(Directory.Exists(_rig.HistoryFolder));
    }

    [Fact]
    public async Task TheHistoryExportsToCsv()
    {
        RecordedArchive.Write(_rig.HistoryFolder, _rig.Folder.Clock, Recorded, Recorded.AddHours(3.5));
        string[] formulas = ["=1+2", "+1", "-1", "@1"];
        RecordedArchive.Add(_rig.HistoryFolder, Recorded.AddHours(3), 7, formulas.Select(formula => new Series(formula, SensorKind.Load)));
        string[] args = ["history", "cpu.temperature", .. formulas, "--last", "2h", "--step", "10m"];
        var series = Series((await _rig.RunAsync(args)).Json);

        var written = await _rig.RunAsync([.. args, "--csv", "history.csv"]);
        var path = Path.Combine(_rig.Here, "history.csv");
        var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        var csv = new UTF8Encoding(false, true).GetString(bytes[3..]);

        var rows = series.SelectMany(each => each["points"]!.AsArray().Select(point => string.Join(',',
            ((DateTimeOffset)point!["at"]!).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            formulas.Contains((string)each["id"]!) ? $"'{each["id"]}" : (string)each["id"]!,
            (string)each["unit"]!,
            Number(point["min"]!),
            Number(point["average"]!),
            Number(point["max"]!),
            (int)point["readings"]!))).ToList();
        Assert.Equal(0, written.Exit);
        Assert.Equal((path, rows.Count), ((string)written.Json["csv"]!, (int)written.Json["rows"]!));
        // UTF-8 behind its mark, as Excel reads °C.
        Assert.Equal(Encoding.UTF8.Preamble.ToArray(), bytes[..3]);
        Assert.Equal(string.Join('\n', [ArchiveCsv.Header, .. rows]) + "\n", csv);
        Assert.All(formulas, formula => Assert.Contains($",'{formula},%,7,7,7,1\n", csv, StringComparison.Ordinal));

        // A file that is there is never written over; a raised caller writes none.
        var again = await _rig.RunAsync([.. args, "--csv", "history.csv"]);
        Assert.Equal((1, ""), (again.Exit, again.Out));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        _rig.Raised = true;
        Assert.Equal(1, (await _rig.RunAsync([.. args, "--csv", "raised.csv"])).Exit);
        Assert.False(File.Exists(Path.Combine(_rig.Here, "raised.csv")));
    }

    [Fact]
    public async Task TheMcpServerOffersTheHistory()
    {
        RecordedArchive.Write(_rig.HistoryFolder, _rig.Folder.Clock, Recorded, Recorded.AddHours(3.5));
        var command = await _rig.RunAsync(
            "history", "cpu.load", "item:cpu.temperature", "--from", "2026-11-22T09:00", "--to", "2026-11-22T12:00", "--step", "15m");

        await McpSession.RunAsync(_rig, async session =>
        {
            var tools = await session.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
            var history = tools.Single(tool => tool.Name == "history").ProtocolTool;
            Assert.True(history.Annotations?.ReadOnlyHint);
            Assert.Equal(
                ["from", "ids", "last", "step", "to"],
                history.InputSchema.GetProperty("properties").EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

            var (error, said) = await session.CallAsync("history", new()
            {
                ["ids"] = new[] { "cpu.load", "item:cpu.temperature" },
                ["from"] = "2026-11-22T09:00",
                ["to"] = "2026-11-22T12:00",
                ["step"] = "15m",
            });
            Assert.False(error);
            Assert.True(JsonNode.DeepEquals(command.Json, JsonNode.Parse(said)));
            Assert.True((await session.CallAsync("history", new() { ["last"] = "1h", ["from"] = "2026-11-22T09:00" })).Error);
        });
    }

    private static List<JsonObject> Series(JsonObject answer) => [.. answer["series"]!.AsArray().Select(each => each!.AsObject())];

    private static string Number(JsonNode value) => value.GetValue<double>().ToString("0.###", CultureInfo.InvariantCulture);

    // Every file of the history and how long it is, which a read leaves as it found them.
    private List<string> Kept() =>
        Directory.Exists(_rig.HistoryFolder)
            ? [.. new DirectoryInfo(_rig.HistoryFolder).EnumerateFiles().Select(file => $"{file.Name} {file.Length}").Order(StringComparer.Ordinal)]
            : [];
}
