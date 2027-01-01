using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Archive;
using Thermi.App.Sensors;
using Thermi.Core.Archive;
using Thermi.Core.Frames;
using Thermi.Core.Games;
using Thermi.Core.Look;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

namespace Thermi.Tests.Acceptance;

// A session summed from Zwift's recorded presents, and the overlay's feed and recorder keeping the game it played.
public sealed partial class GameSessionTests
{
    private const int Zwift = 63632;

    // Zwift's 8 s ride, again and again for 96 s, as the frame tally tells each second, with a load of 10 s from 40 s with no
    // frames, as the service keeps a game 5 s at 0 FPS and tells it again after 3 s of steady frames; a service of an earlier
    // version sends no lows; and a GPU may read no power. The session's average FPS is its frames over its seconds played,
    // the load's at 0 included, its 1 % low each second's weighted by its frames, its longest frame the longest second's.
    [Theory] // Rows: a load, and each reading a PC may lack.
    [InlineData("a load at 0 FPS")]
    [InlineData("a service that sends no lows")]
    [InlineData("a GPU that reads no power")]
    public void AGameSessionIsSummed(string ride)
    {
        var book = new GameBook(_clock);
        var desktop = TestRecordings.Read(TestRecordings.Admin);
        var seconds = new List<Dictionary<string, double>>();
        var at = 0;
        foreach (var second in Seconds(ride == "a load at 0 FPS"))
        {
            // The PC warms and draws more as the ride goes on, so its highest and average differ.
            var warming = at++ % 10;
            var rates = ride == "a service that sends no lows"
                ? [.. second.Select(rate => rate with { OnePercentLow = null, PointOnePercentLow = null })]
                : second;
            var front = GameSensors.RateOf(rates, Zwift)?.Process;
            var snapshot = GameSensors.With(desktop with { Sensors = [.. desktop.Sensors, .. FrameSlots.Of(rates)] }, front);
            var readings = MinuteBook.ReadingsOf(snapshot)
                .Where(reading => ride != "a GPU that reads no power" || reading.Series.Id != Metrics.GpuPower.Id)
                .Select(reading => reading.Series.Kind is SensorKind.Temperature or SensorKind.Power
                    ? reading with { Value = reading.Value + warming }
                    : reading)
                .ToList();
            _clock.Advance(TimeSpan.FromSeconds(1));
            book.Add(front is null ? null : Played with { Process = Zwift }, readings, _ => true);
            if (front is not null)
            {
                seconds.Add(readings.GroupBy(reading => reading.Series.Id).ToDictionary(group => group.Key, group => group.First().Value));
            }
        }

        var session = book.End()!;
        static double Of(Dictionary<string, double> second, Metric metric)
        {
            return second.GetValueOrDefault(metric.Id);
        }

        var frames = seconds.Sum(second => Of(second, Metrics.Fps));
        Assert.Equal(seconds.Count, session.Played);
        Assert.Equal(Math.Round(frames / seconds.Count, 1), session.Fps);
        var low = Math.Round(seconds.Sum(second => Of(second, Metrics.OnePercentLow) * Of(second, Metrics.Fps)) / frames, 1);
        Assert.Equal(ride == "a service that sends no lows" ? null : low, session.OnePercentLow);
        Assert.Equal(Math.Round(seconds.Max(second => Of(second, Metrics.FrameTime)), 1), session.LongestFrame);
        Assert.Equal(Math.Round(seconds.Max(second => Of(second, Metrics.CpuTemperature)), 1), session.CpuTemperature);
        Assert.Equal(Math.Round(seconds.Max(second => Of(second, Metrics.GpuTemperature)), 1), session.GpuTemperature);
        Assert.Equal(Math.Round(seconds.Average(second => Of(second, Metrics.CpuPower)), 1), session.CpuPower);
        var power = Math.Round(seconds.Average(second => Of(second, Metrics.GpuPower)), 1);
        Assert.Equal(ride == "a GPU that reads no power" ? null : power, session.GpuPower);
        Assert.Equal(ride == "a load at 0 FPS", seconds.Exists(second => Of(second, Metrics.Fps) == 0));

        // A load's wait reads as the second or more it was, never as the frame time it is capped at.
        var format = new ValueFormat(Texts.English, CultureInfo.InvariantCulture);
        var longest = GameViews.Of([session], on: true, format, TimeZoneInfo.Utc, _clock.GetUtcNow()).Sessions[0].Facts[0].Value;
        var said = ride == "a load at 0 FPS"
            ? Texts.English.Of(WindowText.FrameASecondOrMore)
            : ReadingFormatter.Format(SensorKind.FrameTime, session.LongestFrame, format);
        Assert.Equal(said, longest);
    }

