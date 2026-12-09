using System.Globalization;
using DiskInfoToolkit.Smart;
using LibreHardwareMonitor.Hardware;

namespace Thermi.Sensors.Windows.Reading;

/// <summary>A sensor of one device as LibreHardwareMonitor names it: its id, its type and its name.</summary>
internal readonly record struct LibreSensor(string Id, SensorType Type, string Name);

/// <summary>
/// thermi's id for each sensor LibreHardwareMonitor 0.9.7 reads (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md):
/// the id 0.9.6 gave a sensor it had, which the settings, the person's names, the history and the fans keep, and for a
/// sensor new in 0.9.7 the library's id with its index marked <see cref="NewMark"/>, which no 0.9.6 id has. Only the
/// devices whose ids moved are named otherwise: NVIDIA's GPUs, AMD's and Intel's GPU memory, drives and Zen CPUs
/// (<see cref="ZenIds"/>). A table of ids alone cannot do it: the old ids follow from the sensors' names and counts.
/// </summary>
internal static class LibreIds
{
    /// <summary>What starts the index of a sensor 0.9.6 did not have.</summary>
    public const char NewMark = 'n';

    // 0.9.6 numbered NVIDIA's loads by NVAPI's utilization domain, and "GPU Memory" as the bus's, which thermi tells from
    // the bus as it follows it (SensorIds); 0.9.7 numbers them in a row with "GPU Memory" after them.
    private static readonly Dictionary<string, int> NvidiaDomains = new(StringComparer.Ordinal)
    {
        ["GPU Core"] = 0,
        ["GPU Memory Controller"] = 1,
        ["GPU Video Engine"] = 2,
        ["GPU Bus"] = 3,
    };

    // A drive's sensors as 0.9.6 numbered them, by type; any other is a SMART attribute's, numbered by DiskInfoToolkit 2.
    private static readonly Dictionary<string, int[]> DriveIndices = new(StringComparer.Ordinal)
    {
        ["temperature"] = [0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 11],
        ["level"] = [20],
        ["data"] = [21, 22, 31, 32],
        ["factor"] = [23, 24],
        ["load"] = [30, 51, 52, 53],
        ["throughput"] = [54, 55],
    };

    /// <summary>
    /// thermi's id for each of <paramref name="sensors"/>, all of one device of <paramref name="hardware"/>, in their order;
    /// a drive's as DiskInfoToolkit reads it, by <paramref name="media"/> (<see cref="DriveMedia"/>).
    /// </summary>
    public static string[] Of(HardwareType hardware, IReadOnlyList<LibreSensor> sensors, SmartAttributeProfile media)
    {
        var places = sensors.Select(sensor => Place.Parse(sensor.Id)).ToArray();
        var rule = Rule(hardware, sensors, places, media);
        return [.. sensors.Select((sensor, i) => places[i] is { } place && rule?.Invoke(i, place) is { } id ? id : sensor.Id)];
    }

    /// <summary>The library's id of each of <paramref name="sensors"/>, its index marked new.</summary>
    public static string[] New(IReadOnlyList<LibreSensor> sensors) => [.. sensors.Select(sensor => Place.Parse(sensor.Id)?.New() ?? sensor.Id)];

    // How a device's ids moved, or null for one whose ids did not: AMD's and Intel's GPUs read their memory in data, as
    // NVIDIA's do, where 0.9.6 read SmallData that thermi never showed.
    private static Func<int, Place, string?>? Rule(HardwareType hardware, IReadOnlyList<LibreSensor> sensors, Place?[] places, SmartAttributeProfile media)
    {
        if (hardware == HardwareType.GpuNvidia)
        {
            return Nvidia(sensors, places);
        }

        if (hardware is HardwareType.GpuAmd or HardwareType.GpuIntel)
        {
            return (i, place) => sensors[i].Type == SensorType.Data ? place.New() : null;
        }

        if (hardware == HardwareType.Storage)
        {
            return Drive(places, media);
        }

        return hardware == HardwareType.Cpu && ZenIds.IsZen(sensors) ? ZenIds.Rule(sensors, places) : null;
    }

