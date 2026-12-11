using System.Text.RegularExpressions;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Rules;
using Thermi.Core.Settings;

namespace Thermi.Core.Fans;

/// <summary>A part whose temperature the safety ramp follows.</summary>
public enum Part
{
    Cpu,
    GpuCore,
    GpuHotSpot,
    GpuMemory,

    /// <summary>The board's chipset, VRM or system, which a Gigabyte board's headers left on Auto follow while thermi holds its chip.</summary>
    Board,
}

/// <summary>A part's temperature in a snapshot, by its sensor's id, and the limit the ramp to 100 % is set against.</summary>
public sealed record PartSensor(Part Part, string Id, double Limit);

/// <summary>
/// Each part's sensors and the limit of each, by vendor and family: the TjMax an Intel CPU's distances tell, AMD's own for
/// each Ryzen, each GPU vendor's for its core, hot spot and memory, or <see cref="Default"/>.
/// </summary>
public static partial class PartLimits
{
    public const double Default = 90;

    // A Ryzen 7000, 8000 or 9000 throttles at 95 °C, but a 7000 X3D at 89, under its stacked cache, and an earlier one at
    // 90; an Intel CPU without its distances to TjMax at 100, as nearly every one does.
    private const double LateRyzen = 95;
    private const double StackedRyzen = 89;
    private const double Intel = 100;

    // The names a board's chip gives its reading of the CPU: Nuvoton's and ITE's in LibreHardwareMonitor, then the kernel's.
    private static readonly string[] BoardCpuNames = ["CPU Core", "CPU", "TSI0_TEMP", "CPUTIN"];

    private static readonly Dictionary<string, Dictionary<Part, double>> GpuLimits = new(StringComparer.Ordinal)
    {
        ["GpuNvidia"] = new() { [Part.GpuCore] = Default, [Part.GpuHotSpot] = 105, [Part.GpuMemory] = 105 },
        ["GpuAmd"] = new() { [Part.GpuCore] = 100, [Part.GpuHotSpot] = 110, [Part.GpuMemory] = 105 },
        ["GpuIntel"] = new() { [Part.GpuCore] = 100, [Part.GpuHotSpot] = 105, [Part.GpuMemory] = 105 },
    };

    // A GPU's core by the names the overlay's GPU temperature picks; its hot spot and memory by LibreHardwareMonitor's names,
    // then amdgpu's.
    private static readonly Dictionary<string, Part> GpuNames = new(
        SensorRules.All[Metrics.GpuTemperature.Id].PreferredNames.Select(name => KeyValuePair.Create(name, Part.GpuCore)).Concat(
        [
            new("GPU Hot Spot", Part.GpuHotSpot), new("junction", Part.GpuHotSpot),
            new("GPU Memory Junction", Part.GpuMemory), new("GPU Memory", Part.GpuMemory), new("mem", Part.GpuMemory),
        ]),
        StringComparer.Ordinal);

    // The board's own temperatures as a known board's chip names them: its VRM runs hotter than its chipset, and its case cooler.
    private static readonly (string Name, double Limit)[] BoardNames = [("VRM", 110), ("MOS", 110), ("Chipset", Default), ("PCH", Default), ("System", 80)];

    /// <summary>The CPU's own temperature, as the overlay's CPU temperature picks it, or null where it has none.</summary>
    public static PartSensor? Cpu(Snapshot snapshot) =>
        SensorMap.Chosen(snapshot, new OverlayConfig { Items = [] })[Metrics.CpuTemperature.Id] is { } sensor
            ? new PartSensor(Part.Cpu, sensor.Id, CpuLimit(snapshot))
            : null;

    /// <summary>The board's reading of the CPU's temperature, which stands in for the CPU's own when that reads nothing.</summary>
    public static PartSensor? BoardCpu(Snapshot snapshot) =>
        BoardCpuNames.Select(name => snapshot.Sensors.FirstOrDefault(sensor => IsBoardTemperature(sensor) && sensor.Name == name))
            .OfType<RawSensor>()
            .Select(sensor => new PartSensor(Part.Cpu, sensor.Id, CpuLimit(snapshot)))
            .FirstOrDefault();

