using Microsoft.Extensions.Time.Testing;
using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Games;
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

    private static readonly Lazy<List<List<(Series Series, double Value)>>> Readings = new(() =>
        [.. Recordings.Select(name => MinuteBook.ReadingsOf(TestRecordings.Read(name)).Where(each => Kept(each.Series.Id)).ToList())]);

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

    /// <summary>
    /// Games played in the days up to <paramref name="now"/>, made up, appended to <paramref name="folder"/> as thermi appends
    /// each session as it ends: one with every number read, one from a service that sends no lows on a GPU that reads no
    /// power, and a short one.
    /// </summary>
    public static void WriteGames(string folder, DateTimeOffset now)
    {
        var day = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        static GameSession Played(string game, string program, DateTimeOffset start, int minutes, double fps, double longest)
        {
            return new(game, program, start, start.AddMinutes(minutes), minutes * 60, fps, longest);
        }

        GameSession[] sessions =
        [
            Played("Hades II", "Hades2.exe", day.AddDays(-4).AddHours(9).AddMinutes(12), 31, 143.6, 22.4) with
            {
                OnePercentLow = 98.1, CpuTemperature = 66.3, GpuTemperature = 58, CpuPower = 61.2, GpuPower = 104.5,
            },
            Played("Zwift", "ZwiftApp.exe", day.AddDays(-2).AddHours(17).AddMinutes(45), 67, 59.9, 48.7) with
            {
                CpuTemperature = 71.4, GpuTemperature = 64.2, CpuPower = 78.9,
            },
            Played("Cyberpunk 2077", "Cyberpunk2077.exe", day.AddDays(-1).AddHours(19).AddMinutes(2), 92, 87.4, 41.2) with
            {
                OnePercentLow = 52.8, CpuTemperature = 78.5, GpuTemperature = 71, CpuPower = 96.2, GpuPower = 168.4,
            },
        ];
        foreach (var session in sessions)
        {
            GameFiles.Append(folder, session);
        }
    }

    /// <summary>
    /// Each reading of <paramref name="series"/> the history written up to <paramref name="now"/> was given, and when, as the
    /// snapshots hold it: what a test expects back from the files, read by none of thermi's code.
    /// </summary>
    public static IEnumerable<(DateTimeOffset At, double Value)> Given(DateTimeOffset now, string series)
    {
        double? valueOf(int turn)
        {
            return Readings.Value[turn % Readings.Value.Count].Where(each => each.Series.Id == series).Select(each => (double?)each.Value).FirstOrDefault();
        }

        return Instants(now).Select((at, turn) => (At: at, Value: valueOf(turn)))
            .Where(each => each.Value is not null)
            .Select(each => (each.At, each.Value!.Value));
    }

    private static async Task<string> Write(string folder, DateTimeOffset now)
    {
        Directory.CreateDirectory(folder);
        var clock = new FakeTimeProvider(First(now));
        var store = new ArchiveStore(folder, clock);
        Replay(store, clock, Instants(now), Readings.Value);
        clock.SetUtcNow(now);

        // Each hour's upkeep drops one day of minutes past their week, and two are.
        for (var hour = 0; hour < 2; hour++)
        {
            Assert.True(await store.UnderLockAsync(() => { store.RollUp(); store.Drop(); }, CancellationToken.None));
        }

        return folder;
    }

    private static DateTimeOffset First(DateTimeOffset now) => new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).AddDays(-9);

    // The 10th and the 40th second of each minute the PC was on, up to the minute in progress at now.
    private static IEnumerable<DateTimeOffset> Instants(DateTimeOffset now) =>
        Enumerable.Range(0, (int)((now - First(now)).Ticks / TimeSpan.TicksPerMinute))
            .Select(minute => First(now).AddMinutes(minute))
            .Where(minute => On(minute, now))
            .SelectMany(minute => new[] { minute.AddSeconds(10), minute.AddSeconds(40) });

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
