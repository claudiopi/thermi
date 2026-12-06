using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Archive;
using Thermi.App.SettingsFile;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;
using Thermi.Core.Archive;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Agents;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The history kept on disk (<c>docs/specs/012-history/spec.md</c>): recorded series replayed through thermi's recorder on
/// a fake clock, and the files it leaves read back as the window and the agents read them.
/// </summary>
public sealed partial class ArchiveTests : IDisposable
{
    private const string Cpu = "cpu.load";

    private static readonly DateTimeOffset TenFiftyEight = new(2026, 12, 1, 10, 58, 0, TimeSpan.Zero);

    private static readonly ThermiConfig On = new();

    // How long the recorder's own task may take to write what it was handed, in real time.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "archives", Guid.NewGuid().ToString("N"));

    private readonly FakeTimeProvider _clock = new(TenFiftyEight);

    // Another thermi's lock, which a stretch may hold from its start until the session ends.
    private FileStream? _held;

    public void Dispose()
    {
        _held?.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // Seconds of readings, "-" for a second whose reading was stale, "zN" for a sleep of N minutes, "d" for the folder deleted
    // once what was closed has landed, a leading "f" for a file where the folder goes as the recording starts, taken away
    // then, and a leading "h" for another thermi's lock held from the start, which holds the task's upkeep and so the minutes
    // it would write, until "e" ends the session as Windows does and lets the lock go, and "q" ends the recorder; then what
    // each minute read back holds of the CPU's load, or of its temperature, which no driver read without admin rights. The
    // minute the folder went with is lost; the next makes it again. Five minutes later thermi starts twice, and each whole
    // hour is rolled up once.
    [Theory] // Rows: a kind of stretch each: whole minutes past an exit, a stale stretch, no admin rights, a folder lost, a sleep and the session's end.
    [InlineData("r150", false, "60 60 30")]
    [InlineData("r20 -40 r30", false, "20 30")]
    [InlineData("r90", true, "")]
    [InlineData("f r70 d r60", false, "10")]
    [InlineData("h r1 z10 r10 e q z1 r1 z1", false, "1 10 1")]
    public async Task TheArchiveKeepsEachMinutesSummary(string stretch, bool noAdmin, string readings)
    {
        var series = noAdmin ? [TestRecordings.Read(TestRecordings.NoAdmin)] : TestFiles.Series(TestRecordings.CpuLoad);
        var read = new List<Snapshot>();
        _held = stretch.StartsWith('h') ? HeldLock() : null;
        await using (var recorder = Started(blocked: stretch.StartsWith('f')))
        {
            foreach (var part in stretch.Split(' ').Where(part => part is not ("f" or "h")))
            {
                await RunAsync(recorder, part, series, read, With(On));
            }
        }

        var (minutes, _) = Store().Read(TenFiftyEight, _clock.GetUtcNow() + TimeSpan.FromMinutes(1));
        var metric = noAdmin ? "cpu.temperature" : Cpu;
        var cpu = minutes.Select(minute => minute.Summaries.FirstOrDefault(each => each.Key.Id == metric)).Where(each => each.Key.Id is not null).ToList();
        Assert.Equal(readings, string.Join(' ', cpu.Select(each => each.Value.Readings)));
        Assert.DoesNotContain(minutes.SelectMany(minute => minute.Summaries.Keys), series => series.Kind is SensorKind.Time or SensorKind.Address);
        if (cpu.Count > 0)
        {
            var last = read.TakeLast(cpu[^1].Value.Readings)
                .Select(each => SensorMap.Read(each, new Dictionary<string, string>())[metric].Usable!.Value).ToList();
            Assert.Equal((last.Min(), last.Average(), last.Max()), (cpu[^1].Value.Min, cpu[^1].Value.Average, cpu[^1].Value.Max), Close);
        }

        await RolledUpOnceAsync(minutes, metric);
    }

    // Five minutes on, two starts of thermi: each whole hour of the minutes on disk is rolled up once, of all their readings.
    private async Task RolledUpOnceAsync(List<ArchiveRecord> minutes, string metric)
    {
        _clock.Advance(TimeSpan.FromMinutes(5));
        for (var start = 0; start < 2; start++)
        {
            await using var again = Recorder();
        }

        var now = _clock.GetUtcNow();
        var due = minutes.GroupBy(minute => ArchiveSpan.StartOf(minute.Start, ArchiveSpan.Hour))
            .Where(hour => hour.Key + ArchiveSpan.Hour + TimeSpan.FromMinutes(2) <= now).OrderBy(hour => hour.Key).ToList();
        var hours = Store().Read(TenFiftyEight, now).Hours;
        Assert.Equal(due.Select(hour => hour.Key), hours.Select(hour => hour.Start));
        foreach (var (hour, rolled) in due.Zip(hours))
        {
            var merged = hour.SelectMany(minute => minute.Summaries).Where(each => each.Key.Id == metric)
                .Aggregate(default(Summary), (all, each) => all.Merge(each.Value));
            var stored = rolled.Summaries.FirstOrDefault(each => each.Key.Id == metric).Value;
            Assert.Equal(hour.Sum(minute => minute.Summaries.Values.Sum(each => each.Readings)), rolled.Summaries.Values.Sum(each => each.Readings));
            Assert.Equal((merged.Min, merged.Average, merged.Max), (stored.Min, stored.Average, stored.Max), Close);
        }
    }

    [Fact]
    public async Task TheArchiveTurnsOffAndClears()
    {
        var series = TestFiles.Series(TestRecordings.CpuLoad);
        var on = new ThermiConfig();
        var off = ThermiEdits.SetHistory(on, HistoryMode.Off).Config;
        var undo = new UndoHistory();
        undo.Record(on, off);
        AgentsNeverTurnItOn(series[0], off);
        await AgentUndoesAsync();

        // On for a minute and ten seconds, off for two minutes, a minute each with the settings not yet read and broken, then
        // on again by the undo. The minutes stay as they were while it is off; an hour may roll up meanwhile, on or off.
        await RecordAsync(With(on), "r70");
        var before = Lengths();
        await RecordAsync(With(off), "r120");
        await UnknownSettingsAsync();
        Assert.Equal(before, Lengths());
        await RecordAsync(With(undo.Undo(off)!.Config), "r61");
        Assert.Equal("60 10 50 11", Readings(TenFiftyEight));

        await ClearsWhileHeldAsync(series, on);
        await WindowClearsAsync();
    }

    // An agent turns it on in no case or spacing the settings read, nor lets agents change the settings so.
    private static void AgentsNeverTurnItOn(Snapshot snapshot, ThermiConfig off)
    {
        foreach (var value in new[] { "on", "On", " ON" })
        {
            var json = $$"""{"kind":"thermi","field":"history","value":"{{value}}"}""";
            var agent = AgentRules.Guarded(AgentEdits.Of(json, snapshot, Texts.English, () => new HashSet<int>(), HostOs.Windows))(off);
            Assert.Equal((Refusal.HistoryOnlyByPerson, HistoryMode.Off), (agent.Refused, agent.Config.History));
        }

        var lets = AgentEdits.Of("""{"kind":"thermi","field":"agents","value":" Change"}""", snapshot, Texts.English, () => new HashSet<int>(), HostOs.Windows);
        Assert.Equal(Refusal.AgentsOnlyByPerson, lets(new ThermiConfig { Agents = AgentAccess.Read }).Refused);
    }

    // An agent turns the history off, then takes it back: the undo is refused, and the file keeps it off.
    private static async Task AgentUndoesAsync()
    {
        using var rig = new AgentRig();
        rig.Folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        using var commands = new AgentCommands(rig.Environment, rig.Folder.Clock);
        var off = new AgentRequest(AgentVerb.Edit) { Text = """{"kind":"thermi","field":"history","value":"off"}""" };
        var edit = commands.RunAsync(off, CancellationToken.None);
        await rig.Folder.StepWhileAsync(edit);
        Assert.Equal(AgentExit.Done, (await edit).Exit);
        var undone = commands.UndoAsync(CancellationToken.None);
        await rig.Folder.StepWhileAsync(undone);
        var reply = await undone;
        Assert.Equal((AgentExit.Refused, Texts.Key(Refusal.HistoryOnlyByPerson)), (reply.Exit, (string?)JsonNode.Parse(reply.Json!)!["refusal"]));
        Assert.Equal(HistoryMode.Off, ThermiConfigJson.Read(rig.Folder.Text()).Config.History);
    }

    // The overlay's settings before the file is first read, then of a file that is broken, which say nothing of the history.
    private async Task UnknownSettingsAsync()
    {
        using var folder = new SettingsFolder();
        await using (var unread = folder.Settings())
        {
            await RecordAsync(With(unread), "r60");
        }

        folder.Write("{ broken");
        await using var broken = await folder.LoadedAsync();
        Assert.NotNull(broken.Problem);
        await RecordAsync(With(broken), "r60");
    }

    // A clear half a minute into a minute, as a reader holds the files it would delete: the oldest minutes, another version's of
    // the day, one a write cut short left beside, and a session's that gains a minute after the clear, which a drop writes anew
    // naming no sensor read only before it. Then a second clear, that file held again: a drop that found it clean of the first takes it.
    private async Task ClearsWhileHeldAsync(IReadOnlyList<Snapshot> series, ThermiConfig on)
    {
        string[] left = [Directory.GetFiles(_folder, "minutes-*")[0], Planted("minutes-2026-12-01-zzzz.v2"), Planted("new-hours-2026-12.v1")];
        var store = Store();
        var session = new SessionFile();
        const string before = "before.clear";
        store.AppendMinute(Minute(-2, before), "both", session);
        var both = session.Path!;
        using (Held([.. left, both]))
        {
            await using var recorder = Recorder();
            var read = new List<Snapshot>();
            await RunAsync(recorder, "r30", series, read, With(on));
            Assert.True(await LockedAsync(store, store.Clear));
            await RunAsync(recorder, "r40", series, read, With(on));
            store.AppendMinute(Minute(1), "both", session);
        }

        Assert.Equal("21 1", Readings(TenFiftyEight));
        Assert.DoesNotContain(store.Catalogued(), each => each.Id == before);
        await using (Recorder())
        {
            // Its start drops what the clear left, and writes anew the file with minutes on both sides of it.
        }

        Assert.DoesNotContain(Directory.GetFiles(_folder), file => File.ReadAllText(file).Contains(before, StringComparison.Ordinal));
        Assert.DoesNotContain(left, File.Exists);
        Assert.All(ArchiveFiles.Read(both, ArchivePeriod.Minute)!.Records, minute => Assert.True(minute.Start >= store.ClearedAt()));
        Assert.Equal("21 1", Readings(TenFiftyEight));

        // A writer late past the clear, as Linux and macOS delete a held file, appends to its file written anew with the places it knew.
        var late = new SessionFile();
        store.AppendMinute(Minute(-2, before), "late", late);
        store.AppendMinute(Minute(1), "late", late);
        Assert.True(await LockedAsync(store, store.Drop));
        await File.AppendAllBytesAsync(late.Path!, ArchiveFormat.Append(Minute(2, before), [.. late.Catalog]), TestContext.Current.CancellationToken);
        var appended = ArchiveFiles.Read(late.Path!, ArchivePeriod.Minute)!.Records[^1];
        Assert.Equal($"{Minute(2).Start:O} {Cpu}", $"{appended.Start:O} {string.Join(' ', appended.Summaries.Keys.Select(series => series.Id))}");

        Assert.True(await LockedAsync(store, store.Drop));
        _clock.Advance(TimeSpan.FromMinutes(3));
        using (Held([both]))
        {
            Assert.True(await LockedAsync(store, store.Clear));
        }

        Assert.True(await LockedAsync(store, store.Drop));
        Assert.False(File.Exists(both));
    }

    private string Planted(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, [.. ArchiveFormat.Header(ArchivePeriod.Minute), .. ArchiveFormat.Append(Minute(-3), [])]);
        return path;
    }