    /// <summary>Every GPU's core, hot spot and memory temperatures, each with its vendor's limit.</summary>
    public static IEnumerable<PartSensor> Gpus(Snapshot snapshot) =>
        from sensor in snapshot.Sensors
        where sensor.Type == nameof(SensorKind.Temperature)
        let limits = GpuLimits.GetValueOrDefault(sensor.HardwareType)
        where limits is not null && GpuNames.ContainsKey(sensor.Name)
        let part = GpuNames[sensor.Name]
        select new PartSensor(part, sensor.Id, limits[part]);

    /// <summary>
    /// The limit a card's own fan curve ramps to, by its hardware type: its core's, the lowest of its parts', as the
    /// temperature its firmware runs the curve against may be its hot spot's.
    /// </summary>
    public static double Card(string hardwareType) =>
        GpuLimits.TryGetValue(hardwareType, out var limits) ? limits.Values.Min() : Default;

    /// <summary>The board's chipset, VRM and system temperatures, where its chip names them.</summary>
    public static IEnumerable<PartSensor> Board(Snapshot snapshot) =>
        from sensor in snapshot.Sensors
        where IsBoardTemperature(sensor)
        let known = BoardNames.FirstOrDefault(known => sensor.Name.Contains(known.Name, StringComparison.OrdinalIgnoreCase))
        where known.Name is not null
        select new PartSensor(Part.Board, sensor.Id, known.Limit);

    /// <summary>The CPU's temperature, its own or the board's reading of it where that reads nothing, with its limit.</summary>
    public static (double Value, double Limit)? CpuReading(Snapshot snapshot) =>
        new[] { Cpu(snapshot), BoardCpu(snapshot) }
            .Select(part => Value(snapshot, part) is { } value ? (value, part!.Limit) : ((double, double)?)null)
            .FirstOrDefault(part => part is not null);

    /// <summary>The CPU's own temperature and the board's reading of it, each that reads, as a rise is judged on its own sensor.</summary>
    public static IEnumerable<(string Id, double Value)> CpuReadings(Snapshot snapshot) =>
        from part in new[] { Cpu(snapshot), BoardCpu(snapshot) }
        let value = Value(snapshot, part)
        where value is not null
        select (part.Id, value.Value);

    /// <summary>
    /// The CPU's temperatures and each GPU's that read, each with its limit, but the board's reading of the CPU while the CPU's
    /// own reads, which, as in <see cref="CpuReading"/>, is held to none.
    /// </summary>
    public static IEnumerable<(string Id, double Value, double Limit)> Readings(Snapshot snapshot) =>
        CpuReadings(snapshot).Select((part, index) => (part.Id, part.Value, index == 0 ? CpuLimit(snapshot) : double.PositiveInfinity))
            .Concat(GpuReadings(snapshot));

    /// <summary>Each GPU's temperatures that read, each with its limit.</summary>
    public static IEnumerable<(string Id, double Value, double Limit)> GpuReadings(Snapshot snapshot) =>
        from part in Gpus(snapshot)
        let value = Value(snapshot, part)
        where value is not null
        select (part.Id, value.Value, part.Limit);

    /// <summary>
    /// The CPU's limit: the TjMax an Intel CPU's distances tell, else by vendor and family, or <see cref="Default"/> for a
    /// CPU thermi does not know.
    /// </summary>
    public static double CpuLimit(Snapshot snapshot)
    {
        var temperatures = snapshot.Sensors.Where(sensor => sensor is { HardwareType: "Cpu", Type: nameof(SensorKind.Temperature) }).ToList();
        var measured = temperatures.Find(sensor => temperatures.Exists(each => each.Name == $"{sensor.Name} {SensorMap.DistanceToTjMax}"));
        if (measured is not null && TjMax(measured, snapshot) is { } tjMax)
        {
            return tjMax;
        }

        var name = temperatures.FirstOrDefault()?.Hardware ?? "";
        return name.Contains("Intel", StringComparison.Ordinal) ? Intel
            : name.Contains("Ryzen", StringComparison.Ordinal) ? Ryzen(Model().Match(name))
            : Default;
    }

