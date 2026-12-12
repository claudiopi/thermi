using Thermi.Core.Editing;
using Thermi.Core.Frames;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Core.Tray;

/// <summary>
/// thermi's mark: asleep while all is well, awake at a warning, alarmed at critical, gray while sensors are stopped or
/// stale, one color under high contrast; and awake, cool to warm, as the program's own icon, which no tray shows.
/// </summary>
public enum MarkState
{
    Calm,
    Warm,
    Hot,
    Stopped,
    HighContrast,
    App,
}

/// <summary>What a value's tooltip adds: why it is missing and what to do.</summary>
public enum ValueHint
{
    None,
    NeedsDriver,

    InstallsDriver,
    SensorsStopped,
    ReadsNothing,
}

/// <summary>A value's tooltip: the item it is of, or null for the "Sensors stopped" pill, its level, and its hint.</summary>
public sealed record ValueTooltip(string? ItemId, Level Level, ValueHint Hint);

/// <summary>What an overlay shows: its items, or one "Sensors stopped" pill with thermi's mark, and each value's tooltip.</summary>
public sealed record OverlayScene(IReadOnlyList<OverlayItem> Items, bool SensorsStopped, IReadOnlyList<ValueTooltip> Tooltips)
{
    /// <summary>The items it shows, and after them the settings' error while the file is broken.</summary>
    public IReadOnlyList<OverlayItem> WithProblem(ConfigProblem? problem, Texts texts)
    {
        if (problem is null)
        {
            return Items;
        }

        var error = texts.Of(OverlayText.ConfigError);
        return [.. Items, new OverlayItem(texts.Of(OverlayText.ConfigLabel), error, Level.Critical, error)];
    }
}

/// <summary>
/// thermi's mark and its tooltip, and each overlay's scene, from the settings and the tray's input. The mark and the
/// tooltip take every item, those of hidden overlays included, since they tell how the PC is, not what shows.
/// </summary>
public static class ThermiMark
{
    /// <summary>
    /// The lock a value the driver would read shows in its place: the Lock of Windows' own icon font, Segoe Fluent Icons,
    /// which the overlay's painter draws it in.
    /// </summary>
    public const string Lock = "\uE72E";

    private const string Name = "thermi";
    private const string Separator = " · ";

    public static MarkState Of(ThermiConfig config, TrayInput input, bool highContrast)
    {
        if (highContrast)
        {
            return MarkState.HighContrast;
        }

        if (Live(input) is not { } snapshot)
        {
            return MarkState.Stopped;
        }

        var levels = config.Overlays.SelectMany(overlay =>
        {
            var readings = SensorMap.Read(snapshot, overlay);
            return overlay.Items.Select(item => OverlayLayout.LevelOf(item, OverlayLayout.MeterOf(item, readings)));
        });
        var worst = levels.DefaultIfEmpty(Level.Normal).Max();
        return worst == Level.Critical ? MarkState.Hot : worst == Level.Warning ? MarkState.Warm : MarkState.Calm;
    }

