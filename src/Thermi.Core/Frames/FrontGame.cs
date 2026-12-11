using Thermi.Core.Games;

namespace Thermi.Core.Frames;

/// <summary>
/// Which app's frames FPS shows: the game, not the focus. The game is an app that presents with a window that fills its
/// monitor (full screen, borderless or maximized), and stays it only while it does both. With no game, the app that
/// presents at <see cref="TakesOverAt"/> or more with such a window is the game at once, one the OS knows as a game first,
/// then one the person marked, then the rest, and within each one that presents from its own window first, then the one
/// in front, then the fastest: a browser's or a terminal's frames come from a child, a game's from itself. An app in front
/// takes over from the game after <see cref="HeldFor"/> seconds in a row of doing so, when it ranks above the game, or
/// when it beats the game the same way and no window of the game's shows on another monitor. While only games count, an
/// app that is neither known nor marked is never the game; while every app counts, none ranks above another, as before
/// the setting. A marked app counts at any rate and with any window it shows, either way.
/// </summary>
public sealed class FrontGame
{
    /// <summary>The frames a second an app in front presents at to take over; a busy terminal presents some 20.</summary>
    public const double TakesOverAt = 30;

    /// <summary>How many seconds in a row an app meets the rule in front before it takes over from a game.</summary>
    public const int HeldFor = 3;

    private int? _game;
    private int? _taking;
    private int _held;

    private enum Rank
    {
        App,
        Marked,
        Game,
    }

    /// <summary>The game picked last, with what the OS says of its program, or null for none and while frames go unread.</summary>
    public PlayedGame? Played { get; private set; }

    /// <summary>
    /// The process whose frames to show this second. Null <paramref name="rates"/> means frames cannot be read;
    /// <paramref name="front"/> is the window in front, null for none or the desktop's. <paramref name="windows"/> lists an
    /// app's shown windows, which lists every window on the desktop, so it is asked only of the apps that may be the game.
    /// </summary>
    public int? Next(
        IReadOnlyList<FrameRate>? rates,
        FrontWindow? front,
        Func<FrameRate, IReadOnlyList<AppWindow>> windows,
        Func<FrameRate, AppName> names,
        GameChoice choice)
    {
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(choice);
        if (rates is null)
        {
            // No game is played while its frames go unread, so a session ends as its game does, never kept at 0 FPS.
            Played = null;
            return _game;
        }

        var candidates = new Candidates(windows, names, choice, front?.Process);
        var game = Kept(rates, candidates);
        if (game is null)
        {
            _game = null;
        }

        var taking = game is null ? Best(rates, candidates) : Challenger(rates, front, game, candidates);
        (_taking, _held) = taking is { } next ? (next, next == _taking ? _held + 1 : 1) : ((int?)null, 0);
        // With no game, the service's own 3 s of steady frames are wait enough.
        if (_held >= (game is null ? 1 : HeldFor))
        {
            (_game, _taking, _held) = (_taking, null, 0);
        }

        Played = _game is { } picked && GameSensors.RateOf(rates, picked) is { } rate ? new PlayedGame(picked, candidates.Of(rate).Name) : null;
        return _game;
    }

    private Candidate? Kept(IReadOnlyList<FrameRate> rates, Candidates candidates) =>
        _game is { } current && GameSensors.RateOf(rates, current) is { } playing && candidates.Of(playing) is { Counts: true, Fills: true } kept
            ? kept
            : null;

    // As when thermi starts with a game running behind a terminal maximized in front on the other monitor.
    private static int? Best(IReadOnlyList<FrameRate> rates, Candidates candidates) =>
        rates.Select(candidates.Of).Where(candidate => candidate is { Counts: true, Fast: true, Fills: true })
            .OrderByDescending(candidate => candidate.Rank).ThenByDescending(candidate => candidate.Own)
            .ThenByDescending(candidate => candidate.InFront).ThenByDescending(candidate => candidate.Rate.Fps)
            .FirstOrDefault() is { Rate.Process: > 0 } best
            ? best.Rate.Process
            : null;

    private static int? Challenger(IReadOnlyList<FrameRate> rates, FrontWindow? front, Candidate game, Candidates candidates) =>
        front is { } window && !game.InFront && GameSensors.RateOf(rates, window.Process) is { } rate
            && candidates.Of(rate) is { Counts: true, Fast: true } challenger && (window.Fills || challenger.Loose)
            && challenger.Beats(game)
            && (challenger.Rank > game.Rank || !game.Windows.Any(shown => shown.Monitor != window.Monitor))
            ? window.Process
            : null;

    // Each app's name and windows, asked of once a second at most, as each asking of windows lists every window on the desktop.
    private sealed class Candidates(Func<FrameRate, IReadOnlyList<AppWindow>> windows, Func<FrameRate, AppName> names, GameChoice choice, int? front)
    {
        private readonly Dictionary<FrameRate, Candidate> _asked = [];

        public Candidate Of(FrameRate rate)
        {
            if (!_asked.TryGetValue(rate, out var candidate))
            {
                var name = names(rate);
                var marked = choice.Marks(name.Program);
                var rank = choice.AnyApp ? Rank.App : name.KnownGame ? Rank.Game : marked ? Rank.Marked : Rank.App;
                candidate = new Candidate(rate, name, () => windows(rate), front, rank, marked, choice.AnyApp || rank > Rank.App);
                _asked[rate] = candidate;
            }

            return candidate;
        }
    }

    private sealed class Candidate(FrameRate rate, AppName name, Func<IReadOnlyList<AppWindow>> windows, int? front, Rank rank, bool loose, bool counts)
    {
        public FrameRate Rate => rate;

        public AppName Name => name;

        public Rank Rank => rank;

        /// <summary>A marked app, whose every shown window counts as one that fills its monitor, at any rate.</summary>
        public bool Loose => loose;

        public bool Counts => counts;

        public bool Fast => loose || rate.Fps >= TakesOverAt;

        public IReadOnlyList<AppWindow> Windows => field ??= windows();

        public bool Fills => Windows.Any(window => window.Fills || loose);

        public bool Own => Windows.Any(window => (window.Fills || loose) && window.Own);

        public bool InFront => front is { } process && (rate.Process == process || rate.Parent == process);

        public bool Beats(Candidate game) => Rank > game.Rank || (Own != game.Own ? Own : rate.Fps > game.Rate.Fps);
    }
}
