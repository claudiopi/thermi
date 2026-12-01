using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Archive;
using Thermi.Core.Agents;
using Thermi.Core.Archive;
using Thermi.Core.Editing;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The history kept on disk (<c>docs/specs/012-history/spec.md</c>): recorded series replayed through thermi's recorder on
/// a fake clock, and the files it leaves read back as the window and the agents read them.
/// </summary>
public sealed class ArchiveTests : IDisposable
{
    private const string Cpu = "cpu.load";

    private static readonly DateTimeOffset TenFiftyEight = new(2026, 12, 1, 10, 58, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "archives", Guid.NewGuid().ToString("N"));

    private readonly FakeTimeProvider _clock = new(TenFiftyEight);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // Seconds of readings, "-" for a second whose reading was stale, "zN" for a sleep of N minutes, then what each minute
    // read back holds of the CPU's load, or of its temperature, which no driver read without admin rights.
    [Theory] // Rows: a kind of stretch each: whole minutes past an exit, a stale stretch, a sleep, no admin rights.
    [InlineData("r150", false, "60 60 30")]
    [InlineData("r20 -40 r30", false, "20 30")]
    [InlineData("r30 z10 r10", false, "30 10")]
    [InlineData("r90", true, "")]
    public async Task TheArchiveKeepsEachMinutesSummary(string stretch, bool noAdmin, string readings)
    {
        var series = noAdmin ? [TestRecordings.Read(TestRecordings.NoAdmin)] : TestFiles.Series(TestRecordings.CpuLoad);
        var read = new List<Snapshot>();
        await using (var recorder = Recorder())
        {
            foreach (var part in stretch.Split(' '))
            {
                Run(recorder, part, series, read);
            }
        }

        var (minutes, _) = Store().Read(TenFiftyEight, _clock.GetUtcNow() + TimeSpan.FromMinutes(1));
        var metric = noAdmin ? "cpu.temperature" : Cpu;
        var cpu = minutes.Select(minute => minute.Summaries.FirstOrDefault(each => each.Key.Id == metric)).Where(each => each.Key.Id is not null).ToList();
        Assert.Equal(readings, string.Join(' ', cpu.Select(each => each.Value.Readings)));
        Assert.DoesNotContain(minutes.SelectMany(minute => minute.Summaries.Keys), series => series.Kind is SensorKind.Time or SensorKind.Address);
        if (cpu.Count > 0)
        {
            var first = read.Take(cpu[0].Value.Readings).Select(each => SensorMap.Read(each, new Dictionary<string, string>())[metric].Usable!.Value).ToList();
            Assert.Equal((first.Min(), first.Average(), first.Max()), (cpu[0].Value.Min, cpu[0].Value.Average, cpu[0].Value.Max), Close);
        }
    }

    [Fact]
    public async Task EachWholeHourIsRolledUpOnceFromTheMinutes()
    {
        var read = new List<Snapshot>();
        await using (var recorder = Recorder())
        {
            Run(recorder, "r150", TestFiles.Series(TestRecordings.CpuLoad), read);
        }

        _clock.Advance(TimeSpan.FromMinutes(5));
        for (var start = 0; start < 2; start++)
        {
            await using var again = Recorder();
        }

        var (minutes, hours) = Store().Read(TenFiftyEight, _clock.GetUtcNow());
        var hour = Assert.Single(hours);
        Assert.Equal(TenFiftyEight.AddMinutes(-58), hour.Start);
        var cpu = hour.Summaries.Single(each => each.Key.Id == Cpu).Value;
        var rolled = minutes.Where(minute => minute.Start < TenFiftyEight.AddMinutes(2))
            .Select(minute => minute.Summaries.Single(each => each.Key.Id == Cpu).Value)
            .Aggregate(default(Summary), (all, each) => all.Merge(each));
        // The hour is stored in single precision, as each minute is.
        Assert.Equal(rolled.Readings, cpu.Readings);
        Assert.Equal((rolled.Min, rolled.Average, rolled.Max), (cpu.Min, cpu.Average, cpu.Max), Close);
    }

