using Thermi.Core.Archive;
using Thermi.Core.Frames;
using Thermi.Core.Games;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Translations;

namespace Thermi.App.Archive;

/// <summary>The games an item lists, as the window says them.</summary>
internal static class GameViews
{
    /// <summary>The most sessions the list shows.</summary>
    public const int Listed = 20;

    private static readonly ChartSpan[] Spans = [ChartSpan.Hour, ChartSpan.Day, ChartSpan.Week, ChartSpan.Month, ChartSpan.Year];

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
            return value is not { } some ? ReadingFormatter.Missing
                : kind == SensorKind.FrameTime && some >= FrameTally.LongestFrame ? format.Texts.Of(WindowText.FrameASecondOrMore)
                : ReadingFormatter.Format(kind, some, format);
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
