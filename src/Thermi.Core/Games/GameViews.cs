using System.Text.Json.Serialization;
using Thermi.Core.Archive;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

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

/// <summary>Which items list the games, and the list as the window says it.</summary>
public static class GameViews
{
    /// <summary>The most sessions the list shows.</summary>
    public const int Listed = 20;

    private static readonly ChartSpan[] Spans = [ChartSpan.Hour, ChartSpan.Day, ChartSpan.Week, ChartSpan.Month, ChartSpan.Year];

    /// <summary>Whether <paramref name="item"/> reads the frames, by its metric or the game's sensor it names: an FPS, frame time or low.</summary>
    public static bool Lists(ItemConfig item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var read = item.Sensor ?? item.Metric ?? item.Auto;
        return read is not null && (Metrics.Find(read)?.Kind ?? SensorMap.KindOfId(read)) is SensorKind.FrameRate or SensorKind.FrameTime;
    }

    /// <summary>
    /// The newest <see cref="Listed"/> of <paramref name="kept"/>, said in <paramref name="format"/>'s language, numbers and
    /// unit, their starts in <paramref name="zone"/>; with none, why, as the history is <paramref name="on"/> or not.
    /// </summary>
    public static GamesView Of(IEnumerable<GameSession> kept, bool on, ValueFormat format, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(format);
        var rows = kept.OrderByDescending(session => session.Start).Take(Listed).Select(session => Row(session, format, zone, now)).ToList();
        var empty = rows.Count > 0 ? null : format.Texts.Of(on ? WindowText.GamesNone : WindowText.GamesOff);
        return new GamesView(rows, empty);
    }

    private static GameRow Row(GameSession session, ValueFormat format, TimeZoneInfo zone, DateTimeOffset now)
    {
        string Said(SensorKind kind, double? value)
        {
            return value is { } some ? ReadingFormatter.Format(kind, some, format) : ReadingFormatter.Missing;
        }

        var summary = format.Texts.Format(
            format.Numbers,
            WindowText.GameSummary,
            ArchiveChart.TimeText(session.Start, format, zone),
            Said(SensorKind.Duration, session.Played),
            Said(SensorKind.FrameRate, session.Fps),
            Said(SensorKind.FrameRate, session.OnePercentLow));
        (WindowText Name, SensorKind Kind, double? Value)[] facts =
        [
            (WindowText.GameLongestFrame, SensorKind.FrameTime, session.LongestFrame),
            (WindowText.GameCpuTemperature, SensorKind.Temperature, session.CpuTemperature),
            (WindowText.GameGpuTemperature, SensorKind.Temperature, session.GpuTemperature),
            (WindowText.GameCpuPower, SensorKind.Power, session.CpuPower),
            (WindowText.GameGpuPower, SensorKind.Power, session.GpuPower),
        ];
        return new GameRow(
            session.Game,
            summary,
            [.. facts.Where(fact => fact.Value is not null).Select(fact => new GameFact(format.Texts.Of(fact.Name), Said(fact.Kind, fact.Value)))],
            session.Start.ToUnixTimeMilliseconds(),
            session.End.ToUnixTimeMilliseconds(),
            Spans.FirstOrDefault(span => now - ArchiveChart.LengthOf(span) <= session.Start, ChartSpan.Year));
    }
}
