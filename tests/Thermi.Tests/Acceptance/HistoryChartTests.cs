using System.Globalization;
using Thermi.App.Archive;
using Thermi.Core.Archive;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Tests.Bridge;
using Thermi.Windows.Tests.Archives;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// An item's chart reaches back through the history (spec 012), through the window's real bridge, on ten days of history
/// recorded of the author's PC up to the settings' clock.
/// </summary>
public sealed class HistoryChartTests
{
    private const string Package = "/amdcpu/0/temperature/2";
    private const string Ccd1 = "/amdcpu/0/temperature/3";
    private const int Width = 600;

    private static readonly DateTimeOffset Now = SettingsFolder.Started;
    private static readonly string Cpu = Metrics.CpuTemperature.Id;
    private static readonly TimeZoneInfo Montevideo = TimeZoneInfo.CreateCustomTimeZone("thermi/montevideo", TimeSpan.FromHours(-3), "UTC-3", "UTC-3");

    // A6: an item, the series its chart reads from the history and the offset added: a sensor by its id, a metric as the
    // history recorded it, a metric its overlay names a sensor for, a meter with an offset shown in °F, and sensors combined,
    // which offer the last 10 minutes alone.
    [Theory] // Rows: each a way an item names what it meters.
    [InlineData("sensor", Package, 0.0)]
    [InlineData("metric", "cpu.temperature", 0.0)]
    [InlineData("named", Ccd1, 0.0)]
    [InlineData("offset", "cpu.temperature", 2.0)]
    [InlineData("combined", null, 0.0)]
    public async Task AnItemsChartReadsItsMeterFromTheArchive(string kind, string? series, double offset)
    {
        var item = kind switch
        {
            "sensor" => new ItemConfig { Id = "it", Sensor = Package },
            "combined" => new ItemConfig { Id = "it", Sensors = [Ccd1, "/amdcpu/0/temperature/4"], Combine = Combine.Max },
            _ => new ItemConfig { Id = "it", Metric = Cpu, Offset = offset },
        };
        var overlay = new OverlayConfig { Items = kind == "named" ? [new ItemConfig { Id = "named", Sensor = Ccd1, Auto = Cpu }, item] : [item] };
        var unit = kind == "offset" ? TemperatureUnit.Fahrenheit : TemperatureUnit.Celsius;
        var history = await RecordedArchive.Folder(Now);
        using var settings = new SettingsFolder();
        await using var window = await ArchiveBridge.OpenAsync(settings, new ThermiConfig { Overlays = [overlay], Temperature = unit }, history);

        var chart = await window.Bridge.SpanChart("it", new SpanAsk(ChartSpan.Hour, null, null, Width));
        var tenMinutes = await window.Bridge.Chart("it");

        Assert.Equal(series is not null, tenMinutes?.Spans);
        if (series is null)
        {
            Assert.Null(chart);
            return;
        }

        // The last hour, a minute each, from 14:30 to the minute in progress, which is not yet written.
        var (minutes, _) = new ArchiveStore(history, window.Clock).Read(Now.AddHours(-1), Now);
        var first = ArchiveSpan.StartOf(Now.AddHours(-1), ArchiveSpan.Minute);
        var read = Enumerable.Range(0, 61)
            .Select(minute => minutes.Where(record => record.Start == first.AddMinutes(minute))
                .SelectMany(record => record.Summaries.Where(each => each.Key.Id == series).Select(each => (Summary?)each.Value))
                .FirstOrDefault())
            .Select(summary => summary is { } some
                ? some with { Min = some.Min + offset, Average = some.Average + offset, Max = some.Max + offset }
                : (Summary?)null)
            .ToList();
        Assert.Contains(read, summary => summary is not null);
        Assert.Equal(read.Select(summary => summary?.Average), chart?.Readings);
        Assert.Equal(StatsOf(read, unit), chart?.Stats);
    }

