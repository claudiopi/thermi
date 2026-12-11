using System.Text.Json.Serialization;
using Thermi.Core.Archive;

namespace Thermi.Core.Games;

/// <summary>
/// The games an FPS, frame time or low item's options list: the last sessions kept, newest first, and with none, what the
/// list says instead: that the history, which keeps them, is off, or that no game was played yet.
/// </summary>
public sealed record GamesView(IReadOnlyList<GameRow> Sessions, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Empty);

/// <summary>
/// A session as the list says it: its game, and in one line when it started, how long it was played, its average FPS and
/// its 1 % low; its other numbers, each with its name, those nothing read left out; and its start and end, in milliseconds
/// since 1970 in UTC, which the chart zooms to within <see cref="Span"/>, the shortest of its spans back from now that holds
/// the start, which "Zoom out" goes back to.
/// </summary>
public sealed record GameRow(string Game, string Summary, IReadOnlyList<GameFact> Facts, double From, double To, ChartSpan Span);

/// <summary>One of a session's other numbers: what it is, and its value in the unit the window shows.</summary>
public sealed record GameFact(string Name, string Value);
