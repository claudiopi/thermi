using Microsoft.Extensions.Logging;
using Thermi.App.Window;
using Thermi.Core.Agents;
using Thermi.Core.Archive;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.App.Archive;

/// <summary>
/// A span of an item's chart as the history holds it, ready for <see cref="WindowCharts.Archived"/>: the span chosen, its
/// periods, why it is empty when it is, its start and end as the axis says them, and how a period's time is said.
/// </summary>
internal sealed record ArchivedSpan(
    ChartSpan Span, ChartPeriods Periods, ChartEmpty Empty, string StartText, string EndText, Func<DateTimeOffset, string> TimeOf);

/// <summary>
/// The window's reads of the history: an item's chart over a span, its export, the size of the history and its clear. It
/// reads the files only when asked for a span, off the window's thread, and the same meter's at most once a minute, from the
/// earliest it was asked for then: the page asks each second while a span shows, and a zoom within it reads nothing new. A
/// span drawn a period of an hour or more reads only the minutes its hours lack. Called on the window's thread, which a
/// read leaves free; what a read took is swapped in whole once it ends.
/// </summary>
internal sealed partial class WindowArchive(
    WindowEditor editor, WindowCharts charts, ArchiveStore store, TimeProvider time, IWindowHost host, bool raised, ILogger log)
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromMinutes(1);

    private volatile Read? _read;

    // Counted so that a read begun before a clear is never kept, nor answered.
    private int _clears;

    /// <summary>The item's chart over the span asked, or null for an item whose chart the history cannot draw.</summary>
    public async Task<ChartView?> Chart(string id, SpanAsk ask, ValueFormat format)
    {
        var now = time.GetUtcNow();
        var read = ItemOf(id) is var (item, overlay) ? await ReadOf(item, overlay, ask, now) : null;
        return read is null ? null : charts.Archived(id, format, (each, on) => Span(each, on, ask, format, now, read));
    }

    /// <summary>
    /// Writes the span the chart shows, its periods as it draws them, to a CSV file the person picks: nothing when the dialog
    /// is cancelled, or for an item the history cannot chart. Null unless the file refused the write, else the key of why.
    /// </summary>
    public async Task<string?> Export(string id, SpanAsk ask, Texts texts)
    {
        // A dialog runs once the page's message has been answered, never inside the web view's own event.
        await Task.Yield();
        var now = time.GetUtcNow();
        if (ItemOf(id) is not var (item, overlay) || await ReadOf(item, overlay, ask, now) is not { } read
            || Span(item, overlay, ask, null, now, read) is not { } span)
        {
            return null;
        }

        var kind = read.Kind ?? Threshold.KindOf(item) ?? Core.Sensors.SensorKind.Load;
        if (await host.SaveFile(texts.Of(UiText.CsvFiles), "csv", "thermi-history") is not { } path)
        {
            return null;
        }

        // Its values carry the item's offset, so it is named as history names an item, not as the series the item reads.
        var periods = ArchiveChart.Exported(new Series(AgentReads.ItemPrefix + id, kind), span.Periods);
        try
        {
            await File.WriteAllBytesAsync(path, ArchiveCsv.Of([periods]).Bytes);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file another program holds stays as it was, and the person is told, as the chart is still there to export again.
            ExportFailed(log, ex);
            return Texts.Key(WindowText.HistoryExportFailed);
        }
    }

    public string Size(ValueFormat format) =>
        format.Texts.Format(format.Numbers, WindowText.HistoryTakes, Math.Round(store.Size() / 1e6, 1).ToString("0.0", format.Numbers));

    /// <summary>
    /// Clears the history under its lock, and then has the page told, which reads its size again: false when another thermi
    /// held it for a second, and nothing was cleared. A folder that is no longer the person's own, or a window run raised,
    /// clears nothing, and the page is answered why, as when the files refuse it.
    /// </summary>
    /// <exception cref="BridgeCallException">When the folder is not the person's own, or the clear could not be written.</exception>
    public async Task<bool> Clear(Action told)
    {
        try
        {
            if (!Directory.Exists(store.Folder) && !File.Exists(store.Folder))
            {
                return true;
            }

            if (!ArchiveFolder.Ready(store.Folder, raised))
            {
                throw new BridgeCallException($"The history was not cleared: {store.Folder} is not the person's own folder, or the window runs raised.");
            }

            return await store.UnderLockAsync(store.Clear, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new BridgeCallException($"The history was not cleared: {ex.Message}");
        }
        finally
        {
            // Once the clear is done, so no read that ended meanwhile is kept past it.
            Interlocked.Increment(ref _clears);
            _read = null;
            told();
        }
    }

    // What the history holds of the item's meter for the span asked: what was read of it within a minute, when that holds the
    // span, or else what is read anew off the window's thread; null for an item the history cannot chart.
    private async Task<Read?> ReadOf(ItemConfig item, OverlayConfig overlay, SpanAsk ask, DateTimeOffset now)
    {
        if (ArchiveMeter.Of(item, overlay) is not var (series, _))
        {
            return null;
        }

        // On the clock's timestamp, so a clock set back never holds an old read past its minute.
        Read? fresh = null;
        if (_read is { } last && last.Series == series && time.GetElapsedTime(last.Taken) < ReadEvery)
        {
            if (Holds(last, ask, now))
            {
                return last;
            }

            fresh = last;
        }

        var clears = Volatile.Read(ref _clears);
        var read = await Task.Run(() => Load(series, ask, now, fresh));
        if (Volatile.Read(ref _clears) != clears)
        {
            return await ReadOf(item, overlay, ask, now);
        }

        _read = read;
        return read;
    }

    // Whether a read holds the span asked: from its start, and every minute of it where the chart draws a period under an hour.
    private static bool Holds(Read read, SpanAsk ask, DateTimeOffset now)
    {
        var (from, to) = ArchiveChart.Held(ask, now, read.Oldest);
        return from >= read.From && (read.AllMinutes || !EveryMinute(from, to, ask));
    }

    // As the chart's step is under an hour, which then reads each minute kept, never an hour's record.
    private static bool EveryMinute(DateTimeOffset from, DateTimeOffset to, SpanAsk ask) =>
        ArchiveSpan.StepFor(from, to, null, Math.Max(1, ask.Width / 2)) < ArchiveSpan.Hour;

    private (ItemConfig Item, OverlayConfig Overlay)? ItemOf(string id)
    {
        foreach (var overlay in editor.Config.Overlays)
        {
            if (overlay.Items.FirstOrDefault(item => item.Id == id) is { } found)
            {
                return (found, overlay);
            }
        }

        return null;
    }

    // The periods of the item's meter over the span asked, held to the history's, from what was read of it.
    private ArchivedSpan? Span(ItemConfig item, OverlayConfig overlay, SpanAsk ask, ValueFormat? format, DateTimeOffset now, Read read)
    {
        if (ArchiveMeter.Of(item, overlay) is not var (series, offset) || series != read.Series)
        {
            return null;
        }

        var (from, to) = ArchiveChart.Held(ask, now, read.Oldest);
        var step = ArchiveChart.StepOf(from, to, ask.Width, read.Minutes, read.Hours);
        var span = ArchiveSpan.Read(read.Minutes, read.Hours, ArchiveSpan.StartOf(from, step), to, step, [series]) is [var one, ..] ? one : null;
        var periods = ArchiveChart.Periods(span, from, to, step, offset);
        string Time(DateTimeOffset at)
        {
            return format is null ? "" : ArchiveChart.TimeText(at, format, time.LocalTimeZone);
        }

        var end = now - to < ArchiveSpan.Minute && format is not null ? format.Texts.Of(UiText.ChartNow) : Time(to);
        var empty = editor.Config.History == HistoryMode.Off ? ChartEmpty.Off : ChartEmpty.Unrecorded;
        return new ArchivedSpan(ask.Span, periods, empty, Time(from), end, Time);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The history's span could not be written to the CSV file picked")]
    private static partial void ExportFailed(ILogger logger, Exception exception);

    // Off the window's thread, touching nothing of the window's: the records of one series alone, so a year's hours of every
    // sensor never stay in memory, and for a span drawn a period of an hour or more, only the minutes of the hours it lacks.
    // A read within its minute keeps the oldest it found.
    private Read Load(string series, SpanAsk ask, DateTimeOffset now, Read? fresh)
    {
        var oldest = fresh is null ? store.Oldest() : fresh.Oldest;
        var (from, to) = ArchiveChart.Held(ask, now, oldest);
        bool Wanted(Series each)
        {
            return each.Id == series;
        }

        var hours = Only(store.Hours(from - ArchiveSpan.Hour, now, Wanted), series);
        var everyMinute = EveryMinute(from, to, ask);
        var rolled = hours.Select(hour => hour.Start).ToHashSet();
        var minutes = Only(
            store.Minutes(from - ArchiveSpan.Hour, now, Wanted, everyMinute ? null : start => !rolled.Contains(ArchiveSpan.StartOf(start, ArchiveSpan.Hour))),
            series);
        var kind = minutes.Concat(hours).Select(record => (Core.Sensors.SensorKind?)record.Summaries.Keys.First().Kind).FirstOrDefault();
        return new Read(series, time.GetTimestamp(), from, oldest, minutes, hours, everyMinute) { Kind = kind };
    }

    private static List<ArchiveRecord> Only(List<ArchiveRecord> records, string series) =>
        [.. records.Select(record => (record.Start, Found: record.Summaries.FirstOrDefault(each => each.Key.Id == series)))
            .Where(each => each.Found.Key.Id is not null)
            .Select(each => new ArchiveRecord(each.Start, new Dictionary<Series, Summary> { [each.Found.Key] = each.Found.Value }))];

    private sealed record Read(
        string Series,
        long Taken,
        DateTimeOffset From,
        DateTimeOffset? Oldest,
        List<ArchiveRecord> Minutes,
        List<ArchiveRecord> Hours,
        bool AllMinutes)
    {
        /// <summary>What the series measures, as the history recorded it, which its unit in a CSV says; null when it holds none.</summary>
        public Core.Sensors.SensorKind? Kind { get; init; }
    }
}
