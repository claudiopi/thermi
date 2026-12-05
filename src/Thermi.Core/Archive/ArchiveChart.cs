using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Translations;

namespace Thermi.Core.Archive;

/// <summary>The spans an item's chart offers: its ten minutes, as the window keeps them, then the history's.</summary>
[Translated]
public enum ChartSpan
{
    Minutes,
    Hour,
    Day,
    Week,
    Month,
    Year,
}

/// <summary>
/// A span of an item's meter as its chart draws it from the history: when it starts and ends, its step, and each period's
/// summary from its start on, null in a gap, with the item's offset added, and the whole span's, or null with none.
/// </summary>
public sealed record ChartPeriods(DateTimeOffset From, DateTimeOffset To, TimeSpan Step, IReadOnlyList<Summary?> Periods, Summary? Whole)
{
    /// <summary>When the period at <paramref name="index"/> starts: the first holds <see cref="From"/>.</summary>
    public DateTimeOffset StartOf(int index) => ArchiveSpan.StartOf(From, Step) + (Step * index);

    /// <summary>Every lowest and highest, which the chart's range holds.</summary>
    public IReadOnlyList<double> Values => [.. Periods.OfType<Summary>().SelectMany(period => new[] { period.Min, period.Max })];
}

/// <summary>
/// What an item's chart reads from the history: the span it shows,
/// held to what the history can hold, the step that draws a period each two pixels, and the periods themselves.
/// </summary>
public static class ArchiveChart
{
    /// <summary>No span the chart shows is shorter.</summary>
    public static readonly TimeSpan Shortest = TimeSpan.FromMinutes(10);

    /// <summary>How long each span lasts back from now: a month is 30 days, a year 365.</summary>
    public static TimeSpan LengthOf(ChartSpan span) => span switch
    {
        ChartSpan.Hour => TimeSpan.FromHours(1),
        ChartSpan.Day => TimeSpan.FromDays(1),
        ChartSpan.Week => TimeSpan.FromDays(7),
        ChartSpan.Month => TimeSpan.FromDays(30),
        ChartSpan.Year => TimeSpan.FromDays(365),
        ChartSpan.Minutes or _ => Shortest,
    };

    /// <summary>
    /// The span <paramref name="ask"/> names, the last of its length or the zoom it gives, held so that it lasts 10 minutes
    /// at least, about its middle, and no longer than the hours are kept, ends by <paramref name="now"/> and starts no earlier
    /// than <paramref name="oldest"/>, the history's oldest record, or than the hours are kept, unless that leaves it under 10
    /// minutes; a span moved past either end keeps its length.
    /// </summary>
    public static (DateTimeOffset From, DateTimeOffset To) Held(SpanAsk ask, DateTimeOffset now, DateTimeOffset? oldest)
    {
        // A zoom out on a history with nothing to hold it doubles each time it is asked, so no time the page asks is taken
        // from further than twice what the hours keep, which still lets a span moved past either end keep its length.
        var reach = 2 * ArchiveSpan.HoursKept;
        DateTimeOffset At(double milliseconds)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(
                (long)Math.Clamp(milliseconds, (now - reach).ToUnixTimeMilliseconds(), (now + reach).ToUnixTimeMilliseconds()));
        }

        var (from, to) = ask is { From: { } start, To: { } end } && end > start ? (At(start), At(end)) : (now - LengthOf(ask.Span), now);
        if (to - from < Shortest)
        {
            var middle = from + ((to - from) / 2);
            (from, to) = (middle - (Shortest / 2), middle + (Shortest / 2));
        }

        var length = to - from < ArchiveSpan.HoursKept ? to - from : ArchiveSpan.HoursKept;
        to = to < now ? to : now;
        from = to - length;
        var first = oldest is { } some && some > now - ArchiveSpan.HoursKept ? some : now - ArchiveSpan.HoursKept;
        if (from < first)
        {
            from = first < now - Shortest ? first : now - Shortest;
            to = from + length < now ? from + length : now;
        }

        return (from, to);
    }

    /// <summary>The step for a period each two pixels of <paramref name="width"/>, as <c>history</c>'s own step for that many points.</summary>
    public static TimeSpan StepFor(DateTimeOffset from, DateTimeOffset to, int width) => ArchiveSpan.StepFor(from, to, null, Math.Max(1, width / 2));

    /// <summary><see cref="StepFor"/>, held to what <paramref name="minutes"/> and <paramref name="hours"/> keep of the span.</summary>
    public static TimeSpan StepOf(DateTimeOffset from, DateTimeOffset to, int width, IEnumerable<ArchiveRecord> minutes, IEnumerable<ArchiveRecord> hours) =>
        ArchiveSpan.StepKept(StepFor(from, to, width), from, to, minutes, hours);

    /// <summary>
    /// Each period of the span from the one that holds <paramref name="from"/>, at <paramref name="step"/>, as
    /// <paramref name="read"/> holds them, none where it has no reading, with <paramref name="offset"/> added.
    /// </summary>
    public static ChartPeriods Periods(SeriesSpan? read, DateTimeOffset from, DateTimeOffset to, TimeSpan step, double offset)
    {
        var first = ArchiveSpan.StartOf(from, step);
        var slots = new Summary?[Math.Max(1, (int)Math.Ceiling((to - first) / step))];
        foreach (var period in read?.Periods ?? [])
        {
            var at = (int)((period.Start - first) / step);
            if (at >= 0 && at < slots.Length)
            {
                slots[at] = period.Summary.Plus(offset);
            }
        }

        var whole = slots.OfType<Summary>().Aggregate(default(Summary), (all, period) => all.Merge(period));
        return new ChartPeriods(from, to, step, slots, whole.Readings > 0 ? whole : null);
    }

    /// <summary>The periods as <see cref="ArchiveCsv"/> writes them for <paramref name="series"/>: what the chart draws, its gaps left out.</summary>
    public static SeriesSpan Exported(Series series, ChartPeriods periods) =>
        new(
            series,
            [.. periods.Periods.Select((period, index) => (period, index)).Where(each => each.period is not null)
                .Select(each => new Period(periods.StartOf(each.index), each.period!.Value))],
            periods.Whole,
            null,
            null);

    /// <summary>A time of the history as the window says it: in its regional format and the PC's time zone.</summary>
    public static string TimeText(DateTimeOffset at, ValueFormat format, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).ToString("g", format.Numbers);
}
