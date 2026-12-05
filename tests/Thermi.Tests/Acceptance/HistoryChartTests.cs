using System.Globalization;
using System.Text;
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
    // history recorded it, a metric its overlay names a sensor for, a meter with an offset shown in °F, power, which no lines
    // judge and whose chart draws its own reading, sensors combined, which offer the last 10 minutes alone, and a metric on
    // a Mac, which keeps the history as Windows and Linux do.
    [Theory] // Rows: each a way an item names what it meters, and a Mac's window, which reads it as the others do.
    [InlineData("sensor", Package, 0.0)]
    [InlineData("metric", "cpu.temperature", 0.0)]
    [InlineData("named", Ccd1, 0.0)]
    [InlineData("offset", "cpu.temperature", 2.0)]
    [InlineData("power", "cpu.power", 0.0)]
    [InlineData("combined", null, 0.0)]
    [InlineData("mac", "cpu.temperature", 0.0)]
    public async Task AnItemsChartReadsItsMeterFromTheArchive(string kind, string? series, double offset)
    {
        var item = kind switch
        {
            "sensor" => new ItemConfig { Id = "it", Sensor = Package },
            "power" => new ItemConfig { Id = "it", Metric = Metrics.CpuPower.Id },
            "combined" => new ItemConfig { Id = "it", Sensors = [Ccd1, "/amdcpu/0/temperature/4"], Combine = Combine.Max },
            _ => new ItemConfig { Id = "it", Metric = Cpu, Offset = offset },
        };
        var overlay = new OverlayConfig { Items = kind == "named" ? [new ItemConfig { Id = "named", Sensor = Ccd1, Auto = Cpu }, item] : [item] };
        var unit = kind == "offset" ? TemperatureUnit.Fahrenheit : TemperatureUnit.Celsius;
        var history = await RecordedArchive.Folder(Now);
        using var settings = new SettingsFolder();
        var os = kind == "mac" ? HostOs.MacOS : HostOs.Windows;
        await using var window = await ArchiveBridge.OpenAsync(settings, new ThermiConfig { Overlays = [overlay], Temperature = unit }, history, os: os);

        var chart = await window.Bridge.SpanChart("it", new SpanAsk(ChartSpan.Hour, null, null, Width));
        var tenMinutes = await window.Bridge.Chart("it");

        Assert.Equal(series is not null, tenMinutes?.Spans);
        if (series is null)
        {
            Assert.Null(chart);
            return;
        }

        // The last hour, a minute each, from 14:30 to the minute in progress, which is not yet written.
        var read = Recorded(series, Now.AddHours(-1), Now, ArchiveSpan.Minute, offset);
        Assert.Equal(61, read.Length);
        Assert.Contains(read, summary => summary is not null);
        Near(read.Select(summary => summary?.Average), chart?.Readings ?? []);
        Assert.Equal(StatsOf(read, unit, kind == "power" ? SensorKind.Power : SensorKind.Temperature), chart?.Stats);
    }

    // A7: spans of the history, each asked as the page asks it, and the span C# holds it to: an hour, asked as a zoom past
    // now; a day of the kept minutes, asked after the year drawn by the hour within the minute; the week chosen; a day older
    // than the minutes, asked from before the oldest record; and 5 minutes of an afternoon the PC was off, held to 10, with
    // the history on and then off; and a zoom out past any date, held to the history, and with nothing recorded to the hours'
    // 400 days up to now.
    [Theory] // Rows: each a kind of span A7 names.
    [InlineData("hour")]
    [InlineData("kept day")]
    [InlineData("week")]
    [InlineData("old day")]
    [InlineData("nothing")]
    [InlineData("far")]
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
            "far" => (new SpanAsk(ChartSpan.Year, -1e15, 1e15, Width), oldest, Now, ArchiveSpan.Hour),
            _ => (Zoom(off, off.AddMinutes(5)), off.AddMinutes(-2.5), off.AddMinutes(7.5), ArchiveSpan.Minute),
        };
        using var settings = new SettingsFolder();
        var history = Path.Combine(settings.Profile["LOCALAPPDATA"], "history");
        await RecordedArchive.CopyTo(history, Now);
        var item = new ItemConfig { Id = "it", Metric = Cpu };
        await using var window = await ArchiveBridge.OpenAsync(settings, new ThermiConfig { Overlays = [new OverlayConfig { Items = [item] }] }, history);
        window.Clock.SetLocalTimeZone(Montevideo);
        if (kind == "kept day")
        {
            // The year read within the minute, in a window narrow enough to draw it by the hour, holds the day, but only the
            // minutes its hours lack, never the day's each 5 minutes.
            await window.Bridge.SpanChart("it", new SpanAsk(ChartSpan.Year, null, null, Width / 4));
        }

        var chart = await window.Bridge.SpanChart("it", asked) ?? throw new InvalidOperationException("The item has no chart.");

        Assert.Equal((from, to), (Moment(chart.Span!.From), Moment(chart.Span.To)));
        var start = StartOf(from, step);
        Assert.InRange(chart.Readings.Count, 1, Width / 2);
        var periods = Recorded(Cpu, from, to, step);
        Assert.Equal(periods.Length, chart.Readings.Count);
        Assert.Equal(kind != "nothing", periods.Any(period => period is not null));
        Near(periods.Select(period => period?.Average), chart.Readings);
        Near(periods.Select(period => period?.Min), chart.Span.Lows);
        Near(periods.Select(period => period?.Max), chart.Span.Highs);
        Assert.Equal(StatsOf(periods, TemperatureUnit.Celsius), chart.Stats);
        Assert.Equal(kind == "nothing" ? ChartEmpty.Unrecorded : null, chart.Empty);
        // A span has no now to pin at its end, even one that ends now: its last period is no reading of this second.
        Assert.Null(chart.NowText);
        Assert.EndsWith(TimeZoneInfo.ConvertTime(start, Montevideo).ToString("g", CultureInfo.CurrentCulture), chart.Points[0], StringComparison.Ordinal);
        if (kind == "nothing")
        {
            Assert.Null(await window.Bridge.Edit(new ThermiFieldEdit("history", Json("off"))));
            Assert.Equal(ChartEmpty.Off, (await window.Bridge.SpanChart("it", asked))?.Empty);
        }

        if (kind == "far")
        {
            // A zoom out with no record to hold it ends by now, and lasts no longer than the hours are kept.
            Directory.Delete(history, recursive: true);
            window.Clock.Advance(TimeSpan.FromMinutes(1));
            var later = window.Clock.GetUtcNow();
            var none = await window.Bridge.SpanChart("it", asked);
            Assert.Equal((later - ArchiveSpan.HoursKept, later), (Moment(none!.Span!.From), Moment(none.Span.To)));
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
    // person picks, for an item with an offset named as history names it, in UTF-8 behind its mark, as Excel reads °C; a dialog
    // cancelled writes nothing; and a file another program holds, as Excel does one it shows, is refused with why.
    [Theory] // Rows: the dialog's two answers, and a file it picked that refuses the write.
    [InlineData("picked")]
    [InlineData("cancelled")]
    [InlineData("held")]
    public async Task TheWindowExportsTheShownSpan(string answer)
    {
        using var settings = new SettingsFolder();
        var exports = Path.Combine(settings.Profile["APPDATA"], "exports");
        Directory.CreateDirectory(exports);
        var file = Path.Combine(exports, "history.csv");
        var config = new ThermiConfig { Overlays = [new OverlayConfig { Items = [new ItemConfig { Id = "it", Metric = Cpu, Offset = 2 }] }] };
        await using var window = await ArchiveBridge.OpenAsync(settings, config, await RecordedArchive.Folder(Now), () => answer == "cancelled" ? null : file);
        var ask = new SpanAsk(ChartSpan.Day, null, null, Width);

        var chart = await window.Bridge.SpanChart("it", ask) ?? throw new InvalidOperationException("The item has no chart.");
        await using (var held = answer == "held" ? new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None) : null)
        {
            var refused = await window.Bridge.ExportSpan("it", ask);
            Assert.Equal(answer == "held" ? Texts.Key(WindowText.HistoryExportFailed) : null, refused);
        }

        if (answer != "picked")
        {
            Assert.Equal(answer == "held" ? [0L] : [], Directory.EnumerateFiles(exports).Select(each => new FileInfo(each).Length));
            return;
        }

        var bytes = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
        Assert.Equal(Encoding.UTF8.Preamble.ToArray(), bytes[..3]);
        var rows = new UTF8Encoding(false, true).GetString(bytes[3..]).TrimEnd('\n').Split('\n');
        Assert.Equal(ArchiveCsv.Header, rows[0]);
        var drawn = chart.Readings.Index()
            .Where(each => each.Item is not null)
            .Select(each => $"item:it,°C,{Number(chart.Span!.Lows[each.Index])},{Number(each.Item)},{Number(chart.Span.Highs[each.Index])}");
        Assert.Equal(drawn, rows[1..].Select(row => string.Join(',', row.Split(',')[1..6])));
    }

    // What the PC recorded of the series over [from, to), a period of the step each from the one that holds from, none
    // where it recorded nothing: from the snapshots it was given, so a chart that picks the wrong minutes or hours differs.
    private static Summary?[] Recorded(string series, DateTimeOffset from, DateTimeOffset to, TimeSpan step, double offset = 0)
    {
        var first = StartOf(from, step);
        var given = RecordedArchive.Given(Now, series).Where(each => each.At >= first && each.At < to).ToLookup(each => (int)((each.At - first) / step));
        return [.. Enumerable.Range(0, (int)Math.Ceiling((to - first) / step)).Select(index => given[index].Select(each => each.Value + offset).ToList() switch
        {
            [] => (Summary?)null,
            var values => new Summary(values.Min(), values.Average(), values.Max(), values.Count),
        })];
    }

    // Periods start at whole steps from midnight UTC of 1970.
    private static DateTimeOffset StartOf(DateTimeOffset at, TimeSpan step) =>
        new(at.UtcTicks - ((at - DateTimeOffset.UnixEpoch).Ticks % step.Ticks), TimeSpan.Zero);

    // The history keeps single precision, so a value read back is near what was given, not always the same.
    private static void Near(IEnumerable<double?> expected, IReadOnlyList<double?> actual)
    {
        Assert.Equal(expected.Select(value => value is null), actual.Select(value => value is null));
        Assert.All(expected.Zip(actual).Where(each => each.First is not null), each => Assert.Equal(each.First!.Value, each.Second!.Value, 1e-3));
    }

    private static SpanAsk Zoom(DateTimeOffset from, DateTimeOffset to) =>
        new(ChartSpan.Day, from.ToUnixTimeMilliseconds(), to.ToUnixTimeMilliseconds(), Width);

    private static DateTimeOffset Moment(double milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds((long)milliseconds);

    private static System.Text.Json.JsonElement Json(string value) => System.Text.Json.JsonSerializer.SerializeToElement(value);

    private static string Number(double? value) => Math.Round(value ?? double.NaN, 3).ToString("0.###", CultureInfo.InvariantCulture);

    // The span's lowest, average and highest, as the chart's numbers say them in the unit shown.
    private static string? StatsOf(IEnumerable<Summary?> periods, TemperatureUnit unit, SensorKind kind = SensorKind.Temperature)
    {
        var whole = periods.OfType<Summary>().Aggregate(default(Summary), (all, period) => all.Merge(period));
        var format = new ValueFormat(Texts.English, CultureInfo.CurrentCulture, unit);
        string Said(double value, bool units = true)
        {
            return ReadingFormatter.Format(kind, value, format, units);
        }

        return whole.Readings == 0 ? null
            : Texts.English.Format(
                CultureInfo.CurrentCulture, ChartText.Stats, Said(whole.Min, units: false), Said(whole.Average, units: false), Said(whole.Max));
    }
}