    /// <summary>
    /// An overlay's scene. While the service is stopped, one pill stands in for the items it reads; while its data is
    /// stale, they show as missing. The items that read only what Windows itself says, as the clock, show live either way.
    /// Where frames are never read, as on a Mac, their items take no room, even while the window is open, and so do the
    /// items this PC does not report, as <see cref="OverlayLayout.Unreported"/> tells them.
    /// A missing value says why: the driver where the host offers its fix and the driver may be missing, else that it reads
    /// nothing; a value the driver would read shows a lock that offers it. A mirror's copy, which shows overlay
    /// <paramref name="of"/>, shows what it shows.
    /// </summary>
    public static OverlayScene Overlay(ThermiConfig config, int overlay, TrayInput input, int? of = null)
    {
        var all = config.Overlays[overlay];
        var stopped = input.Service == ServiceState.Stopped;
        var snapshot = Live(input);
        var shown = stopped ? all with { Items = [.. all.Items.Where(SystemSensors.Reads)] }
            : GameSensors.Unread(input.Snapshot) ? all with { Items = [.. all.Items.Where(item => !OverlayLayout.ReadsFrames(item))] }
            : all;
        var readings = ReadingsOf(shown, input, snapshot);
        var built = OverlayLayout.Build(shown, readings, input.Numbers, input.Texts, config.Temperature, input.History, SightOf(input, of ?? overlay));
        var driver = snapshot is not null && input.Driver is not null && SensorMap.DriverMayBeMissing(snapshot);
        var throttled = snapshot is not null && Throttling.Of(snapshot, shown, input.BaseClock) is not null;
        var configs = built.Select(drawn => shown.Items.First(item => item.Id == drawn.Id)).ToList();
        var tooltips = configs.Select(item => new ValueTooltip(
            item.Id,
            OverlayLayout.LevelOf(item, OverlayLayout.MeterOf(item, readings)),
            snapshot is null && !SystemSensors.Reads(item)
                ? ValueHint.SensorsStopped
                : HintOf(OverlayLayout.ReadingOf(item, readings), driver))).ToList();
        var items = OncePerPill(
            [.. built.Select((drawn, at) => snapshot is null ? drawn : Marked(drawn, configs[at], tooltips[at].Hint, throttled, snapshot, input.Driver))],
            built,
            shown.Style);
        var tips = tooltips.Select((tip, at) => items[at].Lock is null ? tip : tip with { Hint = ValueHint.InstallsDriver }).ToList();
        var standsIn = stopped && (all.Items.Count == 0 || shown.Items.Count < all.Items.Count);
        return new OverlayScene([.. items], standsIn, standsIn ? [new ValueTooltip(null, Level.Normal, ValueHint.SensorsStopped), .. tips] : tips);
    }

    private static WindowSight SightOf(TrayInput input, int overlay) =>
        !input.WindowOpen ? WindowSight.Closed : input.Editing == overlay ? WindowSight.Edits : WindowSight.Open;

    /// <summary>
    /// An overlay's readings as they can show now: all of them while the service's are fresh, else only what Windows
    /// itself says.
    /// </summary>
    internal static IReadOnlyDictionary<string, Reading> Readable(OverlayConfig overlay, TrayInput input) =>
        SensorMap.Read(Live(input) ?? SystemSensors.Only(input.Snapshot), overlay);

    // What the overlay shows reads, what this PC does not report marked, which takes no room.
    private static IReadOnlyDictionary<string, Reading> ReadingsOf(OverlayConfig shown, TrayInput input, Snapshot? snapshot) =>
        snapshot is null ? Readable(shown, input) : OverlayLayout.WithUnreported(Readable(shown, input), shown, snapshot, input.Os);

    /// <summary>
    /// Whether an item reads what thermi's driver reads: one of the CPU's temperatures, powers or clocks, which read nothing or
    /// zero without it, or the CPU fan, whose board chip is not read at all without it.
    /// </summary>
    internal static bool ReadsWithTheDriver(ItemConfig item, Snapshot snapshot) =>
        (Metrics.Find(item.Metric ?? item.Auto) is { } metric
            && Metrics.DeviceOf(metric) == DeviceKind.Cpu
            && metric.Kind is SensorKind.Temperature or SensorKind.Power or SensorKind.Clock or SensorKind.Fan or SensorKind.Control)
        || (item.Sensor is { } id && SensorMap.Find(snapshot, id) is { } sensor && SensorMap.ZeroIsMissing(sensor));

    // A value the driver would read shows the lock in its place, in only the lock's room: it stays missing until the driver
    // comes, which lays the overlay out anew. The CPU's temperature and clock show it throttling.
    private static OverlayItem Marked(OverlayItem drawn, ItemConfig item, ValueHint hint, bool throttled, Snapshot snapshot, DriverOffer? offer) =>
        hint == ValueHint.NeedsDriver && offer is not null && ReadsWithTheDriver(item, snapshot)
            ? drawn with { Value = Lock, Room = Lock, Lock = offer.State }
        : throttled && Throttling.Shows(item, snapshot) ? drawn with { Throttled = true }
        : drawn;