    // A minute of the CPU's load, one reading, that many minutes from the one in progress, and of another series when asked.
    private ArchiveRecord Minute(int from, string also = Cpu) => new(
        ArchiveSpan.StartOf(_clock.GetUtcNow(), ArchiveSpan.Minute).AddMinutes(from),
        new Dictionary<Series, Summary> { [new(Cpu, SensorKind.Load)] = Summary.Of(50), [new(also, SensorKind.Load)] = Summary.Of(50) });

    // The recorder's own roll-up may hold the lock a moment: its waits are on the fake clock, which moves until it lets go.
    private async Task<bool> LockedAsync(ArchiveStore store, Action action)
    {
        var locked = store.UnderLockAsync(action, TestContext.Current.CancellationToken);
        await Stepped(locked);
        return await locked;
    }

    // Moves the clock while the work runs, as its waits are on it, a step only while no thermi holds the history's lock: the
    // recorder's own upkeep holding it a moment of real time never runs a waiter out of its second. It gives up at Patience.
    private async Task Stepped(Task work)
    {
        var start = TimeProvider.System.GetTimestamp();
        while (!work.IsCompleted && TimeProvider.System.GetElapsedTime(start) < Patience)
        {
            if (LockFree())
            {
                _clock.Advance(TimeSpan.FromMilliseconds(50));
            }

            await Task.Delay(TimeSpan.FromMilliseconds(2), TimeProvider.System);
        }

        Assert.True(work.IsCompleted, "The work did not end while the clock moved.");
    }

