using System.Globalization;
using System.Text.Json.Nodes;
using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Sensors;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// The history on a Mac (<c>docs/specs/012-history/spec.md</c>, R1): a Mac's overlay records none, so <c>history</c> answers
/// that it is off, whatever the settings say, and still reads what a folder holds, as one copied from another PC would.
/// </summary>
public sealed partial class AgentTests
{
    private static readonly Series CpuTemperature = new(Metrics.CpuTemperature.Id, SensorKind.Temperature);

    // Two hours of minutes and their hours, in the session's own folder, as thermi writes them on Windows and Linux: one
    // session's, then a minute another wrote late in an hour already rolled up, a write a crash cut short and the minute
    // after it, a file that holds nothing, a day past its week and one past the hours' 400 days, and a file a write cut short
    // left beside. Each of the two upkeeps drops one day of each kind past its days, oldest first.
    private static async Task WriteHistoryAsync(OwnSession session, CancellationToken cancel)
    {
        var store = new ArchiveStore(Path.Combine(session.Home, "Library", "Logs", "thermi", "history"), TimeProvider.System);
        Directory.CreateDirectory(store.Folder);
        var start = ArchiveSpan.StartOf(TimeProvider.System.GetUtcNow(), ArchiveSpan.Hour) - (2 * ArchiveSpan.Hour);
        var file = new SessionFile();
        for (var minute = 0; minute < 120; minute++)
        {
            var summaries = new Dictionary<Series, Summary> { [CpuTemperature] = new(40, 45 + (minute % 10), 60, 60) };
            store.AppendMinute(new ArchiveRecord(start.AddMinutes(minute), summaries), "elsewhere", file);
        }

        store.RollUp();
        store.Drop();
        store.AppendMinute(Minute(start, CpuTemperature), "late", new SessionFile());
        await File.AppendAllBytesAsync(file.Path!, [40, 0, 0], cancel);
        store.AppendMinute(Minute(start.AddMinutes(120), CpuTemperature), "elsewhere", new SessionFile());
        await File.WriteAllBytesAsync(Path.Combine(store.Folder, ArchiveFiles.MinutesName(start.AddMinutes(121), "empty")), [0], cancel);
        store.AppendMinute(Minute(start.AddMinutes(121), CpuTemperature), "empty", new SessionFile());
        store.AppendMinute(Minute(start.AddDays(-9), CpuTemperature), "old", new SessionFile());
        store.AppendMinute(Minute(start.AddDays(-500), CpuTemperature), "older", new SessionFile());
        await File.WriteAllBytesAsync(Path.Combine(store.Folder, $"{ArchiveFiles.FreshPrefix}hours-cut.v1"), [1], cancel);
        for (var upkeep = 0; upkeep < 2; upkeep++)
        {
            Assert.True(await store.UnderLockAsync(
                () =>
                {
                    store.RollUp();
                    store.Drop();
                },
                cancel));
        }

        var first = store.Read(start, start.AddHours(1), series => series == CpuTemperature).Hours.Single(hour => hour.Start == start);
        Assert.Equal((60 * 60) + 1, first.Summaries[CpuTemperature].Readings);
        var left = Directory.GetFiles(store.Folder).Select(Path.GetFileName).ToList();
        Assert.DoesNotContain(left, name => name!.EndsWith("-old.v1", StringComparison.Ordinal) || name.EndsWith("-older.v1", StringComparison.Ordinal)
            || name.StartsWith(ArchiveFiles.FreshPrefix, StringComparison.Ordinal));

        // The hour of the day past its week stays, as the hours are kept 400 days.
        Assert.Equal(start.AddDays(-9), store.Oldest());
        await ClearedAsync(session, start - ArchiveSpan.Hour, cancel);
    }

    // A history copied from another PC that was cleared half an hour into its first hour, its file then held: what came
    // before the clear is never read, nor named by what a file holds, and the next drop writes the file anew without it.
    private static async Task ClearedAsync(OwnSession session, DateTimeOffset start, CancellationToken cancel)
    {
        var store = new ArchiveStore(Path.Combine(session.Home, "copied"), TimeProvider.System);
        Directory.CreateDirectory(store.Folder);
        var gone = new Series("before.clear", SensorKind.Load);
        var file = new SessionFile();
        store.AppendMinute(Minute(start, gone), "copied", file);
        for (var minute = 1; minute < 120; minute++)
        {
            store.AppendMinute(Minute(start.AddMinutes(minute), CpuTemperature), "copied", file);
        }

        var cleared = start.AddMinutes(30);
        var seconds = cleared.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        await File.WriteAllTextAsync(Path.Combine(store.Folder, "cleared"), seconds, cancel);
        Assert.Equal(CpuTemperature, Assert.Single(store.Catalogued()));
        Assert.True(await store.UnderLockAsync(
            () =>
            {
                store.RollUp();
                store.Drop();
            },
            cancel));

        var (minutes, hours) = store.Read(start, start.AddHours(2));
        Assert.Equal(cleared, minutes.Min(minute => minute.Start));
        Assert.Equal(start.AddMinutes(119), store.LastRecorded());
        Assert.Equal([start.AddHours(1)], hours.Select(hour => hour.Start));
        Assert.DoesNotContain(Directory.GetFiles(store.Folder), name => File.ReadAllText(name).Contains(gone.Id, StringComparison.Ordinal));
        Assert.True(await store.UnderLockAsync(store.Clear, cancel));
        Assert.Null(store.Oldest());
        Assert.Null(store.LastRecorded());
    }

    // A minute of one reading of the series.
    private static ArchiveRecord Minute(DateTimeOffset start, Series series) => new(start, new Dictionary<Series, Summary> { [series] = Summary.Of(50) });

    private static async Task ReadsTheHistoryAsync(OwnSession session, Cli row, CancellationToken cancel)
    {
        var history = JsonNode.Parse((await RunAsync(session, row, $"thermi-cli history {Metrics.CpuTemperature.Id} --last 3h", cancel)).Out)!;
        Assert.False((bool)history["on"]!);
        Assert.True((int)history["series"]![0]!["readings"]! > 0, history.ToJsonString());
    }
}
