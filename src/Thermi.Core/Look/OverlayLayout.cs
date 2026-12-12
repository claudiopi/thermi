using Thermi.Core.Bridge;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Core.Look;

/// <summary>
/// One entry as the overlay paints it. <see cref="Label"/> is null when the entry shows no label, as when it continues
/// the run of the one before, so "CPU 62 °C 12 % 88 W" reads as one group. <see cref="Level"/> is what its meter's
/// thresholds say, which the value shows by its mark. <see cref="Room"/> is the widest value the item shows, the width
/// kept for <see cref="Value"/>.
/// </summary>
public sealed record OverlayItem(string? Label, string Value, Level Level, string Room)
{
    /// <summary>The id of the item it shows, so the stage can tell which item was clicked; empty for what is no item.</summary>
    public string Id { get; init; } = "";

    /// <summary>The value's own color as #RRGGBB, or null for the style's.</summary>
    public string? Color { get; init; }

    /// <summary>
    /// What the value is when it is not the value now, as "max", drawn small after it; null for the value now. After the
    /// value rather than the label, so each item of a pill says its own.
    /// </summary>
    public string? Tag { get; init; }

    /// <summary>
    /// The last minute its line draws, a value a second and oldest first, null where one was missing; null unless it draws
    /// a line.
    /// </summary>
    public IReadOnlyList<GraphPoint?>? Graph { get; init; }

    /// <summary>
    /// How many of its bars' <see cref="OverlayLayout.Segments"/> are lit from the bottom, in its level's color; null unless
    /// it draws bars.
    /// </summary>
    public int? Lit { get; init; }

    /// <summary>Whether the value is marked as the CPU throttling, a dashed line over it, at any level.</summary>
    public bool Throttled { get; init; }

    /// <summary>Where the driver's fix is when the value is the lock that offers it, dimmed while it runs; null for any other value.</summary>
    public Tray.DriverFixState? Lock { get; init; }
}

/// <summary>A pill: its label and the indexes of its first and last item.</summary>
public readonly record struct Run(string? Label, int First, int Last);

/// <summary>One second of a line: its fill, 0 to 1, and the level the item's lines give it.</summary>
public readonly record struct GraphPoint(double Fill, Level Level);

/// <summary>How the settings window sees an overlay, which shows more of its items while it is open, so each can be selected.</summary>
public enum WindowSight
{
    Closed,

    /// <summary>The window is open on another overlay: an item shown only on alert shows at any level.</summary>
    Open,

    /// <summary>The window edits this overlay: an item of frames shows while no game plays too, as a missing value.</summary>
    Edits,
}

/// <summary>Turns an overlay's settings and the current readings into what it shows. Pixels are the painter's job.</summary>
public static class OverlayLayout
{
    public const int Segments = 5;

    /// <summary>
    /// What the overlay shows: numbers in <paramref name="culture"/>, the regional format, default labels in the language of
    /// <paramref name="texts"/>, English when there are none, and temperatures in the chosen unit. With a
    /// <paramref name="history"/>, items show their minimum, maximum, average or smoothed value and graphs their last
    /// minute; without one, the value now. An item shown only on alert is left out while its meter is normal, and one of
    /// frames while there are none, unless the <paramref name="window"/> shows them.
    /// </summary>
    public static IReadOnlyList<OverlayItem> Build(
        OverlayConfig overlay,
        IReadOnlyDictionary<string, Reading> readings,
        IFormatProvider culture,
        Texts? texts = null,
        TemperatureUnit temperature = TemperatureUnit.Celsius,
        ItemHistory? history = null,
        WindowSight window = WindowSight.Closed)
    {
        var items = new List<OverlayItem>();
        var labels = RunLabels(overlay.Items, texts);
        var runOf = Runs(overlay.Items, overlay.Style.Layout, texts).SelectMany((run, at) => Enumerable.Repeat(at, run.Last - run.First + 1)).ToList();
        int? shownRun = null;
        for (var index = 0; index < overlay.Items.Count; index++)
        {
            var item = overlay.Items[index];
            var reading = ReadingOf(item, readings);
            if (Text(item, history?.Shown(item, reading) ?? reading, culture, overlay.Style.Units, temperature, texts) is not var (value, room))
            {
                continue;
            }

            var meter = MeterOf(item, readings);
            var level = LevelOf(item, meter);
            var label = labels[index];
            if (LeftOut(reading) || (window == WindowSight.Closed && item.AlertOnly && level == Level.Normal)
                || (window != WindowSight.Edits && NoFrames(item, reading)))
            {
                continue;
            }

            // A pill whose first item is left out, as one shown only on alert, is labeled at its first item shown, and stays a
            // pill of its own.
            var labeled = runOf[index] != shownRun;
            var drawn = DrawnOf(overlay, item);
            items.Add(new OverlayItem(labeled ? label : null, value, level, room)
            {
                Id = item.Id,
                Color = item.Color,
                Tag = TagOf(item, culture, texts),
                Graph = drawn == GraphStyle.Line ? GraphOf(item, meter, history) : null,
                Lit = drawn == GraphStyle.Bars ? LitOf(meter) : null,
            });
            shownRun = runOf[index];
        }

        return items;
    }