    [Fact]
    public async Task TheArchiveTurnsOffAndClears()
    {
        var series = TestFiles.Series(TestRecordings.CpuLoad);
        var on = new ThermiConfig();
        var off = ThermiEdits.SetHistory(on, HistoryMode.Off).Config;
        var undo = new UndoHistory();
        undo.Record(on, off);
        var agent = AgentEdits.Of("""{"kind":"thermi","field":"history","value":"on"}""", series[0], Texts.English, () => new HashSet<int>())(off);
        Assert.Equal((Refusal.HistoryOnlyByPerson, HistoryMode.Off), (agent.Refused, agent.Config.History));

        // On for a minute and ten seconds, off for two minutes, then on again by the undo.
        await RecordAsync(on, "r70");
        var before = Lengths();
        await RecordAsync(off, "r120");
        Assert.Equal(before, Lengths());
        await RecordAsync(undo.Undo(off)!.Config, "r61");
        Assert.Equal("60 10 50 11", Readings(TenFiftyEight));

        // A clear half a minute into a minute, with a reader holding the oldest file so that it cannot go.
        var store = Store();
        using (new FileStream(Directory.GetFiles(_folder, "minutes-*")[0], FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await using var recorder = Recorder();
            var read = new List<Snapshot>();
            Run(recorder, "r30", series, read);
            Assert.True(await LockedAsync(store, store.Clear));
            Run(recorder, "r40", series, read);
        }

        Assert.Equal("21", Readings(TenFiftyEight));
    }

    // The recorder's own roll-up may hold the lock a moment: its waits are on the fake clock, which moves until it lets go.
    private async Task<bool> LockedAsync(ArchiveStore store, Action action)
    {
        var locked = store.UnderLockAsync(action, TestContext.Current.CancellationToken);
        while (!locked.IsCompleted)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Yield();
        }

        return await locked;
    }

    private async Task RecordAsync(ThermiConfig config, string stretch)
    {
        await using var recorder = Recorder();
        Run(recorder, stretch, TestFiles.Series(TestRecordings.CpuLoad), [], config);
    }

    private Dictionary<string, long> Lengths() => Directory.GetFiles(_folder).ToDictionary(file => file, file => new FileInfo(file).Length);

    private string Readings(DateTimeOffset from) =>
        string.Join(' ', Store().Read(from, _clock.GetUtcNow()).Minutes.OrderBy(minute => minute.Start)
            .Select(minute => minute.Summaries.Single(each => each.Key.Id == Cpu).Value.Readings));

    private static bool Close((double, double, double) expected, (double, double, double) actual) =>
        Math.Abs(expected.Item1 - actual.Item1) < 1e-3 && Math.Abs(expected.Item2 - actual.Item2) < 1e-3 && Math.Abs(expected.Item3 - actual.Item3) < 1e-3;

    private ArchiveRecorder Recorder() => new(Store(), _clock, NullLogger.Instance, raised: false);

    private ArchiveStore Store() => new(_folder, _clock);

    private void Run(ArchiveRecorder recorder, string part, IReadOnlyList<Snapshot> series, List<Snapshot> read, ThermiConfig? config = null)
    {
        var count = int.Parse(part[1..], System.Globalization.CultureInfo.InvariantCulture);
        if (part[0] == 'z')
        {
            _clock.Advance(TimeSpan.FromMinutes(count));
            recorder.Tick();
            return;
        }

        for (var second = 0; second < count; second++)
        {
            var snapshot = part[0] == 'r' ? series[read.Count % series.Count] : null;
            recorder.Record(config ?? new ThermiConfig(), snapshot);
            if (snapshot is not null)
            {
                read.Add(snapshot);
            }

            _clock.Advance(TimeSpan.FromSeconds(1));
        }
    }
}
