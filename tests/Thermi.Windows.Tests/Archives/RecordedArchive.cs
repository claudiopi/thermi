using Microsoft.Extensions.Time.Testing;
using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Sensors;

namespace Thermi.Windows.Tests.Archives;

/// <summary>
/// A history of the author's PC as thermi writes it, over the ten UTC days up to a clock's now: each minute the PC was on,
/// from 8:00 to 20:00 UTC but for the afternoon two days before, two readings of the snapshots recorded as administrator,
/// each in turn, so a minute's lowest, average and highest differ; then its hours rolled up and the minutes past seven
/// days dropped, as thermi does each hour. Only the metrics and the CPU's temperatures are kept, which keeps it small; both
/// test projects build it, once each, and copy it for a test that clears it.
/// </summary>
internal static class RecordedArchive
{
    private static readonly string[] Recordings = [TestRecordings.Admin, TestRecordings.NetDisk, TestRecordings.AdminVoltages];
    private static readonly Dictionary<DateTimeOffset, Task<string>> Written = [];
    private static readonly Lock Writing = new();

    /// <summary>The day the PC was off in the afternoon, from 12:00 to 16:00 UTC, counted back from now's.</summary>
    public const int OffDaysAgo = 2;

    /// <summary>The folder of the history written up to <paramref name="now"/>, which no test may change.</summary>
    public static Task<string> Folder(DateTimeOffset now)
    {
        lock (Writing)
        {
            if (!Written.TryGetValue(now, out var folder))
            {
                folder = Task.Run(() => Write(Path.Combine(AppContext.BaseDirectory, "histories", Guid.NewGuid().ToString("N")), now));
                Written[now] = folder;
            }

            return folder;
        }
    }

    /// <summary>A copy of the history written up to <paramref name="now"/> in <paramref name="folder"/>, which a test may clear.</summary>
    public static async Task CopyTo(string folder, DateTimeOffset now)
    {
        var from = await Folder(now);
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }
    }

    private static async Task<string> Write(string folder, DateTimeOffset now)
    {
        Directory.CreateDirectory(folder);
        var readings = Recordings.Select(name => MinuteBook.ReadingsOf(TestRecordings.Read(name)).Where(each => Kept(each.Series.Id)).ToList()).ToList();
        var first = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddDays(-9);
        var clock = new FakeTimeProvider(first);
        var store = new ArchiveStore(folder, clock);
        var minutes = Enumerable.Range(0, (int)((ArchiveSpan.StartOf(now, ArchiveSpan.Minute) - first) / ArchiveSpan.Minute))
            .Select(minute => first.AddMinutes(minute)).Where(minute => On(minute, now));
        Replay(store, clock, minutes.SelectMany(minute => new[] { minute.AddSeconds(10), minute.AddSeconds(40) }), readings);
        clock.SetUtcNow(now);
        Assert.True(await store.UnderLockAsync(() => { store.RollUp(); store.Drop(); }, CancellationToken.None));
        return folder;
    }

    /// <summary>
    /// Each reading in turn at each of <paramref name="instants"/>, through thermi's minute book into
    /// <paramref name="store"/>, the last minute too, as one session writes them.
    /// </summary>
    public static void Replay(
        ArchiveStore store, FakeTimeProvider clock, IEnumerable<DateTimeOffset> instants, IReadOnlyList<IEnumerable<(Series Series, double Value)>> readings)
    {
        var book = new MinuteBook(clock);
        var file = new SessionFile();
        var turn = 0;
        foreach (var instant in instants)
        {
            clock.SetUtcNow(instant);
            if (book.Add(readings[turn++ % readings.Count]) is { } closed)
            {
                store.AppendMinute(closed, "recorded", file);
            }
        }

        if (book.End() is { } last)
        {
            store.AppendMinute(last, "recorded", file);
        }
    }

    private static bool Kept(string id) => Metrics.Find(id) is not null || id.StartsWith("/amdcpu/0/temperature/", StringComparison.Ordinal);

    private static bool On(DateTimeOffset minute, DateTimeOffset now) =>
        minute.Hour is >= 8 and < 20
        && !(minute.UtcDateTime.Date == now.UtcDateTime.Date.AddDays(-OffDaysAgo) && minute.Hour is >= 12 and < 16);
}
