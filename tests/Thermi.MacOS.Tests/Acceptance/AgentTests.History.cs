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

    // Two hours of minutes and their hours, in the session's own folder, as thermi writes them on Windows and Linux.
    private static void WriteHistory(OwnSession session)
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
    }

    private static async Task ReadsTheHistoryAsync(OwnSession session, Cli row, CancellationToken cancel)
    {
        var history = JsonNode.Parse((await RunAsync(session, row, $"thermi-cli history {Metrics.CpuTemperature.Id} --last 3h", cancel)).Out)!;
        Assert.False((bool)history["on"]!);
        Assert.True((int)history["series"]![0]!["readings"]! > 0, history.ToJsonString());
    }
}
