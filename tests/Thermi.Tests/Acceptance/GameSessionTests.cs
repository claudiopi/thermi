using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Frames;
using Thermi.Core.Games;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// A summary of each game session (<c>docs/specs/020-game-sessions/spec.md</c>): when a session starts and ends, what it
/// sums of the game's frames and the PC, how the game is named, and how its files are kept beside the history.
/// </summary>
public sealed partial class GameSessionTests : IDisposable
{
    private const int Game = 4242;

    private static readonly DateTimeOffset Start = new(2026, 12, 10, 21, 0, 0, TimeSpan.Zero);

    private static readonly PlayedGame Played = new(Game, new AppName("Game.exe", KnownGame: true, "Some Game"));

    private readonly FakeTimeProvider _clock = new(Start);

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "games", Guid.NewGuid().ToString("N"));

    public GameSessionTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // A game played a while, then what ends its session; a gap shorter than 2 minutes, as a game minimized or loading, goes
    // on, its seconds not played. A session's start and end are the first and last seconds it was the game.
    [Theory] // Rows: each what ends a session, or leaves none; thermi's own end is the recorder's below.
    [InlineData("its process ended", 90, 90)]
    [InlineData("another process became the game", 90, 90)]
    [InlineData("2 minutes as no game after a shorter gap", 100, 129)]
    [InlineData("played under a minute", 0, 0)]
    public void AGameSessionEndsWithItsGame(string end, int played, int lasted)
    {
        var book = new GameBook(_clock);
        var runs = true;
        var sessions = new List<GameSession>();
        void Seconds(int count, PlayedGame? game)
        {
            for (var second = 0; second < count; second++)
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
                sessions.AddRange(new[] { book.Add(game, Readings(60, 20, 45), _ => runs) }.OfType<GameSession>());
            }
        }

        Seconds(end switch { "played under a minute" => 59, "2 minutes as no game after a shorter gap" => 70, _ => 90 }, Played);
        switch (end)
        {
            case "its process ended":
                runs = false;
                Seconds(1, null);
                break;
            case "another process became the game":
                Seconds(1, Played with { Process = Game + 1 });
                break;
            case "2 minutes as no game after a shorter gap":
                Seconds(29, null);
                Seconds(30, Played);
                Seconds(119, null);
                Assert.Empty(sessions);
                Seconds(1, null);
                break;
            default:
                sessions.AddRange(new[] { book.End() }.OfType<GameSession>());
                break;
        }

        if (played == 0)
        {
            Assert.Empty(sessions);
            return;
        }

        var session = Assert.Single(sessions);
        Assert.Equal((played, Start.AddSeconds(1), Start.AddSeconds(lasted)), (session.Played, session.Start, session.End));
    }

    // The game's name: its folder within a game library, on Windows or Linux, else its program's name without its extension.
    [Theory] // Rows: a library on each OS, a program in none, and one with no path.
    [InlineData(@"%ProgramFiles%\Epic Games\Fortnite\FortniteGame\Binaries\Win64\Fortnite.exe", "Fortnite.exe", "Fortnite")]
    [InlineData("~/.local/share/Steam/steamapps/common/ELDEN RING/Game/eldenring.exe", "eldenring.exe", "ELDEN RING")]
    [InlineData(@"%ProgramFiles%\VideoLAN\VLC\vlc.exe", "vlc.exe", "vlc")]
    [InlineData(null, "mpv", "mpv")]
    public void AGameIsNamedByItsFolder(string? path, string program, string named)
    {
        var book = new GameBook(_clock);
        var game = new PlayedGame(Game, new AppName(program, KnownGame: path is not null, GameLibraries.FolderOf(path)));
        for (var second = 0; second < GameBook.Shortest; second++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            book.Add(game, Readings(60, 20, 45), _ => true);
        }

        var session = book.End();
        Assert.Equal((named, program), (session?.Game, session?.Program));
    }

    // Sessions appended by the recorder and read back: with the history off none is; a line cut short, a file of another
    // version and what came before a clear are skipped; and a month past 400 days is dropped as the hours are.
    [Theory] // Rows: each a reason a session is not kept, or a file or line the reader or the clearing passes over.
    [InlineData("the history off", 0)]
    [InlineData("a line cut short", 1)]
    [InlineData("a file of another version", 1)]
    [InlineData("a clear", 0)]
    [InlineData("a month past 400 days", 1)]
    public async Task GameSessionsAreKeptWithTheHistory(string what, int read)
    {
        var store = new ArchiveStore(_folder, _clock);
        await using (var recorder = new ArchiveRecorder(store, _clock, NullLogger.Instance, raised: false) { Played = () => Played })
        {
            var config = new ThermiConfig { History = what == "the history off" ? HistoryMode.Off : HistoryMode.On };
            for (var second = 0; second < 2 * GameBook.Shortest; second++)
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
                recorder.Record(config, TestRecordings.Read(TestRecordings.Admin));
            }
        }

        var month = Path.Combine(_folder, GameFiles.NameOf(_clock.GetUtcNow()));
        var old = Path.Combine(_folder, "games-2025-09.v1.jsonl");
        switch (what)
        {
            case "a line cut short":
                await File.AppendAllTextAsync(month, """{"game":"Cut","program":"Cut.exe","start":"2026-12""", TestContext.Current.CancellationToken);
                break;
            case "a file of another version":
                File.Copy(month, Path.Combine(_folder, "games-2026-12.v2.jsonl"));
                break;
            case "a clear":
                Assert.True(await store.UnderLockAsync(store.Clear, TestContext.Current.CancellationToken));
                break;
            case "a month past 400 days":
                File.Copy(month, old);
                Assert.True(await store.UnderLockAsync(store.Drop, TestContext.Current.CancellationToken));
                break;
            default:
                break;
        }

        Assert.Equal(read, GameFiles.Read(_folder, Start, _clock.GetUtcNow(), store.ClearedAt()).Count());
        Assert.False(File.Exists(old));
    }

    // What the archive takes of a second of the PC and the game: the desktop's recording with the game's FPS, frame time and 1 % low.
    private static List<(Series Series, double Value)> Readings(double fps, double frameTime, double? low) =>
    [
        .. MinuteBook.ReadingsOf(TestRecordings.Read(TestRecordings.Admin)),
        (new Series(Metrics.Fps.Id, SensorKind.FrameRate), fps),
        (new Series(Metrics.FrameTime.Id, SensorKind.FrameTime), frameTime),
        .. low is { } value ? [(new Series(Metrics.OnePercentLow.Id, SensorKind.FrameRate), value)] : Array.Empty<(Series, double)>(),
    ];
}
