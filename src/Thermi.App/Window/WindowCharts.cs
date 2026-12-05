using System.Globalization;
using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Ping;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;

namespace Thermi.App.Window;

/// <summary>
/// Each item's chart: the meter's ten minutes, the overlay's under the window's own, its lines and their texts, the colors
/// along it and its summary, all from Core's <see cref="MeterChart"/>; and the edits of its lines, a line moved past the
/// other pushing it, which the chart then says. Lines are kept in the meter's own unit, °C for a temperature, and typed in
/// the unit shown. Used on the window's thread alone.
/// </summary>
/// <param name="editor">Whose items are charted, and where a line's edit goes.</param>
/// <param name="chart">The overlay's ten minutes, and the window's own history of its items.</param>
/// <param name="sensors">The readings now and whether the service runs.</param>
/// <param name="readings">What the window has read since it opened.</param>
/// <param name="host">Whose desktop says whether a CPU read as zeros points to thermi's driver.</param>
internal sealed class WindowCharts(WindowEditor editor, ChartHistory chart, ISensorFeed sensors, Readings readings, IWindowHost host)
{
    private readonly Dictionary<string, string> _pushed = new(StringComparer.Ordinal);
    private string? _pingHost = PingSensors.HostOf(editor.Config);

    /// <summary>A fresh snapshot, kept for each item's chart and value, by item, so both go with it when overlays are deleted, merged or moved.</summary>
    public void Arrived()
    {
        if (sensors.Latest is { } snapshot)
        {
            Follow();
            chart.Items.Add([.. editor.Config.Overlays.Select(overlay => (overlay, readings.ReadOf(snapshot, overlay)))], _pingHost);
        }
    }

    /// <summary>The window's history of its items, the overlay's taken in, for their minimum, maximum, average and smoothing.</summary>
    public ItemHistory Own => chart.Items;

    // An edit or its undo that changes what an item meters shows at once, never with the seconds of what it metered before.
    public IReadOnlyList<double?> History(string id)
    {
        Follow();
        return chart.Of(id);
    }

    // A new host is another reading, so what the window read of the ping before is no item's to start again from.
    private void Follow()
    {
        var pingHost = PingSensors.HostOf(editor.Config);
        if (pingHost != _pingHost)
        {
            readings.History.Forget(PingSensors.Id);
            readings.History.Forget(Metrics.Ping.Id);
            _pingHost = pingHost;
        }

        chart.Follow(editor.Config, ReadBefore);
    }

    // What the window read of an item's new meter since it opened: a sensor or a metric, which it keeps every second, the
    // item's offset added to its own reading as the item meters it; nothing for sensors combined.
    private IReadOnlyList<double?>? ReadBefore(ItemConfig item)
    {
        var meter = item.WarnBy ?? (item.Sensors is null ? Threshold.Own(item) : null);
        var offset = item.WarnBy is null ? item.Offset : 0;
        return (meter?.Sensor ?? PickOf(item, meter?.Metric)) is { } id ? [.. readings.History.TenMinutes(id).Select(value => value + offset)] : null;
    }

    // A metric as the sensor it picks now, whose own seconds the window kept: the metric's seconds are those of whatever
    // sensor an item named in its place meanwhile, which an undo back to Auto must not show.
    private string? PickOf(ItemConfig item, string? metric) =>
        metric is not null
        && sensors.Latest is { } snapshot
        && Find(editor.Config, item.Id) is var (_, overlay)
        && readings.ChosenOf(snapshot, overlay).GetValueOrDefault(metric) is { } chosen
        && readings.History.TenMinutes(chosen.Id).Any(value => value is not null)
            ? chosen.Id
            : metric;

    /// <summary>An item's line as the overlay draws it: the last minute of its chart, so it shows whole from the window's opening.</summary>
    public IReadOnlyList<GraphPoint?> Graph(ItemConfig item) =>
        ItemHistory.GraphOf(item, History(item.Id));