    // A7: spans of the history, each asked as the page asks it, and the span C# holds it to: an hour, asked as a zoom past
    // now; a day of the kept minutes; the week chosen; a day older than the minutes, asked from before the oldest record; and
    // 5 minutes of an afternoon the PC was off, held to 10, with the history on and then off.
    [Theory] // Rows: each a kind of span A7 names.
    [InlineData("hour")]
    [InlineData("kept day")]
    [InlineData("week")]
    [InlineData("old day")]
    [InlineData("nothing")]
    public async Task TheChartReachesBackThroughTheArchive(string kind)
    {
        var today = new DateTimeOffset(Now.UtcDateTime.Date, TimeSpan.Zero);
        var oldest = today.AddDays(-9).AddHours(8);
        var off = today.AddDays(-RecordedArchive.OffDaysAgo).AddHours(12.5);
        var (asked, from, to, step) = kind switch
        {
            "hour" => (Zoom(Now.AddMinutes(-50), Now.AddMinutes(10)), Now.AddHours(-1), Now, ArchiveSpan.Minute),
            "kept day" => (Zoom(today.AddDays(-3), today.AddDays(-2)), today.AddDays(-3), today.AddDays(-2), TimeSpan.FromMinutes(5)),
            "week" => (new SpanAsk(ChartSpan.Week, null, null, Width), Now.AddDays(-7), Now, TimeSpan.FromMinutes(34)),
            "old day" => (Zoom(oldest.AddDays(-1), oldest), oldest, oldest.AddDays(1), ArchiveSpan.Hour),
            _ => (Zoom(off, off.AddMinutes(5)), off.AddMinutes(-2.5), off.AddMinutes(7.5), ArchiveSpan.Minute),
        };
        using var settings = new SettingsFolder();
        var history = Path.Combine(settings.Profile["LOCALAPPDATA"], "history");
        await RecordedArchive.CopyTo(history, Now);
        var item = new ItemConfig { Id = "it", Metric = Cpu };
        await using var window = await ArchiveBridge.OpenAsync(settings, new ThermiConfig { Overlays = [new OverlayConfig { Items = [item] }] }, history);
        window.Clock.SetLocalTimeZone(Montevideo);

        var chart = await window.Bridge.SpanChart("it", asked) ?? throw new InvalidOperationException("The item has no chart.");

        Assert.Equal((from, to), (Moment(chart.Span!.From), Moment(chart.Span.To)));
        var start = ArchiveSpan.StartOf(from, step);
        Assert.InRange(chart.Readings.Count, 1, Width / 2);
        Assert.Equal((int)Math.Ceiling((to - start) / step), chart.Readings.Count);
        var (minutes, hours) = new ArchiveStore(history, window.Clock).Read(start, to);
        var periods = new Summary?[chart.Readings.Count];
        foreach (var period in ArchiveSpan.Read(minutes, hours, start, to, step, [Cpu]).SelectMany(span => span.Periods))
        {
            periods[(int)((period.Start - start) / step)] = period.Summary;
        }

        Assert.Equal(kind != "nothing", periods.Any(period => period is not null));
        Assert.Equal(periods.Select(period => period?.Average), chart.Readings);
        Assert.Equal(periods.Select(period => period?.Min), chart.Span.Lows);
        Assert.Equal(periods.Select(period => period?.Max), chart.Span.Highs);
        Assert.Equal(StatsOf(periods, TemperatureUnit.Celsius), chart.Stats);
        Assert.Equal(kind == "nothing" ? ChartEmpty.Unrecorded : null, chart.Empty);
        Assert.EndsWith(TimeZoneInfo.ConvertTime(start, Montevideo).ToString("g", CultureInfo.CurrentCulture), chart.Points[0], StringComparison.Ordinal);
        if (kind == "nothing")
        {
            Assert.Null(await window.Bridge.Edit(new ThermiFieldEdit("history", Json("off"))));
            Assert.Equal(ChartEmpty.Off, (await window.Bridge.SpanChart("it", asked))?.Empty);
        }

        if (kind == "hour")
        {
            // A minute written now shows once the window reads the history again, a minute after it last did.
            new ArchiveStore(history, window.Clock).AppendMinute(
                new ArchiveRecord(
                    ArchiveSpan.StartOf(Now, ArchiveSpan.Minute), new Dictionary<Series, Summary> { [new(Cpu, SensorKind.Temperature)] = Summary.Of(50) }),
                "late",
                new SessionFile());
            window.Clock.Advance(TimeSpan.FromSeconds(10));
            Assert.Null((await window.Bridge.SpanChart("it", new SpanAsk(ChartSpan.Hour, null, null, Width)))?.Readings[^1]);
            window.Clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(50, (await window.Bridge.SpanChart("it", new SpanAsk(ChartSpan.Hour, null, null, Width)))?.Readings[^2]);
        }
    }

