using System.Text.Json.Nodes;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Rates;
using Thermi.Sensors.MacOS.Source;

namespace Thermi.Sensors.MacOS.Reading;

/// <summary>
/// The drives, as their block storage drivers count what they moved: the rates read and written, and the share of the
/// second they were busy, as the time spent reading and writing, which Windows' Total Activity is. A disk image is a file
/// on a drive, and no drive of its own. A drive taken out has its counts forgotten, so the next one macOS gives its name
/// starts afresh.
/// </summary>
internal sealed class DriveReader
{
    private const string HardwareType = "Storage";
    private const string Driver = "IOBlockStorageDriver";
    private const string Statistics = "Statistics";
    private const string Device = MacJson.Child + "BSD Name";
    private const string Product = MacJson.Parent + "Device Characteristics/Product Name";
    private const string Location = MacJson.Parent + "Protocol Characteristics/Physical Interconnect Location";
    private const string DiskImage = "Disk Image";
    private const double NanosecondsPerSecond = 1e9;

    private static readonly string[] Keys = [Statistics, Device, Product, Location];

    private readonly Counters _counters = new();
    private HashSet<string> _drives = new(StringComparer.Ordinal);

    public IEnumerable<RawSensor> Read(IMac mac, double? at)
    {
        var sensors = new List<RawSensor>();
        var drives = new HashSet<string>(StringComparer.Ordinal);
        foreach (var drive in mac.Registry(Driver, Keys))
        {
            if (MacJson.Text(drive[Device]) is not { } device || Image(drive) || drive[Statistics] is not JsonObject statistics)
            {
                continue;
            }

            drives.Add(device);

            var model = MacJson.Text(drive[Product])?.Trim() is { Length: > 0 } named ? named : device;
            RawSensor Sensor(string type, int index, string name, double? value)
            {
                return new($"/storage/{device}/{type.ToLowerInvariant()}/{index}", HardwareType, model, type, name, value);
            }

            double? Count(string key)
            {
                return MacJson.Number(statistics[key]);
            }

            var busy = _counters.Rate($"{device}/busy", Count("Total Time (Read)") + Count("Total Time (Write)"), at);
            sensors.Add(Sensor("Load", 0, "Total Activity", busy is { } spent ? Math.Min(100, 100 * spent / NanosecondsPerSecond) : null));
            sensors.Add(Sensor("Throughput", 0, "Read Rate", _counters.Rate($"{device}/read", Count("Bytes (Read)"), at)));
            sensors.Add(Sensor("Throughput", 1, "Write Rate", _counters.Rate($"{device}/write", Count("Bytes (Write)"), at)));
        }

        foreach (var gone in _drives.Except(drives, StringComparer.Ordinal))
        {
            _counters.Forget($"{gone}/busy");
            _counters.Forget($"{gone}/read");
            _counters.Forget($"{gone}/write");
        }

        _drives = drives;
        return sensors;
    }

    // macOS's disk images say they are, by their product's name, and one in a file by where it connects too; some tell
    // only the first.
    private static bool Image(JsonObject drive) => MacJson.Text(drive[Location]) == "File" || MacJson.Text(drive[Product]) == DiskImage;
}
