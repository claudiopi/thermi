using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Gpus;
using Thermi.Sensors.Windows.Reading;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>A GPU the GPUs' process reads: its id and name, its update, and its sensors as a read left them.</summary>
internal sealed record GpuDevice(string Id, string Name, Func<Task> Update, Func<DeviceRead, IReadOnlyList<RawSensor>> Sensors);

/// <summary>
/// The GPUs' process's reads, a line each (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md). The GPUs are
/// opened once, and each updated within the patience, as the host's devices are. One whose update failed or stalled rests
/// <see cref="Rest"/> and is never updated again here: once its rest passed, the line asks for a successor, a new process
/// that opens the GPUs afresh, as opening them again in place reloads neither NVML's handles nor NVAPI
/// (docs/adr/0025-a-resetting-gpu-is-left-alone.md). An update still running past the read limit calls <c>hung</c>.
/// </summary>
internal sealed class GpuReads : IGpuSource
{
    /// <summary>How long a GPU whose update failed or stalled is left alone: its driver may be resetting after a TDR.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromMinutes(1);

    private readonly IGpuDevices _gpus;
    private readonly DeviceUpdates _updates;
    private List<SlowRead> _slow = [];
    private IReadOnlyList<GpuDevice>? _devices;

    public GpuReads(TimeProvider time, IGpuDevices gpus, TimeSpan patience, Action hung)
    {
        _gpus = gpus;
        _updates = new DeviceUpdates(time, Said, hung, patience);
    }

    public async Task<GpuLine> ReadAsync(CancellationToken stop)
    {
        _devices ??= await _gpus.OpenAsync();
        var read = await _updates.UpdateAsync([.. _devices.Select(gpu => new DeviceUpdate(gpu.Id, gpu.Name, gpu.Update, Due: true) { Rest = Rest })], stop);
        var stamps = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var gpu in _devices)
        {
            if (_updates.ReadAt(gpu.Id) is { } at)
            {
                stamps[gpu.Id] = at;
            }
        }

        var slow = _slow;
        _slow = [];
        return new GpuLine([.. _devices.SelectMany(gpu => gpu.Sensors(read[gpu.Id]))])
        {
            Read = stamps,
            Slow = slow,
            Successor = _devices.Any(gpu => _updates.Woke(gpu.Id)),
        };
    }

    public void Dispose() => _gpus.Dispose();

    // Named as the host names the device's sensors, so it tells a GPU it kept by its name.
    private void Said(string name, TimeSpan took, Exception? failed) =>
        _slow.Add(new SlowRead(ReadingRules.NameOf(name), took.TotalSeconds, failed is null ? null : $"{failed.GetType().Name}: {failed.Message}"));
}