    // A10: Export… on a span from the history writes the periods the chart draws, in history --csv's columns, to the file the
    // person picks; a dialog cancelled writes nothing.
    [Theory] // Rows: the dialog's two answers.
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheWindowExportsTheShownSpan(bool picked)
    {
        using var settings = new SettingsFolder();
        var exports = Path.Combine(settings.Profile["APPDATA"], "exports");
        Directory.CreateDirectory(exports);
        var file = Path.Combine(exports, "history.csv");
        var config = new ThermiConfig { Overlays = [new OverlayConfig { Items = [new ItemConfig { Id = "it", Metric = Cpu }] }] };
        await using var window = await ArchiveBridge.OpenAsync(settings, config, await RecordedArchive.Folder(Now), () => picked ? file : null);
        var ask = new SpanAsk(ChartSpan.Day, null, null, Width);

        var chart = await window.Bridge.SpanChart("it", ask) ?? throw new InvalidOperationException("The item has no chart.");
        await window.Bridge.ExportSpan("it", ask);

        if (!picked)
        {
            Assert.Empty(Directory.EnumerateFileSystemEntries(exports));
            return;
        }

        var rows = await File.ReadAllLinesAsync(file, TestContext.Current.CancellationToken);
        Assert.Equal(ArchiveCsv.Header, rows[0]);
        var drawn = chart.Readings.Index()
            .Where(each => each.Item is not null)
            .Select(each => $"{Cpu},°C,{Number(chart.Span!.Lows[each.Index])},{Number(each.Item)},{Number(chart.Span.Highs[each.Index])}");
        Assert.Equal(drawn, rows[1..].Select(row => string.Join(',', row.Split(',')[1..6])));
    }

    private static SpanAsk Zoom(DateTimeOffset from, DateTimeOffset to) =>
        new(ChartSpan.Day, from.ToUnixTimeMilliseconds(), to.ToUnixTimeMilliseconds(), Width);

    private static DateTimeOffset Moment(double milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds);

    private static System.Text.Json.JsonElement Json(string value) => System.Text.Json.JsonSerializer.SerializeToElement(value);

    private static string Number(double? value) => Math.Round(value ?? double.NaN, 3).ToString("0.###", CultureInfo.InvariantCulture);

    // The span's lowest, average and highest, as the chart's numbers say them in the unit shown.
    private static string? StatsOf(IEnumerable<Summary?> periods, TemperatureUnit unit)
    {
        var whole = periods.OfType<Summary>().Aggregate(default(Summary), (all, period) => all.Merge(period));
        var format = new ValueFormat(Texts.English, CultureInfo.CurrentCulture, unit);
        string Said(double value, bool units = true)
        {
            return ReadingFormatter.Format(SensorKind.Temperature, value, format, units);
        }

        return whole.Readings == 0 ? null
            : Texts.English.Format(
                CultureInfo.CurrentCulture, ChartText.Stats, Said(whole.Min, units: false), Said(whole.Average, units: false), Said(whole.Max));
    }
}