    // A pill shows the lock once, at its first value the driver reads, so a pill of four offers one fix and not four; its
    // other such values show as missing, as they are.
    private static IReadOnlyList<OverlayItem> OncePerPill(IReadOnlyList<OverlayItem> marked, IReadOnlyList<OverlayItem> built, StyleConfig style)
    {
        var said = new HashSet<int>();
        var pills = OverlayLayout.Groups(marked, style.Layout, !style.NoLabels);
        var pillOf = pills.SelectMany((pill, at) => pill.Select(_ => at)).ToList();
        return [.. marked.Select((item, at) => item.Lock is not null && !said.Add(pillOf[at]) ? built[at] : item)];
    }

    private static ValueHint HintOf(Reading? reading, bool driverMissing) =>
        reading?.Usable is not null ? ValueHint.None
        : driverMissing ? ValueHint.NeedsDriver
        : ValueHint.ReadsNothing;

    /// <summary>
    /// thermi's own tooltip, which is also its name for Narrator: the hottest value with its level, or why there is none,
    /// then what is hidden and whether click-through is on, as "thermi · CPU 78 °C, warning · Top right hidden ·
    /// click-through on", cut to Windows' limit.
    /// </summary>
    public static string Tooltip(ThermiConfig config, TrayInput input)
    {
        var texts = input.Texts;
        var parts = new List<string> { Name };
        if (Live(input) is not { } snapshot)
        {
            parts.Add(texts.Of(TrayText.SensorsStopped));
        }
        else if (Hottest(config, snapshot, input) is { } hottest)
        {
            parts.Add(hottest);
        }

        if (input.HideOverlays)
        {
            parts.Add(texts.Of(TrayText.OverlaysHidden));
        }
        else
        {
            var names = Names.OfOverlays(config, texts);
            parts.AddRange(config.Overlays
                .Select((overlay, at) => (overlay, at))
                .Where(each => each.overlay.Hidden)
                .Select(each => texts.Format(input.Numbers, TrayText.OverlayHidden, names[each.at])));
        }

        if (config.Overlays.Any(overlay => overlay.ClickThrough))
        {
            parts.Add(texts.Of(TrayText.ClickThroughOn));
        }

        return TrayTexts.Fit([string.Join(Separator, parts)]);
    }

    /// <summary>The snapshot when it can be shown: fresh, from a service that runs, and holding what the service read.</summary>
    public static Snapshot? Live(TrayInput input) =>
        input.Service == ServiceState.Running && input.Snapshot is { } snapshot && SystemSensors.HasServiceSensors(snapshot) ? snapshot : null;

    // The value at the worst level, a temperature before any other and the hottest of them first, as its overlay shows it.
    private static string? Hottest(ThermiConfig config, Snapshot snapshot, TrayInput input)
    {
        var values = Enumerable.Range(0, config.Overlays.Count).SelectMany(overlay => Shown(config, overlay, snapshot, input)).ToList();
        if (values.Count == 0)
        {
            return null;
        }

        var (level, _, text) = values.OrderByDescending(value => value.Level).ThenByDescending(value => value.Heat).First();
        return level == Level.Normal ? text
            : input.Texts.Format(input.Numbers, TrayText.AtLevel, text, input.Texts.Of(level == Level.Critical ? TrayText.Critical : TrayText.Warning));
    }

    // Each item of an overlay that shows a value, with its level, its heat (a temperature's value, and below any of them
    // for the rest), and its label and value as the overlay shows them.
    private static IEnumerable<(Level Level, double Heat, string Text)> Shown(ThermiConfig config, int overlay, Snapshot snapshot, TrayInput input)
    {
        var items = config.Overlays[overlay].Items;
        var readings = SensorMap.Read(snapshot, config.Overlays[overlay]);
        var drawn = OverlayLayout.Build(config.Overlays[overlay], readings, input.Numbers, input.Texts, config.Temperature, input.History);
        var labels = OverlayLayout.RunLabels(items, input.Texts);
        for (var at = 0; at < items.Count; at++)
        {
            var item = items[at];
            if (OverlayLayout.ReadingOf(item, readings) is { Usable: { } value } reading && drawn.FirstOrDefault(each => each.Id == item.Id) is { } shown)
            {
                var heat = reading.Kind == SensorKind.Temperature ? value : double.MinValue;
                yield return (
                    OverlayLayout.LevelOf(item, OverlayLayout.MeterOf(item, readings)),
                    heat,
                    labels[at] is { } label ? string.Join(' ', label, shown.Value) : shown.Value);
            }
        }
    }
}
