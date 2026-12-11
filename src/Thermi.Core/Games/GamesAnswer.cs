using Thermi.Core.Agents;

namespace Thermi.Core.Games;

/// <summary>
/// <c>games</c>' answer: the sessions that ended in [<see cref="From"/>, <see cref="To"/>], newest first; whether the history,
/// which keeps them, is on now; whether this PC reads frames at all, as a Mac does not; and the folder read.
/// </summary>
public sealed record GamesAnswer(DateTimeOffset From, DateTimeOffset To, IReadOnlyList<GameSession> Sessions)
{
    public int Schema { get; init; } = AgentSchema.Current;

    public bool On { get; init; }

    public bool Frames { get; init; }

    public string Folder { get; init; } = "";
}

/// <summary>Which kept sessions a span and a name ask for.</summary>
public static class GameReads
{
    /// <summary>The span <c>games</c> reads unless asked: the last 30 days.</summary>
    public static readonly TimeSpan Span = TimeSpan.FromDays(30);

    /// <summary>
    /// The sessions of <paramref name="kept"/> that ended in [<paramref name="from"/>, <paramref name="to"/>] and started from
    /// <paramref name="cleared"/> on, whose game's or program's name holds <paramref name="name"/> without case when given,
    /// the newest first.
    /// </summary>
    public static List<GameSession> Of(IEnumerable<GameSession> kept, string? name, DateTimeOffset from, DateTimeOffset to, DateTimeOffset? cleared) =>
    [
        .. kept.Where(session => session.End >= from && session.End <= to && session.Start >= (cleared ?? DateTimeOffset.MinValue)
                && (string.IsNullOrWhiteSpace(name) || Holds(session.Game, name) || Holds(session.Program, name)))
            .DistinctBy(session => (session.Program, session.Start))
            .OrderByDescending(session => session.Start),
    ];

    private static bool Holds(string text, string name) => text.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase);
}