    /// <summary>
    /// The item's chart: its meter's, or without a meter its own reading's with no lines; null for a reading that is no
    /// number to draw, or a meter of a type that has no chart. It reaches back through the history where one is kept: not on
    /// a Mac, whose overlay records none.
    /// </summary>
    public ChartView? Chart(string id, ValueFormat format) =>
        Find(editor.Config, id) is var (item, _) && TenMinutes(item, format) is { } drawn ? drawn with { Spans = Spanned(id) is not null } : null;

    /// <summary>
    /// The item and its overlay when its chart reaches back through the history: an item with a chart, whose meter the history
    /// records, not on a Mac, whose overlay records none; else null.
    /// </summary>
    public (ItemConfig Item, OverlayConfig Overlay)? Spanned(string id) =>
        host.Desktop.Os != HostOs.MacOS && Find(editor.Config, id) is var (item, overlay) && ArchiveMeter.Of(item, overlay) is not null
        && Charted(item) is not null
            ? (item, overlay)
            : null;

    private ChartView? TenMinutes(ItemConfig item, ValueFormat format)
    {
        if (Charted(item) is not var (meter, scale))
        {
            return null;
        }

        var history = History(item.Id);
        var (span, start) = MeterChart.Span(history, format);
        var values = history.OfType<double>().ToList();
        var (warning, critical) = Threshold.Judges(item) ? (item.Threshold?.Warning, item.Threshold?.Critical) : default;
        var (from, to) = MeterChart.Range(scale with { Warning = warning, Critical = critical }, values);
        var summary = MeterChart.Summary(history);
        var defaults = Threshold.Default(item, readings.Known(sensors.Latest));
        var empty = EmptyOf(meter, values.Count);
        var point = PointOf(item, meter, scale.Kind, format);
        var said = new Said(scale.Kind, format);

        return new ChartView(
            scale.Max,
            scale.Step,
            from,
            to,
            span,
            MeterChart.Points(span, point, format),
            warning,
            critical,
            warning is { } low ? said.Of(low) : null,
            critical is { } high ? said.Of(high) : null,
            [.. MeterChart.Stops(from, to, warning, critical, scale.Low).Select(stop => new ColorStop(stop.At, stop.Level))],
            summary is (var min, var average, var max) ? said.Stats(new(min, average, max, values.Count)) : null,
            summary is (var least, _, var most)
                ? format.Texts.Format(format.Numbers, ChartText.Summary, said.Of(least), said.Of(most), said.Of(values[^1]))
                : "",
            empty,
            _pushed.GetValueOrDefault(item.Id),
            TitleOf(item, meter, scale, format.Texts),
            said.Of(from),
            said.Of(to),
            MeterChart.FiresMostly(history, warning, critical, scale.Low) && item.Threshold != defaults ? DefaultsText(defaults, scale.Kind, format) : null,
            start,
            // Only this second's reading is now: one before a sensor went missing would look live where the overlay shows none.
            empty is null && history is [.., { } latest] ? point(latest) : null,
            scale.Low);
    }

    /// <summary>
    /// The item's chart over a span of the history, with the lines, title and push of its ten minutes: its line each
    /// period's average and its band each one's lowest to highest, as <paramref name="read"/> gives them for the item and its
    /// overlay, its range over them; null for an item with no chart, or none from the history.
    /// </summary>
    public ChartView? Archived(string id, ValueFormat format, Func<ItemConfig, OverlayConfig, ArchivedSpan?> read) =>
        Chart(id, format) is { Spans: true } now
        && Find(editor.Config, id) is var (item, overlay)
        && Charted(item) is { Scale: var scale }
        && read(item, overlay) is { } span
            ? Drawn(now, span, scale, format)
            : null;