    // Its hot spots and memory temperatures, which PawnIO's module reads, and its memory in data, which 0.9.6 read as
    // SmallData that thermi never showed, are new. Its D3D loads follow the domains', "GPU Memory" and the power
    // topology's in 0.9.7, and followed them in 0.9.6 one place further, but from 0 on a card that read neither domain
    // nor power, where 0.9.7 starts them at 1 behind "GPU Memory".
    private static Func<int, Place, string?> Nvidia(IReadOnlyList<LibreSensor> sensors, Place?[] places)
    {
        var domains = sensors.Count(sensor => sensor.Type == SensorType.Load && NvidiaDomains.ContainsKey(sensor.Name));
        var d3d = sensors.Select((sensor, i) => sensor.Type == SensorType.Load && IsD3d(sensor.Name) ? places[i]?.Index : null).Min();
        var bare = domains == 0 && d3d == 1;
        return (i, place) => sensors[i] switch
        {
            { Type: SensorType.Load } load when NvidiaDomains.TryGetValue(load.Name, out var domain) => place.With(domain),
            { Type: SensorType.Load, Name: "GPU Memory" } => place.With(3),
            { Type: SensorType.Load, Name: "GPU Power" or "GPU Board Power" } => place.With(place.Index - 1),
            { Type: SensorType.Load } load when bare && IsD3d(load.Name) => place.With(place.Index - 1),
            { Type: SensorType.Temperature } temperature when Numbered(temperature.Name, "GPU Hot Spot #") || Numbered(temperature.Name, "GPU Memory #") =>
                place.New(),
            { Type: SensorType.Data } => place.New(),
            _ => null,
        };
    }

    // 0.9.6 named a drive "nvme", "ssd" or "hdd" by its kind, with the number Windows gives it, which 0.9.7 keeps beside
    // how it is attached. NVMe's spare levels, which 0.9.7 numbers 25 to 27, 0.9.6 numbered 100 to 102. DiskInfoToolkit
    // 1 told an SSD by its rotation rate or its maker's SMART attributes, and 2 only by the latter, in the profile it
    // reads a drive by: the generic one is a spinning disk's, or one it does not know.
    private static Func<int, Place, string?> Drive(Place?[] places, SmartAttributeProfile media)
    {
        var device = places.FirstOrDefault(place => place is not null)?.Device ?? "";
        var number = device[(device.LastIndexOf('/') + 1)..];
        var kind = device.StartsWith("/nvme/", StringComparison.Ordinal) || media == SmartAttributeProfile.NVMe ? "nvme"
            : media == SmartAttributeProfile.Smart ? "hdd"
            : "ssd";
        var numbered = number.Length > 0 && number.All(char.IsAsciiDigit);
        return (_, place) => place switch
        {
            _ when !numbered => place.New(),
            { Type: "level", Index: >= 25 and <= 27 } => Place.Id($"/{kind}/{number}", place.Type, place.Index + 75),
            _ when DriveIndices.GetValueOrDefault(place.Type)?.Contains(place.Index) == true => Place.Id($"/{kind}/{number}", place.Type, place.Index),
            _ => Place.Id($"/{kind}/{number}", place.Type, NewMark, place.Index),
        };
    }

    private static bool IsD3d(string name) => name.StartsWith("D3D ", StringComparison.Ordinal);

    private static bool Numbered(string name, string prefix) =>
        name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length && name[prefix.Length..].All(char.IsAsciiDigit);
}

/// <summary>A library's id as its device's id, its type and its index, as "/amdcpu/0", "temperature" and 3.</summary>
internal sealed record Place(string Device, string Type, int Index)
{
    /// <summary>The place of <paramref name="id"/>, or null for one whose index is no number.</summary>
    public static Place? Parse(string id)
    {
        var index = id.LastIndexOf('/');
        var type = index > 0 ? id.LastIndexOf('/', index - 1) : -1;
        return type > 0 && int.TryParse(id.AsSpan(index + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? new Place(id[..type], id[(type + 1)..index], number)
            : null;
    }

    public static string Id(string device, string type, int index) => string.Create(CultureInfo.InvariantCulture, $"{device}/{type}/{index}");

    public static string Id(string device, string type, char mark, int index) =>
        string.Create(CultureInfo.InvariantCulture, $"{device}/{type}/{mark}{index}");

    /// <summary>The id of this device and type at <paramref name="index"/>.</summary>
    public string With(int index) => Id(Device, Type, index);

    /// <summary>The id of a sensor new in 0.9.7, which no 0.9.6 id has.</summary>
    public string New() => Id(Device, Type, LibreIds.NewMark, Index);
}