    /// <summary>
    /// The label an item shows: its own, or its metric's in the language of <paramref name="texts"/>.
    /// A sensor item without one joins the pill before it.
    /// </summary>
    public static string? LabelOf(ItemConfig item, Texts? texts = null) =>
        item.Label ?? (Metrics.Find(item.Metric ?? item.Auto) is { } metric ? (texts ?? Texts.English).Of(metric.Label) : null);

    /// <summary>
    /// What an item shows when it is not its value now, said after its value on the overlay and in the window: its minimum,
    /// maximum or average, or its smoothing; null for the value now. A low of the game's says which first, since its pill
    /// labels it FPS as it does FPS.
    /// </summary>
    public static string? TagOf(ItemConfig item, IFormatProvider culture, Texts? texts = null)
    {
        var said = texts ?? Texts.English;
        var stat = item.Stat switch
        {
            ItemStat.Min => said.Of(OverlayText.MinTag),
            ItemStat.Max => said.Of(OverlayText.MaxTag),
            ItemStat.Average => said.Of(OverlayText.AverageTag),
            ItemStat.Now when item.Smooth > 0 => said.Format(culture, OverlayText.SmoothTag, item.Smooth),
            ItemStat.Now => null,
            _ => null,
        };
        var low = GameSensors.LowOf(item) is { } which ? said.Of(which) : null;
        return low is null ? stat : stat is null ? low : $"{low} {stat}";
    }

    /// <summary>Each item's label as the overlay shows it, as <see cref="LabelOf"/> gives it, an item without one taking the label before it.</summary>
    public static IReadOnlyList<string?> RunLabels(IReadOnlyList<ItemConfig> items, Texts? texts = null)
    {
        var labels = new List<string?>(items.Count);
        string? run = null;
        foreach (var item in items)
        {
            run = LabelOf(item, texts) ?? run;
            labels.Add(run);
        }

        return labels;
    }

    /// <summary>The overlay's pills: runs of one label, which an own item breaks with pills, or every item alone with each.</summary>
    public static IReadOnlyList<Run> Runs(OverlayConfig overlay, Texts? texts = null) => Runs(overlay.Items, overlay.Style.Layout, texts);

    /// <summary>The pills of <paramref name="items"/> in <paramref name="layout"/>.</summary>
    public static IReadOnlyList<Run> Runs(IReadOnlyList<ItemConfig> items, PillLayout layout, Texts? texts = null)
    {
        var labels = RunLabels(items, texts);
        var runs = new List<Run>();
        for (var at = 0; at < items.Count; at++)
        {
            if (at == 0 || layout == PillLayout.Each || (layout == PillLayout.Pills && items[at].Own) || labels[at] != labels[at - 1])
            {
                runs.Add(new Run(labels[at], at, at));
            }
            else
            {
                runs[^1] = runs[^1] with { Last = at };
            }
        }

        return runs;
    }

    /// <summary>Whether the overlay has more than one pill, or run in one bar, so that standing it vertical stacks them.</summary>
    public static bool Stacks(OverlayConfig overlay) => Runs(overlay).Count > 1;

    // Frames read only while an app in front presents: the rest of the time there is nothing to show, not a value missing,
    // so the item takes no room, as when the service cannot read frames at all.
    private static bool NoFrames(ItemConfig item, Reading? reading) => ReadsFrames(item) && reading?.Usable is null;

    /// <summary>Whether an item shows the game's frames, FPS or frame time.</summary>
    public static bool ReadsFrames(ItemConfig item) => Threshold.KindOf(item) is SensorKind.FrameRate or SensorKind.FrameTime;

