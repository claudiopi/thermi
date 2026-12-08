using DiskInfoToolkit.Smart;
using LibreHardwareMonitor.Hardware;

namespace Thermi.Sensors.Windows.Reading;

/// <summary>A sensor a read sends: the library's, or none for one listed while it reads nothing; with thermi's id.</summary>
internal readonly record struct SentSensor(ISensor? Sensor, string Id, SensorType Type, string Name);

/// <summary>
/// thermi's ids of each device's sensors (<see cref="LibreIds"/>), worked out again only when an update changed the sensors
/// a device lists, not each second, and kept in the order they were first sent: the pipe sends the catalog again when the
/// order changes, and the library lists a sensor it dropped and found again last. A device not updated now, whose update
/// may still be running on another thread, sends what it sent last. An NVIDIA GPU's temperatures stay listed once read:
/// the library drops its hot spots and memory temperatures each time PawnIO's read of them fails. A drive sends nothing
/// on its first read before DiskInfoToolkit has read its profile, as only then is it known as an SSD or not, which its
/// 0.9.6 id says; one it has still not read on the next, as a Storage Spaces disk or one it filters out, never is: it
/// goes out under the library's ids marked new, which <paramref name="say"/> is told once.
/// </summary>
internal sealed class SensorIds(Func<IHardware, SmartAttributeProfile> media, Action<string> say)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Device> _devices = new(StringComparer.Ordinal);

    // A drive's kind is told once: a later read whose SMART attributes failed tells it otherwise. Unknown is a drive's
    // whose profile never came, and a drive read once with none waits a read more.
    private readonly Dictionary<string, SmartAttributeProfile> _media = new(StringComparer.Ordinal);
    private readonly HashSet<string> _waited = new(StringComparer.Ordinal);

    public SensorIds()
        : this(_ => { })
    {
    }

    public SensorIds(Action<string> say)
        : this(DriveMedia.Of, say)
    {
    }

    /// <summary>What a read of <paramref name="device"/> sends, in the order it was first sent, new sensors last.</summary>
    public IReadOnlyList<SentSensor> Of(IHardware device, DeviceRead read)
    {
        var key = device.Identifier.ToString();
        lock (_lock)
        {
            var known = _devices.GetValueOrDefault(key);
            if (read != DeviceRead.Updated)
            {
                return known?.Sent ?? [];
            }

            var sensors = device.Sensors;
            if (known is not null && known.Sensors.SequenceEqual(sensors, ReferenceEqualityComparer.Instance))
            {
                return known.Sent;
            }

            if (Media(device, key) is not { } profile)
            {
                return [];
            }

            LibreSensor[] listed = [.. sensors.Select(sensor => new LibreSensor(sensor.Identifier.ToString(), sensor.SensorType, sensor.Name))];
            var ids = device.HardwareType == HardwareType.Storage && profile == SmartAttributeProfile.Unknown
                ? LibreIds.New(listed)
                : LibreIds.Of(device.HardwareType, listed, profile);
            List<SentSensor> sent = [.. sensors.Select((sensor, i) => new SentSensor(sensor, ids[i], sensor.SensorType, sensor.Name))];
            if (known is not null)
            {
                sent = InPlace(known.Sent, device.HardwareType == HardwareType.GpuNvidia ? Gone(known.Sent, sent) : sent);
            }

            if (device.HardwareType == HardwareType.GpuNvidia)
            {
                MemoryLast(sent);
            }

            _devices[key] = new Device(sensors, sent);
            return sent;
        }
    }

    // A drive's profile, or null on its first read for one DiskInfoToolkit has not read yet.
    private SmartAttributeProfile? Media(IHardware device, string key)
    {
        if (device.HardwareType != HardwareType.Storage)
        {
            return SmartAttributeProfile.Unknown;
        }

        if (!_media.TryGetValue(key, out var told))
        {
            told = media(device);
            if (told == SmartAttributeProfile.Unknown && _waited.Add(key))
            {
                return null;
            }

            if (told == SmartAttributeProfile.Unknown)
            {
                say($"DiskInfoToolkit read no profile of the drive {device.Name}, so whether it is an SSD is not known: its sensors go out "
                    + "under new ids, which no setting made before LibreHardwareMonitor 0.9.7 names.");
            }

            _media[key] = told;
        }

        return told;
    }

    // The temperatures sent before and listed no more go out reading nothing.
    private static List<SentSensor> Gone(IReadOnlyList<SentSensor> before, List<SentSensor> now)
    {
        var listed = now.Select(each => each.Id).ToHashSet(StringComparer.Ordinal);
        return [.. now, .. before.Where(each => each.Type == SensorType.Temperature && !listed.Contains(each.Id)).Select(each => each with { Sensor = null })];
    }

    // Each sensor where it was first sent, the new ones after them in the library's order.
    private static List<SentSensor> InPlace(IReadOnlyList<SentSensor> before, List<SentSensor> now)
    {
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < before.Count; i++)
        {
            at.TryAdd(before[i].Id, i);
        }

        return [.. now.OrderBy(each => at.GetValueOrDefault(each.Id, int.MaxValue))];
    }

    // NVIDIA's "GPU Memory" load shares 0.9.6's id with the bus, or with a D3D load on a card that reads no utilization
    // domain, and came after it, as 0.9.6 read it last: thermi names a repeat by its place after the first.
    private static void MemoryLast(List<SentSensor> sent)
    {
        var memory = sent.FindIndex(each => each is { Type: SensorType.Load, Name: "GPU Memory" });
        var same = memory < 0 ? -1 : sent.FindLastIndex(each => each.Id == sent[memory].Id);
        if (same > memory)
        {
            var moved = sent[memory];
            sent.RemoveAt(memory);
            sent.Insert(same, moved);
        }
    }

    private sealed record Device(ISensor[] Sensors, IReadOnlyList<SentSensor> Sent);
}