    // Whether the lock could be taken now: opened as a writer takes it, unshared, and let go at once.
    private bool LockFree()
    {
        try
        {
            using var probe = new FileStream(Path.Combine(_folder, "history.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private FileStream HeldLock()
    {
        Directory.CreateDirectory(_folder);
        return new FileStream(Path.Combine(_folder, "history.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private async Task RecordAsync(Action<ArchiveRecorder, Snapshot?> record, string stretch)
    {
        await using var recorder = Recorder();
        await RunAsync(recorder, stretch, TestFiles.Series(TestRecordings.CpuLoad), [], record);
    }

    // The minutes alone, which is what the history being off keeps as they were.
    private Dictionary<string, long> Lengths() => Directory.GetFiles(_folder, "minutes-*").ToDictionary(file => file, file => new FileInfo(file).Length);

    private string Readings(DateTimeOffset from) =>
        string.Join(' ', Store().Read(from, _clock.GetUtcNow()).Minutes.OrderBy(minute => minute.Start)
            .Select(minute => minute.Summaries.Single(each => each.Key.Id == Cpu).Value.Readings));

    private static bool Close((double, double, double) expected, (double, double, double) actual) =>
        Math.Abs(expected.Item1 - actual.Item1) < 1e-3 && Math.Abs(expected.Item2 - actual.Item2) < 1e-3 && Math.Abs(expected.Item3 - actual.Item3) < 1e-3;

    private ArchiveRecorder Recorder() => new(Store(), _clock, NullLogger.Instance, raised: false);

    // A recorder that starts where a file holds the folder's place, as one error as a session starts would, the file then gone.
    private ArchiveRecorder Started(bool blocked)
    {
        if (!blocked)
        {
            return Recorder();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_folder)!);
        File.WriteAllText(_folder, "");
        var recorder = Recorder();
        File.Delete(_folder);
        return recorder;
    }

    private ArchiveStore Store() => new(_folder, _clock);

    private static Action<ArchiveRecorder, Snapshot?> With(ThermiConfig? config) => (recorder, snapshot) => recorder.Record(config, snapshot);

    private static Action<ArchiveRecorder, Snapshot?> With(Settings settings) => (recorder, snapshot) => recorder.Record(settings, snapshot);

    private async Task RunAsync(
        ArchiveRecorder recorder, string part, IReadOnlyList<Snapshot> series, List<Snapshot> read, Action<ArchiveRecorder, Snapshot?> record)
    {
        if (part is "e" or "q")
        {
            await EndAsync(recorder, part);
            return;
        }

        if (part == "d")
        {
            // Once the minute closed last is on the disk, the recorder's task has nothing left to write.
            var closed = ArchiveSpan.StartOf(_clock.GetUtcNow(), ArchiveSpan.Minute) - ArchiveSpan.Minute;
            Assert.True(SpinWait.SpinUntil(() => Store().LastRecorded() == closed, Patience));
            Directory.Delete(_folder, recursive: true);
            return;
        }

        var count = int.Parse(part[1..], CultureInfo.InvariantCulture);
        if (part[0] == 'z')
        {
            _clock.Advance(TimeSpan.FromMinutes(count));
            recorder.Tick();
            return;
        }

        for (var second = 0; second < count; second++)
        {
            var snapshot = part[0] == 'r' ? series[read.Count % series.Count] : null;
            record(recorder, snapshot);
            if (snapshot is not null)
            {
                read.Add(snapshot);
            }

            _clock.Advance(TimeSpan.FromSeconds(1));
        }
    }

    // As Windows ends the session, the loop writes, itself, what the task held behind another thermi's lock has not taken
    // and the minute in progress, the newest kept; then the lock goes. Once the recorder ends, a tick writes the minute it closes.
    private async Task EndAsync(ArchiveRecorder recorder, string part)
    {
        if (part == "e")
        {
            recorder.End();
            Assert.Equal(ArchiveSpan.StartOf(_clock.GetUtcNow(), ArchiveSpan.Minute), Store().LastRecorded());
            if (_held is not null)
            {
                await _held.DisposeAsync();
            }

            return;
        }

        var disposed = recorder.DisposeAsync().AsTask();
        await Stepped(disposed);
        await disposed;
    }
}
