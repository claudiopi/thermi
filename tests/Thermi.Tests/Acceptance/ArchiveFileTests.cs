using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The archive's files as a cut, a crash, a crafted file, another version or a second session leave them, and how long and
/// how big they are kept (<c>docs/adr/0031-the-history-is-the-persons-own.md</c>).
/// </summary>
public sealed class ArchiveFileTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly Series Cpu = new("cpu.temperature", SensorKind.Temperature);

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "archives", Guid.NewGuid().ToString("N"));

    private readonly FakeTimeProvider _clock = new(Noon.AddMinutes(10));

    public ArchiveFileTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A day's file of three minutes, then what is done to it, and the minutes a reader takes from it once the next hour's
    // upkeep has run, after one that waited out another thermi's lock and rolled nothing up. Appended by a writer, a write
    // cut short or refused costs only its own minute, and a value past a float's range only itself; a file a writer holds
    // open is read whole; and the upkeep never holds a crafted file whole, nor a day's minutes to roll up an hour.
    [Theory] // Rows: a kind of damage each, a file a second session wrote beside it, a writer's, an append torn and refused, and crafted files.
    [InlineData("cut", "60 61")]
    [InlineData("crc", "60")]
    [InlineData("length", "60 61 62")]
    [InlineData("catalog", "60")]
    [InlineData("version", "")]
    [InlineData("session", "60 61 62")]
    [InlineData("writing", "60 61 62")]
    [InlineData("torn", "60 61 62")]
    [InlineData("refused", "60 63")]
    [InlineData("crafted", "60 61 62")]
    [InlineData("cleared", "")]
    public async Task AnArchiveCutShortLosesOnlyItsTail(string damage, string kept)
    {
        var file = Minutes([60, 61, 62]);
        var path = Path.Combine(_folder, damage == "version" ? "minutes-2026-12-01-aaaa.v2" : "minutes-2026-12-01-aaaa.v1");
        // Room for a crafted file longer than thermi writes beside the day's, which the size would drop first by its name.
        var store = new ArchiveStore(_folder, _clock, minutesBytes: 2 * ArchiveFormat.LongestFile);
        if (damage is "torn" or "refused")
        {
            Appended(store, path, damage);
        }
        else
        {
            await File.WriteAllBytesAsync(path, Damaged(file, damage), TestContext.Current.CancellationToken);
        }

        // A writer appending to it, which shares reads and deletes alone, holds it through the upkeep and the read.
        await using var writer = damage == "writing" ? new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete) : null;
        Beside(damage);
        _clock.SetUtcNow(Noon.AddHours(1).AddMinutes(5));
        await WaitsOutTheLockAsync(store);
        var allocated = 0L;
        Assert.True(await store.UnderLockAsync(
            () =>
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                store.RollUp();
                store.Drop();
                allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            },
            TestContext.Current.CancellationToken));
        // Room to roll up an hour of the most series with the longest ids, the refused append's, and none for a day of a PC's
        // minutes read whole, the second session's yesterday, to roll up no hour, nor for its month's hours.
        Assert.InRange(allocated, 0, 32L << 20);

        var (minutes, hours) = store.Read(Noon, Noon.AddHours(1));
        var spans = ArchiveSpan.Read(minutes, [], Noon, Noon.AddHours(1), ArchiveSpan.Minute);
        Assert.Equal(kept, string.Join(' ', spans.Where(span => span.Series == Cpu).SelectMany(span => span.Periods).Select(period => period.Summary.Min)));
        Assert.Equal(kept.Length > 0 ? [Noon] : [], hours.Select(hour => hour.Start));
        if (damage == "session")
        {
            Assert.Equal(new Summary(60, 75, 90, 2), spans.Single(span => span.Series == Cpu).Periods[0].Summary);
        }
    }

    // Ten days of minutes, the oldest two past their week, and hours past their days and sizes; first upkept by a clock a year
    // ahead while the oldest day cannot be read a moment, which drops by their age only the oldest day it read and the oldest
    // month; then by the right one, again once a minute of yesterday lands in an hour another session's minutes share; then
    // cut at a torn block in November's hours, whose minutes are still kept, with a minute of noon written past its hour
    // rolled up ahead. Then thermi starts, and an hour later, the history turned off meanwhile, the minutes of noon are rolled
    // up again.
    [Fact]
    public async Task TheArchiveKeepsItsDaysWithinItsSize()
    {
        await WriteDaysAsync();
        var size = new FileInfo(Directory.GetFiles(_folder, "minutes-*")[0]).Length;
        var month = new FileInfo(Path.Combine(_folder, "hours-2026-01.v1")).Length;

        // Room for six days of minutes and two more minutes; the clock ahead has room for all.
        var store = new ArchiveStore(_folder, _clock, minutesBytes: (size * 6) + 100, hoursBytes: month * 3 / 2);
        var ahead = new ArchiveStore(_folder, new FakeTimeProvider(Noon.AddYears(1)));
        var oldest = Path.Combine(_folder, "minutes-2026-11-22-aaaa.v1");
        using (new FileStream(oldest, FileMode.Open, FileAccess.Read, OperatingSystem.IsWindows() ? FileShare.Delete : FileShare.None))
        {
            var before = Names();
            await UpkeepAsync(ahead);
            Assert.Equal(before.Except(["minutes-2026-11-23-aaaa.v1", "hours-2025-09.v1"]), Names().Intersect(before));
            await UpkeepAsync(store);
            store.AppendMinute(Record(Noon.AddDays(-1).AddMinutes(1), 51), "aaaa", new SessionFile());
            await UpkeepAsync(store);
            Assert.Equal(3, store.Read(Noon.AddDays(-1), Noon.AddDays(-1)).Hours.Single(hour => hour.Start == Noon.AddDays(-1)).Summaries[Cpu].Readings);
            CutInNovember();
        }

        store.AppendMinute(Record(Noon.AddMinutes(1), 50), "aaaa", new SessionFile());
        await using (var recorder = new ArchiveRecorder(store, _clock, NullLogger.Instance, raised: false))
        {
            recorder.Record(new ThermiConfig(), null);
            _clock.Advance(TimeSpan.FromHours(1));
            recorder.Record(new ThermiConfig { History = HistoryMode.Off }, null);
        }

        var (minutes, hours) = store.Read(Noon.AddDays(-500), _clock.GetUtcNow());
        Assert.Equal([50, 50, 51, 51, 51, 52, 53], minutes.Select(minute => (int)minute.Summaries[Cpu].Min).Order());
        var rolled = hours.Where(hour => hour.Start > Noon.AddDays(-10) && hour.Start <= Noon).Select(hour => hour.Summaries[Cpu].Min).Order();
        Assert.Equal(Enumerable.Range(50, 10).Select(value => (double)value), rolled);
        Assert.Equal(2, hours.Single(hour => hour.Start == Noon).Summaries[Cpu].Readings);
        Assert.Equal(Noon.AddMinutes(1), store.LastRecorded());
        string[] left = ["hours-2026-02.v1", "hours-2026-11.v1", "hours-2026-12.v1"];
        Assert.Equal(left, Directory.GetFiles(_folder, "hours-*").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        await RefusedRollUpAsync(store);
    }

    // A month of hours that refuses the roll-up, as one made read-only, keeps its day's minutes for a later one, and the day
    // past its week goes all the same.
    private async Task RefusedRollUpAsync(ArchiveStore store)
    {
        var december = Path.Combine(_folder, "hours-2026-12.v1");
        var stale = Path.Combine(_folder, "minutes-2026-11-10-cccc.v1");
        await Write(Path.GetFileName(stale), Minutes([40], Noon.AddDays(-21)));
        var late = Noon.AddHours(1).AddMinutes(5);
        store.AppendMinute(Record(late, 54), "aaaa", new SessionFile());
        _clock.SetUtcNow(Noon.AddHours(2).AddMinutes(5));
        File.SetAttributes(december, FileAttributes.ReadOnly);
        try
        {
            // A recorder's start rolls up and drops at once, and its end waits for that.
            await new ArchiveRecorder(store, _clock, NullLogger.Instance, raised: false).DisposeAsync();
        }
        finally
        {
            File.SetAttributes(december, FileAttributes.Normal);
        }

        Assert.False(File.Exists(stale));
        var (minutes, hours) = store.Read(Noon, _clock.GetUtcNow());
        Assert.Contains(minutes, minute => minute.Start == late);
        Assert.DoesNotContain(hours, hour => hour.Start == Noon.AddHours(1));
    }

    // Ten days of minutes up to noon, never rolled up, and another session's of yesterday's noon; a minute and an hour a clock
    // that ran ahead dated tomorrow and later this month; hours past their 400 days; and two months of hours past their size.
    private async Task WriteDaysAsync()
    {
        for (var day = 0; day < 10; day++)
        {
            var date = Noon.AddDays(-day);
            await Write($"minutes-{date:yyyy-MM-dd}-aaaa.v1", Minutes([50 + day], date));
        }

        await Write("minutes-2026-11-30-bbbb.v1", Minutes([51], Noon.AddDays(-1).AddMinutes(2)));

        await Write("minutes-2026-12-02-bbbb.v1", Minutes([49], Noon.AddDays(1)));
        await Write("hours-2026-12.v1", Hours(Record(Noon.AddDays(19), 48)));
        await Write("hours-2025-09.v1", Hours(Record(Noon.AddDays(-450), 40)));
        await Write("hours-2026-01.v1", Hours(Many(Noon.AddMonths(-11), 100, 32)));
        await Write("hours-2026-02.v1", Hours(Many(Noon.AddMonths(-10), 100, 32)));
    }

    // Another thermi holds the lock past the second a roll-up waits for it, each wait on the fake clock: the hour is left for
    // the next roll-up.
    private async Task WaitsOutTheLockAsync(ArchiveStore store)
    {
        using (new FileStream(Path.Combine(_folder, "history.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var rolling = store.UnderLockAsync(store.RollUp, TestContext.Current.CancellationToken);
            for (var step = 0; step < 100_000 && !rolling.IsCompleted; step++)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(50));
                await Task.Yield();
            }

            Assert.True(rolling.IsCompleted);
            Assert.False(await rolling);
        }

        Assert.Empty(store.Read(Noon, Noon.AddHours(1)).Hours);
    }

    private static async Task UpkeepAsync(ArchiveStore store) =>
        Assert.True(await store.UnderLockAsync(() => { store.RollUp(); store.Drop(); }, TestContext.Current.CancellationToken));

    // November's hours, of the 23rd to the 30th in turn, cut in the middle of the 28th's, whose minutes are kept, as a crash leaves a file.
    private void CutInNovember()
    {
        var hour = ArchiveFormat.Append(Record(Noon, 1), [Cpu]).Length;
        using var file = new FileStream(Path.Combine(_folder, "hours-2026-11.v1"), FileMode.Open, FileAccess.Write);
        file.SetLength(file.Length - (2 * hour) - (hour / 2));
    }

    private List<string> Names() => [.. Directory.GetFiles(_folder, "*.v1").Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];

    private Task Write(string name, byte[] bytes) => File.WriteAllBytesAsync(Path.Combine(_folder, name), bytes, TestContext.Current.CancellationToken);

    private static byte[] Hours(ArchiveRecord hour) => [.. ArchiveFormat.Header(ArchivePeriod.Hour), .. ArchiveFormat.Append(hour, [])];

    private static byte[] Damaged(byte[] file, string damage) => damage switch
    {
        "cut" => file[..^10],
        "crc" => Flipped(file, file.Length - 40),
        "length" => [.. file, .. LongCatalog()],
        "catalog" => [.. Minutes([60]), .. HugeCatalog()],
        _ => file,
    };

    // A catalog past 1 MB, whole and with a right CRC, then a minute that names a series of it.
    private static byte[] LongCatalog()
    {
        var wide = Many(Noon.AddMinutes(3), ArchiveFormat.MostSeries - 1, ArchiveFormat.MostId);
        var others = wide.Summaries.Keys.Where(series => series != Cpu).ToList();
        return [.. CatalogBlock(others), .. ArchiveFormat.Append(wide, [Cpu, .. others])];
    }

    // What is beside the file: another session's minute of the same time, which the reader merges with the first by their
    // readings, beside its whole day of yesterday, of 400 series, which read whole takes twice the upkeep's room, whose hours
    // are rolled up already in a month of hours full up to then; or files a person or a program could leave.
    private void Beside(string damage)
    {
        if (damage == "session")
        {
            File.WriteAllBytes(Path.Combine(_folder, "minutes-2026-12-01-bbbb.v1"), Minutes([90]));
            var yesterday = Enumerable.Range(0, 24 * 60).Select(minute => Many(Noon.AddHours(-36).AddMinutes(minute), 399, 32)).ToList();
            var before = Enumerable.Range(0, 29 * 24).Select(hour => Many(Noon.AddHours(-36 - (29 * 24) + hour), 399, 32));
            File.WriteAllBytes(Path.Combine(_folder, "minutes-2026-11-30-bbbb.v1"), ArchiveFormat.Rewritten(ArchivePeriod.Minute, [], yesterday));
            var month = ArchiveFormat.Rewritten(ArchivePeriod.Hour, [], [.. before, .. ArchiveRollUp.Due(yesterday, Noon)]);
            File.WriteAllBytes(Path.Combine(_folder, "hours-2026-11.v1"), month);
        }
        else if (damage is "crafted" or "cleared")
        {
            Crafted(damage == "cleared" ? DateTimeOffset.MaxValue.ToUnixTimeSeconds() : 999_999_999_999);
        }
    }

    // A session's minutes, with a series the first lacks in the later two: after the second, a write cut short by a crash,
    // then a third, which a value past a float's range rides on; or after the first a write refused, as by a file a program
    // made read-only a moment, then a minute of as many series as a file holds, with the longest ids.
    private static void Appended(ArchiveStore store, string path, string damage)
    {
        var session = new SessionFile();
        store.AppendMinute(Record(Noon, 60), "aaaa", session);
        if (damage == "torn")
        {
            store.AppendMinute(Record(Noon.AddMinutes(1), 61, 1), "aaaa", session);
            File.AppendAllBytes(path, [40, 0, 0]);
            store.AppendMinute(Record(Noon.AddMinutes(2), 62, 1e300), "aaaa", session);
            return;
        }

        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.Throws<UnauthorizedAccessException>(() => store.AppendMinute(Record(Noon.AddMinutes(1), 61, 1), "aaaa", session));
        File.SetAttributes(path, FileAttributes.Normal);
        store.AppendMinute(Many(Noon.AddMinutes(2), ArchiveFormat.MostSeries - 2, ArchiveFormat.MostId), "aaaa", session);
    }

    // Files a person or a program could leave in the folder: names too short for a date or with one past what a month
    // adds to, a clear's time, past any date or at the last there is, a minute near the last date, a month's hours whose
    // catalog names a series twice, and a file of minutes longer than thermi writes, of the last day, which a clear's is.
    private void Crafted(long cleared)
    {
        using (var huge = File.Create(Path.Combine(_folder, "minutes-9999-12-31-dddd.v1")))
        {
            huge.Write(ArchiveFormat.Header(ArchivePeriod.Minute));
            huge.SetLength(ArchiveFormat.LongestFile + 1);
        }

        File.WriteAllBytes(Path.Combine(_folder, "minutes-x.v1"), [1]);
        File.WriteAllBytes(Path.Combine(_folder, "hours-9999-12.v1"), ArchiveFormat.Header(ArchivePeriod.Hour));
        File.WriteAllText(Path.Combine(_folder, "cleared"), cleared.ToString(CultureInfo.InvariantCulture));
        byte[] last = [.. ArchiveFormat.Header(ArchivePeriod.Minute), .. ArchiveFormat.Append(Record(DateTimeOffset.MaxValue.AddMinutes(-30), 99), [])];
        File.WriteAllBytes(Path.Combine(_folder, "minutes-2026-12-01-cccc.v1"), last);
        File.WriteAllBytes(Path.Combine(_folder, "hours-2026-12.v1"), ArchiveFormat.Rewritten(ArchivePeriod.Hour, [Cpu, Cpu], []));
    }

    private static ArchiveRecord Record(DateTimeOffset start, double value, double? other = null)
    {
        var summaries = new Dictionary<Series, Summary> { [Cpu] = Summary.Of(value) };
        if (other is { } more)
        {
            summaries[new Series("gpu.load", SensorKind.Load)] = Summary.Of(more);
        }

        return new(start, summaries);
    }

    // A minute of the CPU's 63 and of count series more, each with an id of idLength bytes.
    private static ArchiveRecord Many(DateTimeOffset start, int count, int idLength)
    {
        var many = Enumerable.Range(0, count).Select(each => new Series($"/{each:D5}".PadRight(idLength, 's'), SensorKind.Load)).Append(Cpu);
        return new ArchiveRecord(start, many.ToDictionary(series => series, series => Summary.Of(series == Cpu ? 63 : 1)));
    }

    private static byte[] Minutes(int[] values, DateTimeOffset? day = null)
    {
        var catalog = new List<Series>();
        var bytes = new List<byte>(ArchiveFormat.Header(ArchivePeriod.Minute));
        for (var minute = 0; minute < values.Length; minute++)
        {
            bytes.AddRange(ArchiveFormat.Append(Record((day ?? Noon).AddMinutes(minute), values[minute]), catalog));
        }

        return [.. bytes];
    }

    private static byte[] Flipped(byte[] file, int at)
    {
        var copy = file.ToArray();
        copy[at] ^= 0xFF;
        return copy;
    }

    // A minute naming more series than a file may hold beside the one it holds, its catalog well formed and with a right CRC.
    private static byte[] HugeCatalog()
    {
        var many = Enumerable.Range(0, ArchiveFormat.MostSeries).Select(each => new Series($"/s/{each}", SensorKind.Load)).Append(Cpu);
        return ArchiveFormat.Append(new ArchiveRecord(Noon.AddMinutes(1), many.ToDictionary(series => series, _ => Summary.Of(99))), []);
    }

    // One catalog block of every series, as the format lays it out, which no writer of thermi's makes past the longest block.
    private static byte[] CatalogBlock(List<Series> series)
    {
        var body = new List<byte> { 1 };
        body.AddRange(Little((ushort)series.Count));
        foreach (var each in series)
        {
            var id = Encoding.UTF8.GetBytes(each.Id);
            body.AddRange(Little((ushort)id.Length));
            body.AddRange(id);
            body.Add((byte)each.Kind);
        }

        var length = new byte[4];
        var crc = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, body.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(crc, Crc32([.. body]));
        return [.. length, .. body, .. crc];
    }

    private static byte[] Little(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return bytes;
    }

    // CRC-32 as zip computes it, bit by bit.
    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var each in bytes)
        {
            crc ^= each;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
