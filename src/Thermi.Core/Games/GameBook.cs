using Thermi.Core.Archive;
using Thermi.Core.Sensors;

namespace Thermi.Core.Games;

/// <summary>
/// The game's session in progress, on the injected clock, fed each reading with the game picked and what the archive takes
/// of it (<see cref="MinuteBook.ReadingsOf"/>). A session is one process as the game: it ends when that process ends, when
/// another becomes the game, after <see cref="Away"/> as no game, or as the recording ends; it goes on through a shorter
/// gap, whose seconds are not played. One played less than <see cref="Shortest"/> seconds is not kept.
/// </summary>
public sealed class GameBook(TimeProvider time)
{
    /// <summary>How long a game may be no game, minimized or loading past the service's 5 s, before its session ends.</summary>
    public static readonly TimeSpan Away = TimeSpan.FromMinutes(2);

    /// <summary>The fewest seconds played a session is kept for: fewer is a launcher's splash or a game closed at once.</summary>
    public const int Shortest = 60;

    private Tally? _open;

    /// <summary>
    /// One reading: <paramref name="game"/> the game picked, or null for none, and <paramref name="readings"/> what the archive
    /// takes of the snapshot. <paramref name="runs"/> says whether a process still runs, asked only while the game is away.
    /// Gives the session this ended, if any.
    /// </summary>
    public GameSession? Add(PlayedGame? game, IReadOnlyCollection<(Series Series, double Value)> readings, Func<int, bool> runs)
    {
        ArgumentNullException.ThrowIfNull(readings);
        if (game is not { Name.Program: { } program } played)
        {
            _open?.Leave();
            return Tick(runs);
        }

        var ended = _open is { } open && open.Process != played.Process ? Close() : null;
        var now = time.GetUtcNow();
        _open ??= new Tally(played.Process, played.Name.Folder ?? Path.GetFileNameWithoutExtension(program), program, now);
        _open.Add(readings, now);
        return ended;
    }

    /// <summary>
    /// The session in progress, ended once it was no game for <see cref="Away"/>, or once its process ended, which is asked
    /// only while it is no game.
    /// </summary>
    public GameSession? Tick(Func<int, bool> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        return _open is { } open && (time.GetUtcNow() - open.Last >= Away || (open.Gone && !runs(open.Process))) ? Close() : null;
    }

    /// <summary>The session in progress, ended now, as the recording ends.</summary>
    public GameSession? End() => Close();

    /// <summary>Drops the session in progress, as the history turned off or settings not known do.</summary>
    public void Forget() => _open = null;

    private GameSession? Close()
    {
        var session = _open?.Session();
        _open = null;
        return session;
    }

    // A second's frames, its 1 % low weighted by them, and the PC's highest temperatures and summed powers, kept as sums.
    private sealed class Tally(int process, string game, string program, DateTimeOffset start)
    {
        private readonly Dictionary<string, (double Highest, double Sum, int Count)> _metrics = [];
        private int _played;
        private double _frames;
        private double _weightedLows;
        private bool _lowsMissing;
        private double _longest;

        public int Process => process;

        public DateTimeOffset Last { get; private set; } = DateTimeOffset.MinValue;

        /// <summary>Whether the last reading had another game or none.</summary>
        public bool Gone { get; private set; }

        public void Leave() => Gone = true;

        public void Add(IReadOnlyCollection<(Series Series, double Value)> readings, DateTimeOffset now)
        {
            Gone = false;
            var read = readings.Where(reading => Kept(reading.Series.Id)).GroupBy(reading => reading.Series.Id)
                .ToDictionary(group => group.Key, group => group.First().Value);
            var fps = read.GetValueOrDefault(Metrics.Fps.Id);
            _played++;
            _frames += fps;
            Last = now;
            _longest = Math.Max(_longest, read.GetValueOrDefault(Metrics.FrameTime.Id));
            if (fps > 0)
            {
                _lowsMissing |= !read.TryGetValue(Metrics.OnePercentLow.Id, out var low);
                _weightedLows += low * fps;
            }

            foreach (var (id, value) in read)
            {
                var was = _metrics.GetValueOrDefault(id, (double.MinValue, 0, 0));
                _metrics[id] = (Math.Max(was.Highest, value), was.Sum + value, was.Count + 1);
            }
        }

        public GameSession? Session() => _played < Shortest
            ? null
            : new GameSession(game, program, start, Last, _played, Rounded(_frames / _played), Rounded(_longest))
            {
                OnePercentLow = _lowsMissing || _frames <= 0 ? null : Rounded(_weightedLows / _frames),
                CpuTemperature = Highest(Metrics.CpuTemperature.Id),
                GpuTemperature = Highest(Metrics.GpuTemperature.Id),
                CpuPower = Average(Metrics.CpuPower.Id),
                GpuPower = Average(Metrics.GpuPower.Id),
            };

        private static bool Kept(string id) =>
            id == Metrics.Fps.Id || id == Metrics.FrameTime.Id || id == Metrics.OnePercentLow.Id || id == Metrics.CpuTemperature.Id
            || id == Metrics.GpuTemperature.Id || id == Metrics.CpuPower.Id || id == Metrics.GpuPower.Id;

        private static double Rounded(double value) => Math.Round(value, 1, MidpointRounding.AwayFromZero);

        private double? Highest(string id) => _metrics.TryGetValue(id, out var kept) ? Rounded(kept.Highest) : null;

        private double? Average(string id) => _metrics.TryGetValue(id, out var kept) ? Rounded(kept.Sum / kept.Count) : null;
    }
}