    /// <summary>
    /// The limit an Intel CPU's sensor tells, its value plus its distance to TjMax: the sensor's own distance, or the CPU's
    /// first; null where it has none, or either reads the driver's missing zero or no number, which has no limit to add to.
    /// </summary>
    internal static double? TjMax(RawSensor? sensor, Snapshot snapshot)
    {
        if (sensor is not { HardwareType: "Cpu", Value: { } value } || value.Equals(0d) || !double.IsFinite(value))
        {
            return null;
        }

        var distances = snapshot.Sensors
            .Where(each => each.Hardware == sensor.Hardware && SensorMap.IsDistanceToTjMax(each) && each.Value is { } below && double.IsFinite(below))
            .ToList();
        var distance = distances.FirstOrDefault(each => each.Name == $"{sensor.Name} {SensorMap.DistanceToTjMax}") ?? distances.FirstOrDefault();
        return distance?.Value is { } below ? Math.Round(value + below) : null;
    }

    private static double? Value(Snapshot snapshot, PartSensor? part) =>
        part is not null && SensorMap.Find(snapshot, part.Id) is { } sensor ? SensorMap.ReadingOf(sensor)?.Usable : null;

    private static bool IsBoardTemperature(RawSensor sensor) =>
        sensor is { Type: nameof(SensorKind.Temperature), HardwareType: "SuperIO" or "Motherboard" } && !SensorMap.NotConnected(sensor);

    private static double Ryzen(Match model) => model.Groups["family"].Value switch
    {
        "7" when model.Groups["stacked"].Success => StackedRyzen,
        "7" or "8" or "9" => LateRyzen,
        _ => Default,
    };

    // A Ryzen's model number, as the 9950 of "AMD Ryzen 9 9950X", whose first digit is its family, and whether it is an X3D.
    [GeneratedRegex(@"\b(?<family>\d)\d{3}(?<stacked>X3D)?", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Model();
}

/// <summary>
/// The CPU's and the GPUs' temperatures a calibration reads, each snapshot's kept for <paramref name="keep"/>, which it judges
/// by their averages, never by one reading: a Ryzen 9950X at rest swings between 66 and 82 °C within a minute.
/// </summary>
public sealed class PartAverages(TimeProvider time, TimeSpan keep)
{
    private readonly List<(long At, IReadOnlyList<(string Id, double Value, double Limit)> Parts)> _reads = [];

    /// <summary>How long ago the oldest reading it keeps came.</summary>
    public TimeSpan Kept => _reads.Count == 0 ? TimeSpan.Zero : time.GetElapsedTime(_reads[0].At);

    public void Add(Snapshot snapshot)
    {
        var now = time.GetTimestamp();
        _reads.Add((now, [.. PartLimits.Readings(snapshot)]));
        _reads.RemoveAll(read => time.GetElapsedTime(read.At, now) > keep);
    }

    /// <summary>
    /// Each part's average, with its limit, over the readings that came from <paramref name="newest"/> ago to before
    /// <paramref name="oldest"/> ago.
    /// </summary>
    public Dictionary<string, (double Value, double Limit)> Average(TimeSpan newest, TimeSpan oldest)
    {
        var now = time.GetTimestamp();
        return _reads.Where(read => time.GetElapsedTime(read.At, now) is var age && age >= newest && age < oldest)
            .SelectMany(read => read.Parts)
            .GroupBy(part => part.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (group.Average(part => part.Value), group.First().Limit), StringComparer.Ordinal);
    }
}
