namespace Thermi.Core.Archive;

/// <summary>One period of a series read back: its start, in UTC, and its summary.</summary>
public readonly record struct Period(DateTimeOffset Start, Summary Summary);

/// <summary>
/// A series over a span: its periods, oldest first, and the whole span's summary with when its lowest and highest were, or
/// none when the span holds no reading of it.
/// </summary>
public sealed record SeriesSpan(Series Series, IReadOnlyList<Period> Periods, Summary? Whole, DateTimeOffset? LowestAt, DateTimeOffset? HighestAt);

/// <summary>
/// A span of the archive read back as periods of one step: each hour from the finest records kept for it that the step
/// allows, its minutes while the step is under an hour and they are kept, else its rolled-up hour, else the minutes of an
/// hour not yet rolled up. Records of the same minute or hour, as two sessions or a clock set back write, merge.
/// </summary>
public static class ArchiveSpan
{
    public static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    /// <summary>How long the minutes are kept.</summary>
    public static readonly TimeSpan MinutesKept = TimeSpan.FromDays(7);

    /// <summary>How long the hours are kept, which no span of a chart reaches past.</summary>
    public static readonly TimeSpan HoursKept = TimeSpan.FromDays(400);

    /// <summary>
    /// The step a span is read at: <paramref name="asked"/>, or the finest that holds the span in <paramref name="most"/>
    /// periods, raised to whole minutes, to whole hours from an hour on, which is all an hour's record can be cut into.
    /// </summary>
    public static TimeSpan StepFor(DateTimeOffset from, DateTimeOffset to, TimeSpan? asked, int most)
    {
        var least = TimeSpan.FromTicks((long)Math.Ceiling((to - from).Ticks / (double)Math.Max(most, 1)));
        var step = asked is { } wanted && wanted > least ? wanted : least;
        var minutes = Math.Max(1, (long)Math.Ceiling(step.TotalMinutes - 1e-9));
        var whole = minutes < 60 ? TimeSpan.FromMinutes(minutes) : TimeSpan.FromHours(Math.Ceiling(minutes / 60.0));

        // Periods start at whole steps from 1970, so a span that starts within one straddles one period more than it fills.
        return to > from && (StartOf(to - TimeSpan.FromTicks(1), whole) - StartOf(from, whole)).Ticks / whole.Ticks >= Math.Max(most, 1)
            ? StepFor(from, to, whole + Minute, most)
            : whole;
    }

    /// <summary>
    /// <paramref name="step"/>, or an hour where it is shorter and the span reaches an hour of <paramref name="hours"/> whose
    /// <paramref name="minutes"/> are no longer kept: an hour's record cut into a shorter step leaves a gap beside each period.
    /// </summary>
    public static TimeSpan StepKept(
        TimeSpan step, DateTimeOffset from, DateTimeOffset to, IEnumerable<ArchiveRecord> minutes, IEnumerable<ArchiveRecord> hours)
    {
        if (step >= Hour)
        {
            return step;
        }

        var kept = minutes.Select(record => StartOf(record.Start, Hour)).ToHashSet();
        return hours.Any(hour => hour.Start + Hour > from && hour.Start < to && !kept.Contains(hour.Start)) ? Hour : step;
    }

    /// <summary>Each series of <paramref name="wanted"/>, or every series when null, over [<paramref name="from"/>, <paramref name="to"/>).</summary>
    public static IReadOnlyList<SeriesSpan> Read(
        IEnumerable<ArchiveRecord> minutes,
        IEnumerable<ArchiveRecord> hours,
        DateTimeOffset from,
        DateTimeOffset to,
        TimeSpan step,
        IReadOnlyCollection<string>? wanted = null)
    {
        var buckets = new Dictionary<Series, SortedDictionary<DateTimeOffset, Summary>>();
        var lows = new Dictionary<Series, (double Value, DateTimeOffset At)>();
        var highs = new Dictionary<Series, (double Value, DateTimeOffset At)>();
        foreach (var record in Chosen(minutes, hours, from, to, step))
        {
            var bucket = StartOf(record.Start, step);
            foreach (var (series, summary) in record.Summaries)
            {
                if (wanted is not null && !wanted.Contains(series.Id))
                {
                    continue;
                }

                if (!buckets.TryGetValue(series, out var periods))
                {
                    periods = [];
                    buckets[series] = periods;
                }

                periods[bucket] = periods.TryGetValue(bucket, out var was) ? was.Merge(summary) : summary;
                if (!lows.TryGetValue(series, out var low) || summary.Min < low.Value)
                {
                    lows[series] = (summary.Min, record.Start);
                }

                if (!highs.TryGetValue(series, out var high) || summary.Max > high.Value)
                {
                    highs[series] = (summary.Max, record.Start);
                }
            }
        }

        return [.. buckets.Select(each => new SeriesSpan(
            each.Key,
            [.. each.Value.Select(period => new Period(period.Key, period.Value))],
            each.Value.Values.Aggregate(default(Summary), (whole, summary) => whole.Merge(summary)),
            lows[each.Key].At,
            highs[each.Key].At)).OrderBy(span => span.Series.Id, StringComparer.Ordinal)];
    }

    /// <summary>The start of the period of <paramref name="step"/> that holds <paramref name="at"/>, counted from midnight UTC of 1970.</summary>
    public static DateTimeOffset StartOf(DateTimeOffset at, TimeSpan step) =>
        new(at.UtcTicks - ((at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) % step.Ticks), TimeSpan.Zero);

    private static IEnumerable<ArchiveRecord> Chosen(
        IEnumerable<ArchiveRecord> minutes, IEnumerable<ArchiveRecord> hours, DateTimeOffset from, DateTimeOffset to, TimeSpan step)
    {
        bool inSpan(ArchiveRecord record)
        {
            return record.Start >= from && record.Start < to;
        }

        var byHour = minutes.Where(inSpan).GroupBy(record => StartOf(record.Start, Hour)).ToDictionary(group => group.Key, group => group.ToList());
        var rolled = hours.Where(inSpan).GroupBy(record => record.Start).ToDictionary(group => group.Key, group => group.ToList());
        foreach (var hour in byHour.Keys.Union(rolled.Keys).Order())
        {
            var fine = step < Hour && byHour.ContainsKey(hour);
            var records = !fine && rolled.TryGetValue(hour, out var coarse) ? coarse : byHour.GetValueOrDefault(hour) ?? [];
            foreach (var record in records)
            {
                yield return record;
            }
        }
    }
}
