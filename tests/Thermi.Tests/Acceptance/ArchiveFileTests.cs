using System.Buffers.Binary;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Sensors;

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

    // A day's file of three minutes, then what is done to it, and the minutes a reader takes from it.
    [Theory] // Rows: a kind of damage each, and a file a second session wrote beside it.
    [InlineData("cut", "60 61")]
    [InlineData("crc", "60")]
    [InlineData("length", "60 61 62")]
    [InlineData("catalog", "60")]
    [InlineData("version", "")]
    [InlineData("session", "60 61 62")]
    public void AnArchiveCutShortLosesOnlyItsTail(string damage, string kept)
    {
        var file = Minutes([60, 61, 62]);
        var path = Path.Combine(_folder, damage == "version" ? "minutes-2026-12-01-aaaa.v2" : "minutes-2026-12-01-aaaa.v1");
        File.WriteAllBytes(path, damage switch
        {
            "cut" => file[..^10],
            "crc" => Flipped(file, file.Length - 40),
            "length" => [.. file, .. Length(int.MaxValue), 1, 2, 3],
            "catalog" => [.. Minutes([60]), .. HugeCatalog()],
            _ => file,
        });
        if (damage == "session")
        {
            // Another session's minute of the same time: the reader merges it with the first by their readings.
            File.WriteAllBytes(Path.Combine(_folder, "minutes-2026-12-01-bbbb.v1"), Minutes([90]));
        }

        var (minutes, _) = new ArchiveStore(_folder, _clock).Read(Noon, Noon.AddHours(1));
        var spans = ArchiveSpan.Read(minutes, [], Noon, Noon.AddHours(1), ArchiveSpan.Minute);
        Assert.Equal(kept, string.Join(' ', spans.Where(span => span.Series == Cpu).SelectMany(span => span.Periods).Select(period => period.Summary.Min)));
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

    [Fact]
    public async Task TheArchiveKeepsItsDaysWithinItsSize()
    {
        // Ten days of minutes, the oldest three past their week and never rolled up, and hours past their 400 days.
        for (var day = 0; day < 10; day++)
        {
            var date = Noon.AddDays(-day);
            var path = Path.Combine(_folder, $"minutes-{date:yyyy-MM-dd}-aaaa.v1");
            await File.WriteAllBytesAsync(path, Minutes([50 + day], date), TestContext.Current.CancellationToken);
        }

        byte[] old = [.. ArchiveFormat.Header(ArchivePeriod.Hour), .. ArchiveFormat.Append(Record(Noon.AddDays(-450), 40), [])];
        await File.WriteAllBytesAsync(Path.Combine(_folder, "hours-2025-09.v1"), old, TestContext.Current.CancellationToken);
        var size = new FileInfo(Directory.GetFiles(_folder, "minutes-*")[0]).Length;
        var store = new ArchiveStore(_folder, _clock, minutesBytes: size * 5);

        Assert.True(await store.UnderLockAsync(() => { store.RollUp(); store.Drop(); }, TestContext.Current.CancellationToken));

        var (minutes, hours) = store.Read(Noon.AddDays(-500), _clock.GetUtcNow());
        Assert.Equal([50, 51, 52, 53, 54], minutes.Select(minute => (int)minute.Summaries[Cpu].Min).Order());
        var rolled = hours.Where(hour => hour.Start < Noon).Select(hour => hour.Summaries[Cpu].Min).Order();
        Assert.Equal(Enumerable.Range(51, 9).Select(value => (double)value), rolled);
        Assert.DoesNotContain(Directory.GetFiles(_folder), file => file.EndsWith("hours-2025-09.v1", StringComparison.Ordinal));
    }

    private static ArchiveRecord Record(DateTimeOffset start, double value) => new(start, new Dictionary<Series, Summary> { [Cpu] = Summary.Of(value) });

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

    private static byte[] Length(int length)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, length);
        return bytes;
    }

    // A minute naming more series than a file may hold beside the one it holds, its catalog well formed and with a right CRC.
    private static byte[] HugeCatalog()
    {
        var many = Enumerable.Range(0, ArchiveFormat.MostSeries).Select(each => new Series($"/s/{each}", SensorKind.Load)).Append(Cpu);
        return ArchiveFormat.Append(new ArchiveRecord(Noon.AddMinutes(1), many.ToDictionary(series => series, _ => Summary.Of(99))), []);
    }
}
