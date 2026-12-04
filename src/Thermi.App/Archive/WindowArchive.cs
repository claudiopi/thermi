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
/// The window's reads of the history: an item's chart over a span, its
/// export, the size of the history and its clear. It reads the files only when asked for a span, and the same meter's at
/// most once a minute, from the earliest it was asked for then: the page asks each second while a span shows, and a zoom
/// within it reads nothing new. Used on the window's thread alone.
/// </summary>
internal sealed partial class WindowArchive(
    WindowEditor editor, WindowCharts charts, ArchiveStore store, TimeProvider time, IWindowHost host, bool raised, ILogger log)
{
    private static readonly TimeSpan ReadEvery = TimeSpan.FromMinutes(1);

    private Read? _read;

    /// <summary>The item's chart over the span asked, or null for an item whose chart the history cannot draw.</summary>
    public ChartView? Chart(string id, SpanAsk ask, ValueFormat format) =>
        charts.Archived(id, format, (item, overlay) => Span(item, overlay, ask, format));

    /// <summary>
    /// Writes the span the chart shows, its periods as it draws them, to a CSV file the person picks: nothing when the dialog
    /// is cancelled, or for an item the history cannot chart. Null unless the file refused the write, else the key of why.
    /// </summary>
    public async Task<string?> Export(string id, SpanAsk ask, Texts texts)
    {
        // A dialog runs once the page's message has been answered, never inside the web view's own event.
        await Task.Yield();
        var item = editor.Config.Overlays
            .SelectMany(overlay => overlay.Items.Select(each => (Item: each, Overlay: overlay)))
            .FirstOrDefault(each => each.Item.Id == id);
        if (item.Item is null || Span(item.Item, item.Overlay, ask, null) is not { } span)
        {
            return null;
        }

        var kind = _read?.Kind ?? Threshold.KindOf(item.Item) ?? Core.Sensors.SensorKind.Load;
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
        _read = null;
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
            told();
        }
    }

    // The periods of the item's meter over the span asked, held to the history's, from what was read of it within a minute.
    private ArchivedSpan? Span(ItemConfig item, OverlayConfig overlay, SpanAsk ask, ValueFormat? format)
    {
        if (ArchiveMeter.Of(item, overlay) is not var (series, offset))
        {
            return null;
        }

        var now = time.GetUtcNow();
        var fresh = Fresh(series);
        var oldest = fresh ? _read!.Oldest : store.Oldest();
        var (from, to) = ArchiveChart.Held(ask, now, oldest);
        if (!fresh || from < _read!.From)
        {
            _read = Load(series, from, now, oldest);
        }

        var step = ArchiveChart.StepOf(from, to, ask.Width, _read.Minutes, _read.Hours);
        var read = ArchiveSpan.Read(_read.Minutes, _read.Hours, ArchiveSpan.StartOf(from, step), to, step, [series]) is [var one, ..] ? one : null;
        var periods = ArchiveChart.Periods(read, from, to, step, offset);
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

    // On the clock's timestamp, so a clock set back never holds an old read past its minute.
    private bool Fresh(string series) => _read is { } read && read.Series == series && time.GetElapsedTime(read.Taken) < ReadEvery;

    // The records of one series alone, so a year's hours of every sensor never stay in memory.
    private Read Load(string series, DateTimeOffset from, DateTimeOffset now, DateTimeOffset? oldest)
    {
        var (minutes, hours) = store.Read(from - ArchiveSpan.Hour, now, each => each.Id == series);
        List<ArchiveRecord> Only(List<ArchiveRecord> records)
        {
            return [.. records.Select(record => (record.Start, Found: record.Summaries.FirstOrDefault(each => each.Key.Id == series)))
                .Where(each => each.Found.Key.Id is not null)
                .Select(each => new ArchiveRecord(each.Start, new Dictionary<Series, Summary> { [each.Found.Key] = each.Found.Value }))];
        }

        var (keptMinutes, keptHours) = (Only(minutes), Only(hours));
        var kind = keptMinutes.Concat(keptHours).Select(record => (Core.Sensors.SensorKind?)record.Summaries.Keys.First().Kind).FirstOrDefault();
        return new Read(series, time.GetTimestamp(), from, oldest, keptMinutes, keptHours) { Kind = kind };
    }

    private sealed record Read(
        string Series, long Taken, DateTimeOffset From, DateTimeOffset? Oldest, List<ArchiveRecord> Minutes, List<ArchiveRecord> Hours)
    {
        /// <summary>What the series measures, as the history recorded it, which its unit in a CSV says; null when it holds none.</summary>
        public Core.Sensors.SensorKind? Kind { get; init; }
    }
}