    private static ChartView Drawn(ChartView now, ArchivedSpan span, MeterScale scale, ValueFormat format)
    {
        var periods = span.Periods;
        var (from, to) = MeterChart.Range(scale with { Warning = now.Warning, Critical = now.Critical }, periods.Values);
        var said = new Said(scale.Kind, format);
        return now with
        {
            From = from,
            To = to,
            Readings = [.. periods.Periods.Select(period => period?.Average)],
            Points = [.. periods.Periods.Select((period, index) => said.Point(period, span.TimeOf(periods.StartOf(index))))],
            Colors = [.. MeterChart.Stops(from, to, now.Warning, now.Critical, scale.Low).Select(stop => new ColorStop(stop.At, stop.Level))],
            Stats = periods.Whole is { } whole ? said.Stats(whole) : null,
            Summary = periods.Whole is { } all ? said.Summary(all, span.StartText, span.EndText) : "",
            Empty = periods.Whole is null ? span.Empty : null,
            FromText = said.Of(from),
            ToText = said.Of(to),
            Fires = null,
            StartText = span.StartText,
            NowText = null,
            Span = new SpanView(
                span.Span,
                periods.From.ToUnixTimeMilliseconds(),
                periods.To.ToUnixTimeMilliseconds(),
                [.. periods.Periods.Select(period => period?.Min)],
                [.. periods.Periods.Select(period => period?.Max)],
                span.EndText),
        };
    }

    // A chart of the item's own reading says its points in the item's decimals, as its value does.
    private static Func<double, string> PointOf(ItemConfig item, WarnByConfig meter, SensorKind kind, ValueFormat format)
    {
        var decimals = meter == Threshold.Own(item) ? item.Decimals : null;
        return value => ReadingFormatter.Format(
            new Reading(kind, value),
            format.Numbers,
            temperature: format.Temperature,
            decimals: decimals,
            texts: format.Texts);
    }

    // The button of lines that fire most of the time says the defaults it puts back.
    private static string DefaultsText(Threshold? defaults, SensorKind kind, ValueFormat format) =>
        (defaults?.Warning, defaults?.Critical) switch
        {
            ({ } warning, { } critical) => format.Texts.Format(
                format.Numbers,
                ChartText.UseLines,
                ReadingFormatter.Format(kind, warning, format, units: false),
                ReadingFormatter.Format(kind, critical, format)),
            (null, null) => format.Texts.Of(ChartText.UseNoLines),
            var (warning, critical) =>
                format.Texts.Format(format.Numbers, ChartText.UseLine, ReadingFormatter.Format(kind, (warning ?? critical)!.Value, format)),
        };

    // A chart in another unit than its item's value says what it reads: a fan's duty, or the RAM in use as its load.
    private static string? TitleOf(ItemConfig item, WarnByConfig meter, MeterScale scale, Texts texts) =>
        scale.Kind == SensorKind.Control ? texts.Of(ChartText.DutyTitle)
        : (meter.Metric ?? meter.Auto) == Metrics.RamLoad.Id && (item.Metric ?? item.Auto) == Metrics.RamUsed.Id ? texts.Of(ChartText.RamTitle)
        : null;

    /// <summary>
    /// Moves, types or adds one of the item's lines as one step, the other pushed out of its way: null when made, else the
    /// refusal's key, or for a typed value what the box says of it.
    /// </summary>
    public string? Line(PageEdit edit, ValueFormat format)
    {
        var (id, line) = edit switch
        {
            LineEdit moved => (moved.Item, moved.Line),
            TypedLineEdit typed => (typed.Item, typed.Line),
            AddLineEdit added => (added.Item, added.Line),
            _ => throw new ArgumentException("Not a line's edit.", nameof(edit)),
        };
        if (Find(editor.Config, id) is not var (item, _) || !Threshold.Judges(item) || ScaleOf(item.WarnBy ?? Threshold.Own(item)) is not { } scale)
        {
            return Texts.Key(Refusal.NothingToJudge);
        }

        if (edit is TypedLineEdit { Typed: var text } && MeterChart.Check(scale, text, format) is { } said)
        {
            return said;
        }

        var value = edit switch
        {
            LineEdit moved => moved.Value,
            TypedLineEdit typed => Typed(scale, typed.Typed, format),
            _ => MeterChart.Added(scale, item.Threshold, line, [.. History(id).OfType<double>()]),
        };
        var lines = MeterChart.Pushed(
            scale,
            line == ChartLine.Warning ? value : item.Threshold?.Warning,
            line == ChartLine.Critical ? value : item.Threshold?.Critical,
            line);
        var result = editor.Edit("line", config => ItemEdits.SetThreshold(config, id, lines.Warning, lines.Critical));
        if (result.Refused is { } refused)
        {
            return Texts.Key(refused);
        }

        _pushed.Remove(id);
        if (MeterChart.PushText(scale, lines, format) is { } pushed)
        {
            _pushed[id] = pushed;
        }

        return null;
    }

