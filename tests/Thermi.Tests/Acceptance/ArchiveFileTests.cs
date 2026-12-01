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
    // upkeep has run. Appended by a writer, a write cut short or refused costs only its own minute, and a value past a
    // float's range only itself.
    [Theory] // Rows: a kind of damage each, a file a second session wrote beside it, an append torn and refused, and crafted files.
    [InlineData("cut", "60 61")]
    [InlineData("crc", "60")]
    [InlineData("length", "60 61 62")]
    [InlineData("catalog", "60")]
    [InlineData("version", "")]
    [InlineData("session", "60 61 62")]
    [InlineData("torn", "60 61 62")]
    [InlineData("refused", "60 62")]
    [InlineData("crafted", "60 61 62")]
    public async Task AnArchiveCutShortLosesOnlyItsTail(string damage, string kept)
    {
        var file = Minutes([60, 61, 62]);
        var path = Path.Combine(_folder, damage == "version" ? "minutes-2026-12-01-aaaa.v2" : "minutes-2026-12-01-aaaa.v1");
        var store = new ArchiveStore(_folder, _clock);
        if (damage is "torn" or "refused")
        {
            Appended(store, path, damage);
        }
        else
        {
            await File.WriteAllBytesAsync(path, damage switch
            {
                "cut" => file[..^10],
                "crc" => Flipped(file, file.Length - 40),

                // A catalog past 1 MB, whole and with a right CRC, then a minute that names a series of it.
                "length" => [.. file, .. ArchiveFormat.Append(Many(Noon.AddMinutes(3), ArchiveFormat.MostSeries - 1, ArchiveFormat.MostId), [Cpu])],
                "catalog" => [.. Minutes([60]), .. HugeCatalog()],
                _ => file,
            }, TestContext.Current.CancellationToken);
        }

        if (damage == "session")
        {
            // Another session's minute of the same time: the reader merges it with the first by their readings.
            await Write("minutes-2026-12-01-bbbb.v1", Minutes([90]));
        }
        else if (damage == "crafted")
        {
            Crafted();
        }

        _clock.SetUtcNow(Noon.AddHours(1).AddMinutes(5));
        Assert.True(await store.UnderLockAsync(() => { store.RollUp(); store.Drop(); }, TestContext.Current.CancellationToken));

        var (minutes, hours) = store.Read(Noon, Noon.AddHours(1));
        var spans = ArchiveSpan.Read(minutes, [], Noon, Noon.AddHours(1), ArchiveSpan.Minute);
        Assert.Equal(kept, string.Join(' ', spans.Where(span => span.Series == Cpu).SelectMany(span => span.Periods).Select(period => period.Summary.Min)));
        Assert.Equal(kept.Length > 0 ? [Noon] : [], hours.Select(hour => hour.Start));
        if (damage == "session")
        {
            Assert.Equal(new Summary(60, 75, 90, 2), spans.Single(span => span.Series == Cpu).Periods[0].Summary);
        }
    }

    [Fact]
    public async Task AnHourWaitsWhileAnotherHoldsTheLock()
    {
        await File.WriteAllBytesAsync(Path.Combine(_folder, "minutes-2026-12-01-aaaa.v1"), Minutes([60, 61]), TestContext.Current.CancellationToken);
        _clock.SetUtcNow(Noon.AddHours(1).AddMinutes(5));
        var store = new ArchiveStore(_folder, _clock);
        bool done;
        using (new FileStream(Path.Combine(_folder, "history.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var rolling = store.UnderLockAsync(store.RollUp, TestContext.Current.CancellationToken);
            // Each wait is on the fake clock, which moves until the second the roll-up waits for has passed.
            for (var step = 0; step < 100_000 && !rolling.IsCompleted; step++)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(50));
                await Task.Yield();
            }

            done = await rolling;
        }

        Assert.False(done);
        Assert.Empty(store.Read(Noon, Noon.AddHours(1)).Hours);
        Assert.True(await store.UnderLockAsync(store.RollUp, TestContext.Current.CancellationToken));
        Assert.Single(store.Read(Noon, Noon.AddHours(1)).Hours);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheArchiveKeepsItsDaysWithinItsSize(bool on)
    {
        // Ten days of minutes, the oldest three past their week and never rolled up; a minute and an hour a clock that ran
        // ahead dated tomorrow and later this month; hours past their 400 days; and two months of hours past their size.
        for (var day = 0; day < 10; day++)
        {
            var date = Noon.AddDays(-day);
            await Write($"minutes-{date:yyyy-MM-dd}-aaaa.v1", Minutes([50 + day], date));
        }

        await Write("minutes-2026-12-02-bbbb.v1", Minutes([49], Noon.AddDays(1)));
        await Write("hours-2026-12.v1", Hours(Record(Noon.AddDays(19), 48)));
        await Write("hours-2025-09.v1", Hours(Record(Noon.AddDays(-450), 40)));
        await Write("hours-2026-01.v1", Hours(Many(Noon.AddMonths(-11), 100, 32)));
        await Write("hours-2026-02.v1", Hours(Many(Noon.AddMonths(-10), 100, 32)));
        var size = new FileInfo(Directory.GetFiles(_folder, "minutes-*")[0]).Length;
        var month = new FileInfo(Path.Combine(_folder, "hours-2026-01.v1")).Length;
        var store = new ArchiveStore(_folder, _clock, minutesBytes: size * 6, hoursBytes: month * 3 / 2);

        // thermi starts, and an hour later the minutes of noon are rolled up, with the history on or off.
        var config = on ? new ThermiConfig() : new ThermiConfig { History = HistoryMode.Off };
        await using (var recorder = new ArchiveRecorder(store, _clock, NullLogger.Instance, raised: false))
        {
            recorder.Record(config, null);
            _clock.Advance(TimeSpan.FromHours(1));
            recorder.Record(config, null);
        }

        var (minutes, hours) = store.Read(Noon.AddDays(-500), _clock.GetUtcNow());
        Assert.Equal([50, 51, 52, 53, 54], minutes.Select(minute => (int)minute.Summaries[Cpu].Min).Order());
        var rolled = hours.Where(hour => hour.Start > Noon.AddDays(-10) && hour.Start <= Noon).Select(hour => hour.Summaries[Cpu].Min).Order();
        Assert.Equal(Enumerable.Range(50, 10).Select(value => (double)value), rolled);
        Assert.Equal(Noon, store.LastRecorded());
        string[] left = ["hours-2026-02.v1", "hours-2026-11.v1", "hours-2026-12.v1"];
        Assert.Equal(left, Directory.GetFiles(_folder, "hours-*").Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    private Task Write(string name, byte[] bytes) => File.WriteAllBytesAsync(Path.Combine(_folder, name), bytes, TestContext.Current.CancellationToken);

    private static byte[] Hours(ArchiveRecord hour) => [.. ArchiveFormat.Header(ArchivePeriod.Hour), .. ArchiveFormat.Append(hour, [])];

    // A session's minutes, with a series the first lacks in the later two: after the second, a write cut short by a crash,
    // or refused, as by a file a program made read-only a moment, then a third, which a value past a float's range rides on.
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
        store.AppendMinute(Record(Noon.AddMinutes(2), 62, 2), "aaaa", session);
    }

    // Files a person or a program could leave in the folder: names too short for a date or with one past what a month
    // adds to, a clear's time past any date, a minute near the last date there is, and a month's hours whose catalog names
    // a series twice.
    private void Crafted()
    {
        File.WriteAllBytes(Path.Combine(_folder, "minutes-x.v1"), [1]);
        File.WriteAllBytes(Path.Combine(_folder, "hours-9999-12.v1"), ArchiveFormat.Header(ArchivePeriod.Hour));
        File.WriteAllText(Path.Combine(_folder, "cleared"), "999999999999");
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
}
