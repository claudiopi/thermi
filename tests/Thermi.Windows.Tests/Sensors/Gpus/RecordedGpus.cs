extern alias sensors;

using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Gpus;
using sensors::Thermi.Sensors.Windows.Reading;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Gpus;

namespace Thermi.Windows.Tests.Sensors.Gpus;

/// <summary>The recording's GPUs as a child's devices on a fake clock, each update counted.</summary>
internal sealed class RecordedGpus(FakeTimeProvider clock) : IGpuDevices
{
    private readonly Dictionary<string, int> _updates = new(StringComparer.Ordinal);

    public int Opened { get; private set; }

    public int Updates(string id) => _updates.GetValueOrDefault(id);

    public Task<IReadOnlyList<GpuDevice>> OpenAsync()
    {
        Opened++;
        IReadOnlyList<GpuDevice> devices = [.. GpuTestModes.Recorded.Sensors.Where(GpuTestModes.IsGpu)
            .GroupBy(sensor => GpuLines.DeviceOf(sensor.Id))
            .Select(device => new GpuDevice(device.Key, device.First().Hardware, () => Update(device.Key), read => Sensors([.. device], read)))];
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
        return id switch
        {
            "/gpu-nvidia/0" when count == 2 => Task.FromException(new IOException("The driver reset.")),
            "/gpu-amd/0" when count > 70 => Task.Delay(Timeout.InfiniteTimeSpan, clock),
            _ => Task.CompletedTask,
        };
    }
}