    private static (ItemConfig Item, OverlayConfig Overlay)? Find(ThermiConfig config, string id)
    {
        foreach (var overlay in config.Overlays)
        {
            if (overlay.Items.FirstOrDefault(item => item.Id == id) is { } found)
            {
                return (found, overlay);
            }
        }

        return null;
    }

    // A sensor the service no longer reads is known by the last snapshot the window had.
    private MeterScale? ScaleOf(WarnByConfig meter) => MeterChart.Of(meter.Sensor ?? meter.Metric ?? meter.Auto ?? "", readings.Known(sensors.Latest));

    // What the chart draws: what the item warns by, or for one lines cannot judge its own reading, which has no lines.
    private (WarnByConfig Meter, MeterScale Scale)? Charted(ItemConfig item)
    {
        var meter = item.WarnBy ?? Threshold.Own(item);
        if (Threshold.Judges(item))
        {
            return ScaleOf(meter) is { } scale ? (meter, scale) : null;
        }

        return MeterChart.OfReading(meter.Sensor ?? meter.Metric ?? meter.Auto ?? "", readings.Known(sensors.Latest)) is { } own ? (meter, own) : null;
    }

    // Empty text turns the line off; a number is typed in the unit shown, and kept in the meter's own.
    private static double? Typed(MeterScale scale, string typed, ValueFormat format)
    {
        if (string.IsNullOrWhiteSpace(typed))
        {
            return null;
        }

        var shown = double.Parse(typed, NumberStyles.Float, format.Numbers);
        return scale.Kind == SensorKind.Temperature ? Temperatures.Kept(shown, format.Temperature) : shown;
    }

    private ChartEmpty? EmptyOf(WarnByConfig meter, int values) =>
        sensors.State == ServiceState.Stopped ? ChartEmpty.Stopped
        : values > 0 ? null
        : OnCpu(meter) && host.Desktop.NeedsDriver(readings.Known(sensors.Latest)) ? ChartEmpty.Driver
        : ChartEmpty.None;

    private bool OnCpu(WarnByConfig meter) =>
        Metrics.Find(meter.Metric ?? meter.Auto) is { } metric ? Metrics.DeviceOf(metric) == DeviceKind.Cpu
        : meter.Sensor is { } sensor && SensorMap.Find(readings.Known(sensors.Latest), sensor) is { } read && SensorMap.DeviceOf(read) == DeviceKind.Cpu;
}

/// <summary>How a span of the history's chart says its values: in the unit shown, a summary as the ten minutes' numbers say theirs.</summary>
internal readonly record struct Said(SensorKind Kind, ValueFormat Format)
{
    public string Of(double value, bool units = true) => ReadingFormatter.Format(Kind, value, Format, units);

    public string Stats(Summary summary) =>
        Format.Texts.Format(Format.Numbers, ChartText.Stats, Of(summary.Min, units: false), Of(summary.Average, units: false), Of(summary.Max));

    public string Point(Summary? period, string time) =>
        Format.Texts.Format(Format.Numbers, ChartText.Point, period is { } some ? Stats(some) : Format.Texts.Of(ChartText.NoReading), time);

    public string Summary(Summary whole, string from, string to) =>
        Format.Texts.Format(Format.Numbers, ChartText.SpanSummary, from, to, Of(whole.Min, units: false), Of(whole.Average, units: false), Of(whole.Max));
}
