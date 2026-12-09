using LibreHardwareMonitor.Hardware;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Children;
using Thermi.Sensors.Windows.Reading;

namespace Thermi.Sensors.Windows.Cpu;

/// <summary>
/// LibreHardwareMonitor's CPU group, in the CPU's process alone (docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md):
/// the only code of the library that pins its thread to each core, its opening as its updates, which run above any game's
/// thread (docs/adr/0029-a-pinned-update-outranks-any-game.md), so a read a thread above that still starves holds back only
/// this process's collections.
/// </summary>
internal sealed class LhmCpu : IChildDevices
{
    private readonly Computer _computer = new() { IsCpuEnabled = true };
    private readonly UpdateThreads _threads = new();
    private readonly SensorIds _ids = new();

    public MmcssJoin? Joined => _threads.Joined;

    /// <summary>False: the CPU's child opens no GPU, so its host never asks.</summary>
    public bool NvidiaLoopStopped => false;

    public async Task<IReadOnlyList<ChildDevice>> OpenAsync()
    {
        await _threads.Run(_computer.Open, pins: true);
        return [.. _computer.Hardware
            .SelectMany(LhmSensorSource.Each)
            .Select(device => new ChildDevice(
                device.Identifier.ToString(), device.Name, () => _threads.Run(device.Update, pins: true), read => Sensors(device, read)))];
    }

    // The library is left to the process's end, which closes its handles even under an update still running.
    public void Dispose() => _threads.Dispose();

    private List<RawSensor> Sensors(IHardware device, DeviceRead read)
    {
        var sensors = new List<RawSensor>();
        LhmSensorSource.Collect(device, sensors, read, speedsHold: true, _ids);
        return sensors;
    }
}
