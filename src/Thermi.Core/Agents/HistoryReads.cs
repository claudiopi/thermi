using System.Globalization;
using Thermi.Core.Archive;
using Thermi.Core.Editing;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Core.Agents;

/// <summary>What <c>history</c> was asked, as its texts came: a span, a start, an end and a step, each null when not given.</summary>
public sealed record HistoryAsk(string? Last = null, string? From = null, string? To = null, string? Step = null);

/// <summary>A span of the history to read, [<see cref="From"/>, <see cref="To"/>), at periods of <see cref="Step"/>.</summary>
public sealed record HistoryWindow(DateTimeOffset From, DateTimeOffset To, TimeSpan Step);

/// <summary>What <c>history</c> read: its answer, and each series' span as the answer gives it, which <c>--csv</c> writes.</summary>
public sealed record HistoryRead(HistoryAnswer Answer, IReadOnlyList<SeriesSpan> Spans);

/// <summary>
/// The ids <c>history</c> was asked for, each with what it reads, null for one it cannot; and the ids of the series those are,
/// so the archive keeps no other of its records.
/// </summary>
public sealed class HistoryTargets
{
    internal HistoryTargets(List<(string Id, HistoryTarget? Target)> each)
    {
        Each = each;
        Series = each.Select(one => one.Target?.Series).OfType<string>().ToHashSet(StringComparer.Ordinal);
    }

    public IReadOnlySet<string> Series { get; }

    internal List<(string Id, HistoryTarget? Target)> Each { get; }
}

/// <summary>What an id reads: the series, the offset it adds, and its kind where the id tells it.</summary>
internal sealed record HistoryTarget(string Id, ValueSource Source, string? Name, string Series, double Offset, SensorKind? Kind);

/// <summary>
/// <c>thermi-cli history</c>: the span asked, at a step that keeps every
/// series within <see cref="MostPoints"/> periods, and each metric, sensor or item as the archive recorded it, an item through
/// the meter its chart reads, with its offset.
/// </summary>
public static class HistoryReads
{
    /// <summary>The most periods a series is answered in.</summary>
    public const int MostPoints = 1000;

    /// <summary>The span read when none is asked: the last hour.</summary>
    public static readonly TimeSpan Span = TimeSpan.FromHours(1);

    // Past 99999 days a span is no span the archive could hold, and a larger count could overflow a time.
    private const int MostCount = 99_999;

    private const string SpanSaid = "a span as 90m, 6h or 7d";

    private const string TimeSaid = "an ISO 8601 time, as 2026-11-22T15:30, the PC's own, or 2026-11-22T15:30Z";

    private static readonly string[] Local = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd"];

    private static readonly string[] WithOffset = [.. Local.Select(format => format + "K")];

    /// <summary>
    /// The span <paramref name="ask"/> names, the last hour, or <paramref name="otherwise"/>, up to <paramref name="now"/> unless
    /// it names one, a time with no offset in <paramref name="zone"/>; or why the ask makes no sense.
    /// </summary>
    public static (HistoryWindow? Window, string? Error) Window(HistoryAsk ask, DateTimeOffset now, TimeZoneInfo zone, TimeSpan? otherwise = null)
    {
        var (last, step) = (SpanOf(ask.Last), SpanOf(ask.Step));
        var (from, to) = (TimeOf(ask.From, zone), TimeOf(ask.To, zone));
        var error = ask switch
        {
            { Last: not null, From: not null } => "--last and --from each say where the span starts: give one of them.",
            { Last: { } text } when last is null => $"--last takes {SpanSaid}, not {text}.",
            { Step: { } text } when step is null => $"--step takes {SpanSaid}, not {text}.",
            { From: { } text } when from is null => $"--from takes {TimeSaid}, not {text}.",
            { To: { } text } when to is null => $"--to takes {TimeSaid}, not {text}.",
            _ => null,
        };
        var end = to ?? now;
        var span = last ?? otherwise ?? Span;
        var start = from ?? (end.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks > span.Ticks ? end - span : DateTimeOffset.UnixEpoch);
        error ??= start < DateTimeOffset.UnixEpoch ? "The history starts in 1970: --from is before it."
            : start >= end ? "The span ends before it starts: --from is not before --to."
            : null;
        return error is null ? (new HistoryWindow(start, end, ArchiveSpan.StepFor(start, end, step, MostPoints)), null) : (null, error);
    }

    /// <summary>What each of <paramref name="ids"/> reads, or every metric the archive keeps when none.</summary>
    public static HistoryTargets Targets(ThermiConfig config, IReadOnlyList<string> ids) =>
        new([.. Asked(ids).Select(id => (id, TargetOf(config, id)))]);