    /// <summary>
    /// The ids of the items picked by a metric that no sensor of <paramref name="snapshot"/> is for, as a laptop's fans or
    /// a GPU it does not have, from <paramref name="readings"/>, the overlay's as <see cref="SensorMap"/> reads them. None
    /// while what reads the CPU may be missing on <paramref name="os"/>, which leaves unread what it would read; a sensor
    /// picked by hand that is gone is a fault, and shows as missing.
    /// </summary>
    public static IReadOnlySet<string> Unreported(OverlayConfig overlay, Snapshot snapshot, IReadOnlyDictionary<string, Reading> readings, HostOs os)
    {
        if (HostDesktop.DriverMissing(os, snapshot))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        // What an item names for a metric by hand reads in its place, so where one does, the PC's own pick must be none too.
        var own = new Lazy<IReadOnlyDictionary<string, RawSensor?>>(() => SensorMap.Chosen(snapshot, overlay with { Items = [] }));
        var named = SensorMap.SourcesOf(overlay).Count > 0;
        return overlay.Items
            .Where(item => item is { Metric: { } metric, Sensor: null, Sensors: null }
                && !ReadsFrames(item)
                && readings.GetValueOrDefault(metric).NoSensor
                && (!named || own.Value.GetValueOrDefault(metric) is null))
            .Select(item => item.Id)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// <paramref name="readings"/> with the metrics of the items
    /// <see cref="Unreported(OverlayConfig, Snapshot, IReadOnlyDictionary{string, Reading}, HostOs)"/> tells marked, so
    /// those items take no room while each pill keeps its place.
    /// </summary>
    public static IReadOnlyDictionary<string, Reading> WithUnreported(
        IReadOnlyDictionary<string, Reading> readings, OverlayConfig overlay, Snapshot snapshot, HostOs os)
    {
        var unreported = Unreported(overlay, snapshot, readings, os);
        var marked = new Dictionary<string, Reading>(readings, StringComparer.Ordinal);
        foreach (var metric in overlay.Items.Where(item => unreported.Contains(item.Id)).Select(item => item.Metric).OfType<string>())
        {
            if (marked.TryGetValue(metric, out var reading))
            {
                marked[metric] = reading with { Unreported = true };
            }
        }

        return marked;
    }

    // Only the metrics' own readings are marked, which only an item picked by its metric reads.
    private static bool LeftOut(Reading? reading) => reading is { Unreported: true };

    /// <summary>
    /// What an item reads now, its sensors combined and its offset added, or null when it names sensors the snapshot lacks.
    /// A combined item leaves out its sensors without a value, and is missing when none is left.
    /// </summary>
    internal static Reading? ReadingOf(ItemConfig item, IReadOnlyDictionary<string, Reading> readings) =>
        SourceOf(item, readings) is { } reading
            ? reading with { Value = reading.Usable + item.Offset, Bits = item.Bits && reading.Kind == SensorKind.Throughput }
            : null;

    /// <summary>
    /// What an item's lines judge and its graph draws: what it warns by, or its own value, offset included, so its lines
    /// color what it shows; null when its sensor is gone.
    /// </summary>
    internal static Reading? MeterOf(ItemConfig item, IReadOnlyDictionary<string, Reading> readings) =>
        item.WarnBy is not { } other ? ReadingOf(item, readings)
        : other.Sensor is { } sensor ? Named(sensor, other.Auto, readings)
        : readings.GetValueOrDefault(other.Metric ?? "");

    /// <summary>
    /// The level its lines give what it warns by: normal for an item lines cannot judge, without lines or without a value.
    /// An item judged by its own reading is judged as it shows, with its own decimals.
    /// </summary>
    internal static Level LevelOf(ItemConfig item, Reading? meter) =>
        item.Threshold is { } threshold && meter is { } reading && Threshold.Judges(item)
            ? threshold.LevelOf(reading, item.WarnBy is null ? item.Decimals : null)
            : Level.Normal;

    /// <summary>
    /// What an item draws beside its value: its own choice, else its overlay's, whose Auto draws a line for a load, a
    /// game's frames or a ping judged by its own reading, whose last minute says more than the value alone, as a stutter's
    /// or a lag's spike, and bars for the rest; nothing for an item lines cannot judge, which has no level or scale to draw.
    /// </summary>
    public static GraphStyle DrawnOf(OverlayConfig overlay, ItemConfig item) =>
        Threshold.JudgedKind(item) is not { } kind ? GraphStyle.None
        : (item.Graph ?? overlay.Graph) is var chosen and not GraphStyle.Auto ? chosen
        : kind is SensorKind.Load or SensorKind.FrameRate or SensorKind.FrameTime or SensorKind.Latency && item.WarnBy is null ? GraphStyle.Line
        : GraphStyle.Bars;

    /// <summary>The pills a single bar holds, each as its item count, one per run; null in the other layouts.</summary>
    public static IReadOnlyList<int>? InnerPills(IReadOnlyList<OverlayItem> items, PillLayout layout) =>
        layout == PillLayout.One ? [.. Groups(items).Select(group => group.Count)] : null;

    /// <summary>
    /// The groups the overlay paints as separate pills. With pills, each label starts one, and the unlabeled items after
    /// it join it; each item is a pill of its own with each, and all of them make one bar with one. Without
    /// <paramref name="labels"/>, the pills stay as they are and show no label.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<OverlayItem>> Groups(IReadOnlyList<OverlayItem> items, PillLayout layout = PillLayout.Pills, bool labels = true)
    {
        var groups = new List<List<OverlayItem>>();
        foreach (var item in items)
        {
            if (groups.Count == 0 || layout == PillLayout.Each || (layout == PillLayout.Pills && item.Label is not null))
            {
                groups.Add([]);
            }

            groups[^1].Add(labels ? item : item with { Label = null });
        }

        return groups;
    }

    /// <summary>
    /// Loads, duties and temperatures all read on a 0 to 100 scale, a fan's speed on the range of its lines; a frame rate
    /// on 0 to 240, the fastest common screen, a frame time on 0 to 100 ms and a ping on 0 to 150 ms, where a line added
    /// turns critical.
    /// </summary>
    internal static double FillOf(double value, SensorKind kind = SensorKind.Load) => Math.Clamp(
        value / (kind == SensorKind.FrameRate ? 240 : kind == SensorKind.FrameTime ? 100 : kind == SensorKind.Latency ? 150 : Threshold.MaxOf(kind)),
        0,
        1);

    // A sensor or combined item is read from its sensors even when it keeps a metric as auto: two items that keep the
    // same one show their own.
    private static Reading? SourceOf(ItemConfig item, IReadOnlyDictionary<string, Reading> readings) =>
        item.Sensors is { } sensors ? Combined(sensors, item.Combine ?? Combine.Max, readings)
        : item.Sensor is { } sensor ? Named(sensor, item.Auto, readings)
        : Metrics.Find(item.Metric) is { } metric ? readings.GetValueOrDefault(metric.Id, new Reading(metric.Kind, null))
        : null;

    // A named sensor that is gone, or of another type than the metric it keeps as auto, shows as that metric's missing value.
    private static Reading? Named(string sensor, string? auto, IReadOnlyDictionary<string, Reading> readings)
    {
        var metric = Metrics.Find(auto);
        return readings.TryGetValue(sensor, out var reading) && (metric is null || reading.Kind == metric.Kind) ? reading
            : metric is null ? null
            : new Reading(metric.Kind, null);
    }

    private static Reading? Combined(IReadOnlyList<string> sensors, Combine combine, IReadOnlyDictionary<string, Reading> readings)
    {
        var found = sensors.Where(readings.ContainsKey).Select(sensor => readings[sensor]).ToList();
        if (found.Count == 0)
        {
            return null;
        }

        var values = found.Select(reading => reading.Usable).OfType<double>().ToList();
        double? value = values.Count == 0 ? null : combine switch
        {
            Combine.Average => values.Average(),
            Combine.Sum => values.Sum(),
            Combine.Max => values.Max(),
            _ => values.Max(),
        };
        return new Reading(found[0].Kind, value);
    }

    // Without a history, a graph has only the value now.
    private static IReadOnlyList<GraphPoint?> GraphOf(ItemConfig item, Reading? meter, ItemHistory? history) =>
        history is not null ? history.Graph(item)
        : [meter is { Usable: { } value } read ? new GraphPoint(FillOf(value, read.Kind), LevelOf(item, meter)) : null];

    // Any value above zero lights a segment, so bars that show none read as zero or nothing read.
    private static int LitOf(Reading? meter)
    {
        var fill = meter is { Usable: { } value } read ? FillOf(value, read.Kind) : 0;
        return fill > 0 ? Math.Max(1, (int)Math.Round(fill * Segments, MidpointRounding.AwayFromZero)) : 0;
    }

    // A sensor the snapshot lacks has no known unit, so it keeps only the room of the missing mark. A network's speed shows
    // which way it goes by an arrow before it, the same in every language, so a pill reads "NET ↓ 12.4 MB/s ↑ 1.2 MB/s".
    // An address changes only with the network, so it keeps the room of the one it shows, not of 255.255.255.255.
    private static (string Value, string Room)? Text(
        ItemConfig item,
        Reading? reading,
        IFormatProvider culture,
        bool units,
        TemperatureUnit temperature,
        Texts? texts)
    {
        if (reading is not { } read)
        {
            return item.Sensor is null && item.Sensors is null ? null : (ReadingFormatter.Missing, ReadingFormatter.Missing);
        }

        var arrow = read.Direction == Direction.Down ? "↓ " : read.Direction == Direction.Up ? "↑ " : "";
        var value = arrow + ReadingFormatter.Format(read, culture, units, temperature, item.Decimals, texts);
        return (
            value,
            read.Kind == SensorKind.Address
                ? value
                : arrow + ReadingFormatter.Widest(read.Kind, culture, units, temperature, item.Decimals, texts));
    }
}