    // The overlay's feed picks the game from the frame slots and the apps a stand-in for the desktop tells, a game in a Steam
    // library that fills its monitor, and the recorder keeps its session once its process ends, as the service stopped
    // reading frames; while no game plays it appends nothing, and while frames go unread no second is played.
    [Fact]
    public async Task TheOverlayKeepsTheGameItPlayed()
    {
        var inner = new SetFeed();
        var feed = new GameFeed(inner) { Apps = new SteamGame() };
        var running = true;
        var store = new ArchiveStore(_folder, _clock);
        var config = new ThermiConfig();
        await using (var recorder = new ArchiveRecorder(store, _clock, NullLogger.Instance, raised: false) { Played = () => feed.Played, Runs = _ => running })
        {
            var desktop = TestRecordings.Read(TestRecordings.Admin);
            void Second(FrameRate[]? rates)
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
                inner.Latest = desktop with { Sensors = [.. desktop.Sensors, .. FrameSlots.Of(rates)] };
                recorder.Record(config, feed.Latest);
            }

            for (var second = 0; second < 30; second++)
            {
                Second([]);
            }

            Assert.Empty(Directory.EnumerateFiles(_folder, GameFiles.Prefix + "*"));
            for (var second = 0; second < 2 * GameBook.Shortest; second++)
            {
                Second([new FrameRate(Game, 1, 144, 8.3, 120)]);
            }

            for (var second = 0; second < 10; second++)
            {
                Second(null);
            }

            running = false;
            Second(null);
        }

        var session = Assert.Single(GameFiles.Read(_folder, Start, _clock.GetUtcNow(), null));
        Assert.Equal(("Elden Ring", "eldenring.exe", 2 * GameBook.Shortest, 144.0), (session.Game, session.Program, session.Played, session.Fps));
    }

    // Zwift's ride replayed through the tally as the service closes each second, its presents again every 8 s.
    private static IEnumerable<IReadOnlyList<FrameRate>> Seconds(bool load)
    {
        var ride = TestFiles.Presents(TestRecordings.ZwiftFrames).Where(present => present.Process == Zwift).ToList();
        var lap = Math.Ceiling(ride.Max(present => present.At) / 1000) * 1000;
        var presents = Enumerable.Range(0, 12).SelectMany(each => ride.Select(present => present with { At = present.At + (each * lap) }))
            .Where(present => !load || present.At is < 40_000 or >= 50_000).OrderBy(present => present.At).ToList();
        var tally = new FrameTally();
        for (var close = 1000.0; close <= presents[^1].At; close += 1000)
        {
            foreach (var present in presents.Where(present => present.At > close - 1000 && present.At <= close))
            {
                tally.Add(present);
            }

            yield return tally.Close(close);
        }
    }

    private sealed class SetFeed : ISensorFeed
    {
#pragma warning disable CS0067 // Nothing listens: the test hands the recorder each reading itself.
        public event EventHandler? Received;
#pragma warning restore CS0067

        public Snapshot? Latest { get; set; }

        public ServiceState State => ServiceState.Running;

        public bool PipeDenied => false;

        public Task RunAsync(CancellationToken stop) => Task.CompletedTask;
    }

    // A game in Steam's library on Linux, alone on a monitor it fills, in front.
    private sealed class SteamGame : IFrontApps
    {
        public FrameBlock? Blocked => null;

        public FrontWindow? Front() => new(Game, 1, Fills: true);

        public IReadOnlyList<AppWindow> Windows(FrameRate rate) => [new AppWindow(1, Fills: true, Own: true)];

        public AppName NameOf(FrameRate rate) =>
            new("eldenring.exe", KnownGame: true, GameLibraries.FolderOf("/home/someone/.steam/steam/steamapps/common/Elden Ring/Game/eldenring.exe"));
    }
}