    /// <summary>
    /// Each of <paramref name="targets"/> over <paramref name="window"/> from <paramref name="minutes"/> and
    /// <paramref name="hours"/>, at its step or the hour <see cref="ArchiveSpan.StepKept"/> raises it to, with each period where
    /// <paramref name="points"/>; whether a series with no reading there was ever recorded is asked of
    /// <paramref name="catalogued"/>, which reads every file.
    /// </summary>
    public static HistoryRead Read(
        HistoryTargets targets,
        HistoryWindow window,
        IEnumerable<ArchiveRecord> minutes,
        IEnumerable<ArchiveRecord> hours,
        Func<IReadOnlySet<Series>> catalogued,
        bool points)
    {
        var step = ArchiveSpan.StepKept(window.Step, window.From, window.To, minutes, hours);
        var read = ArchiveSpan.Read(minutes, hours, window.From, window.To, step, targets.Series)
            .GroupBy(span => span.Series.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var catalog = new Lazy<IReadOnlySet<Series>>(catalogued);
        var series = new List<HistorySeries>();
        var spans = new List<SeriesSpan>();
        var unknown = new List<string>();
        foreach (var (id, target) in targets.Each)
        {
            var span = target is null ? null : read.GetValueOrDefault(target.Series);
            var kept = target is null || span is not null ? null
                : catalog.Value.Where(each => each.Id == target.Series).Select(each => (Series?)each).FirstOrDefault();
            var kind = span?.Series.Kind ?? target?.Kind ?? kept?.Kind ?? (target is null ? null : SensorMap.KindOfId(target.Series));
            if (target is null || kind is not { } type)
            {
                unknown.Add(id);
                continue;
            }

            var shifted = span is null ? null : Shifted(span, id, target.Offset);
            if (shifted is not null)
            {
                spans.Add(shifted);
            }

            series.Add(Answered(target, type, shifted, points) with { Recorded = span is not null || kept is not null });
        }

        var answer = new HistoryAnswer(window.From, window.To, (long)step.TotalSeconds, series, unknown);
        return new HistoryRead(answer, spans);
    }

    // An address or a time of day is never recorded, as its average means nothing; only an id asks for one.
    private static IReadOnlyList<string> Asked(IReadOnlyList<string> ids) =>
        ids.Count > 0 ? ids : [.. Metrics.All.Where(metric => metric.Kind is not (SensorKind.Address or SensorKind.Time)).Select(metric => metric.Id)];

    private static HistorySeries Answered(HistoryTarget target, SensorKind type, SeriesSpan? span, bool points) =>
        new(target.Id, target.Source, type, AgentReads.UnitOf(type))
        {
            Name = target.Name,
            Reads = target.Source == ValueSource.Item ? target.Series : null,
            Min = span?.Whole is { } low ? Rounded(low.Min) : null,
            Average = span?.Whole is { } mean ? Rounded(mean.Average) : null,
            Max = span?.Whole is { } high ? Rounded(high.Max) : null,
            LowestAt = span?.LowestAt,
            HighestAt = span?.HighestAt,
            Readings = span?.Whole?.Readings ?? 0,
            Points = points
                ? [.. (span?.Periods ?? []).Select(period => new HistoryPoint(
                    period.Start, Rounded(period.Summary.Min), Rounded(period.Summary.Average), Rounded(period.Summary.Max), period.Summary.Readings))]
                : null,
        };

    // What an id reads: an item its chart's meter, with the offset it adds; a metric thermi's own pick; anything else a sensor's id.
    private static HistoryTarget? TargetOf(ThermiConfig config, string id)
    {
        if (id.StartsWith(AgentReads.ItemPrefix, StringComparison.Ordinal))
        {
            return ConfigEdits.Find(config, id[AgentReads.ItemPrefix.Length..]) is var (at, index)
                && config.Overlays[at].Items[index] is var item
                && ArchiveMeter.Of(item, config.Overlays[at]) is var (meter, offset)
                ? new HistoryTarget(id, ValueSource.Item, item.Name ?? Names.OfUnnamed(item, null, Texts.English), meter, offset, Metrics.Find(meter)?.Kind)
                : null;
        }

        return Metrics.Find(id) is { } metric
            ? new HistoryTarget(id, ValueSource.Metric, Texts.English.Of(metric.Name), id, 0, metric.Kind)
            : new HistoryTarget(id, ValueSource.Sensor, null, id, 0, null);
    }

    // The span under the id asked, its offset added, so the answer and the CSV read as the item shows.
    private static SeriesSpan Shifted(SeriesSpan span, string id, double offset) => new(
        span.Series with { Id = id },
        [.. span.Periods.Select(period => period with { Summary = period.Summary.Plus(offset) })],
        span.Whole?.Plus(offset),
        span.LowestAt,
        span.HighestAt);

    // The archive keeps single precision: more decimals than these are its rounding, not the sensor's.
    private static double Rounded(double value) => Math.Round(value, 3);

    private static TimeSpan? SpanOf(string? text)
    {
        if (text is not { Length: >= 2 }
            || !int.TryParse(text.AsSpan(0, text.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || count is < 1 or > MostCount)
        {
            return null;
        }

        return text[^1] switch
        {
            'm' => TimeSpan.FromMinutes(count),
            'h' => TimeSpan.FromHours(count),
            'd' => TimeSpan.FromDays(count),
            _ => null,
        };
    }

    private static DateTimeOffset? TimeOf(string? text, TimeZoneInfo zone)
    {
        if (text is null)
        {
            return null;
        }

        // A year the archive cannot hold is no time to read: past its ends, a zone's offset would leave DateTimeOffset's range.
        if (DateTime.TryParseExact(text, Local, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return local.Year is >= 1970 and < 9999 ? new DateTimeOffset(local, zone.GetUtcOffset(local)) : null;
        }

        return DateTimeOffset.TryParseExact(text, WithOffset, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
    }
}
