using System.Globalization;
using LibreHardwareMonitor.Hardware;

namespace Thermi.Sensors.Windows.Reading;

/// <summary>
/// An AMD Zen CPU's ids as LibreHardwareMonitor 0.9.6 gave them. Both versions number each type in the order they make
/// its sensors: the CPU's own first, then the SMU's of its PM table, then each core's, then the CCDs' temperatures as
/// they are first read. 0.9.7 adds the Core VIDs after the first two voltages, a temperature for each core before the
/// CCDs', made whether or not it reads, and Granite Ridge's PM table, which 0.9.6 did not read: each of those is new, and
/// each sensor behind them takes back its index without them.
/// </summary>
internal static class ZenIds
{
    // Where each type's SMU sensors start, past the CPU's own: Package; Bus Speed and the cores' averages; the two SVI2
    // voltages and the Core VIDs; Tctl, Tdie and Tctl/Tdie; and no current. The CCDs' temperatures are told by name.
    private const int FirstPower = 1;
    private const int FirstClock = 3;
    private const int FirstVoltage = 3;
    private const int FirstTemperature = 3;

    // The PM tables both versions read, and Granite Ridge's, which only 0.9.7 reads, by how many sensors of each type it
    // adds; each is told by where the first core's clock and power follow it. Of the tables alike there, only Granite
    // Ridge's moves ids, and it alone reads the sensors named in GraniteRidge; of the others, the one of fewest
    // temperatures is taken, since only a core's temperatures are named "Core #N" there.
    private static readonly PmTable[] Tables =
    [
        new(Clocks: 0, Powers: 0, Voltages: 0, Temperatures: 0, Currents: 0, New: false),
        new(Clocks: 4, Powers: 1, Voltages: 1, Temperatures: 5, Currents: 3, New: false),
        new(Clocks: 3, Powers: 0, Voltages: 0, Temperatures: 1, Currents: 2, New: false),
        new(Clocks: 3, Powers: 0, Voltages: 0, Temperatures: 1, Currents: 1, New: false),
        new(Clocks: 3, Powers: 5, Voltages: 4, Temperatures: 4, Currents: 2, New: false),
        new(Clocks: 3, Powers: 6, Voltages: 6, Temperatures: 7, Currents: 5, New: true),
    ];

    private static readonly HashSet<string> GraniteRidge = new(StringComparer.Ordinal)
    {
        "CPU PPT Limit", "PPT Fast Limit", "CLDO VDDG IOD", "CLDO VDDG CCD", "CLDO VDDP", "CPU Temperature Limit",
    };

    /// <summary>Whether <paramref name="sensors"/> are a Zen CPU's, which alone reads the cores' average effective clock.</summary>
    public static bool IsZen(IReadOnlyList<LibreSensor> sensors) =>
        sensors.Any(sensor => sensor is { Type: SensorType.Clock, Name: "Cores (Average Effective)" });

    /// <summary>
    /// Each sensor's 0.9.6 id, or null for one 0.9.7 numbers as 0.9.6 did. A CPU whose PM table cannot be told, as one whose
    /// cores read no clock, has every sensor of a type the table moves past the CPU's own marked new: none can be placed.
    /// </summary>
    public static Func<int, Place, string?> Rule(IReadOnlyList<LibreSensor> sensors, Place?[] places)
    {
        var cores = sensors.Select(sensor => Core(sensor.Name)).OfType<int>().Distinct().Count();
        var clock = First(sensors, places, SensorType.Clock, "") - FirstClock;
        var power = First(sensors, places, SensorType.Power, " (SMU)") - FirstPower;
        var alike = Tables.Where(table => table.Clocks == clock && (power is null || table.Powers == power)).ToList();
        var table = alike.Count == 1 ? alike[0]
            : sensors.Any(sensor => GraniteRidge.Contains(sensor.Name)) ? alike.Find(each => each.New)
            : alike.Where(each => !each.New).MinBy(each => each.Temperatures);
        return (i, place) => table is null ? Unplaced(place) : Old(sensors[i], place, table, cores);
    }

    private static string? Old(LibreSensor sensor, Place place, PmTable table, int cores)
    {
        var index = place.Index;
        int? old = sensor switch
        {
            { Type: SensorType.Clock } => Behind(index, FirstClock, table.Clocks, table.New),
            { Type: SensorType.Power } => Behind(index, FirstPower, table.Powers, table.New),
            { Type: SensorType.Current } => Behind(index, 0, table.Currents, table.New),
            { Type: SensorType.Voltage } when index < FirstVoltage - 1 => index,
            { Type: SensorType.Voltage } when index == FirstVoltage - 1 => null,
            { Type: SensorType.Voltage } => Behind(index - 1, FirstVoltage - 1, table.Voltages, table.New),
            { Type: SensorType.Temperature } when index < FirstTemperature => index,
            { Type: SensorType.Temperature } when sensor.Name.StartsWith("CCD", StringComparison.Ordinal) =>
                index - cores - (table.New ? table.Temperatures : 0),
            { Type: SensorType.Temperature } when Core(sensor.Name) is not null && index >= FirstTemperature + table.Temperatures => null,
            { Type: SensorType.Temperature } => Behind(index, FirstTemperature, table.Temperatures, table.New),
            _ => index,
        };
        return old is { } at ? (at == index ? null : place.With(at)) : place.New();
    }

    // An index past the CPU's own sensors and a table's: those of a table only 0.9.7 reads are new, and those after it
    // take back their place.
    private static int? Behind(int index, int first, int count, bool fresh) =>
        index < first || !fresh ? index
        : index < first + count ? null
        : index - count;

    // Where the table is not known, of the types it moves only the CPU's own sensors keep their ids.
    private static string? Unplaced(Place place) =>
        (place.Type, place.Index) switch
        {
            ("power", < FirstPower) or ("clock", < FirstClock) or ("voltage", < FirstVoltage - 1) or ("temperature", < FirstTemperature) => null,
            ("power" or "clock" or "voltage" or "temperature" or "current", _) => place.New(),
            _ => null,
        };

    // The lowest index of a core's sensor of <paramref name="type"/>, named "Core #N" and then <paramref name="suffix"/>.
    private static int? First(IReadOnlyList<LibreSensor> sensors, Place?[] places, SensorType type, string suffix) =>
        sensors.Select((sensor, i) => (Sensor: sensor, Place: places[i]))
            .Where(each => each.Sensor.Type == type && each.Sensor.Name.EndsWith(suffix, StringComparison.Ordinal)
                && Core(each.Sensor.Name[..^suffix.Length]) is not null)
            .Min(each => each.Place?.Index);

    // The core's number in a name as "Core #N", or null for another name.
    private static int? Core(string name) =>
        name.StartsWith("Core #", StringComparison.Ordinal)
        && int.TryParse(name.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out var core)
            ? core
            : null;

    private sealed record PmTable(int Clocks, int Powers, int Voltages, int Temperatures, int Currents, bool New);
}
