extern alias sensors;

using sensors::Thermi.Sensors.Windows.Children;
using sensors::Thermi.Sensors.Windows.Reading;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;

namespace Thermi.Windows.Tests.Sensors.Children;

/// <summary>
/// A recording's devices of a kind as a child's, each update counted and answered as <paramref name="update"/> says, given
/// the device's id and its update's count.
/// </summary>
internal sealed class RecordedChild(string recording, Func<RawSensor, bool> kind, Func<string, int, Task> update) : IChildDevices
{
    private readonly Dictionary<string, int> _updates = new(StringComparer.Ordinal);

    public int Opened { get; private set; }

    public MmcssJoin? Joined => null;

    // A recording runs no library, nor its loop.
    public bool NvidiaLoopStopped => true;

    public int Updates(string id) => _updates.GetValueOrDefault(id);

    public Task<IReadOnlyList<ChildDevice>> OpenAsync()
    {
        Opened++;
        IReadOnlyList<ChildDevice> devices = [.. TestRecordings.Read(recording).Sensors.Where(kind)
            .GroupBy(SensorMap.DeviceIdOf)
            .Select(device => new ChildDevice(device.Key, device.First().Hardware, () => Update(device.Key), read => Sensors([.. device], read)))];
        return Task.FromResult(devices);
    }

    public void Dispose()
    {
    }

    private static List<RawSensor> Sensors(List<RawSensor> device, DeviceRead read) =>
        read == DeviceRead.Failed ? [] : [.. device.Select(sensor => read == DeviceRead.Missing ? sensor with { Value = null } : sensor)];

    private Task Update(string id)
    {
        var count = _updates[id] = _updates.GetValueOrDefault(id) + 1;
        return update(id, count);
    }
}
