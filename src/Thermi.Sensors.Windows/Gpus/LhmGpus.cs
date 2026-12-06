using LibreHardwareMonitor.Hardware;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Gpus;
using Thermi.Sensors.Windows.Reading;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Foundation;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>What the GPUs' process reads a line from each second: the library's GPUs, or in tests a recording's.</summary>
internal interface IGpuSource : IDisposable
{
    Task<GpuLine> ReadAsync(CancellationToken stop);
}

/// <summary>The GPUs to read, opened once.</summary>
internal interface IGpuDevices : IDisposable
{
    Task<IReadOnlyList<GpuDevice>> OpenAsync();
}

/// <summary>
/// LibreHardwareMonitor's GPUs, in the GPUs' process alone. The CPU group opens too where Windows lists an Intel display
/// adapter, or cannot list them, since the library builds Intel's GPUs only with it; it is never updated. Opening reads
/// each core with the thread pinned to it, above any game's thread (docs/adr/0029-a-pinned-update-outranks-any-game.md).
/// NVIDIA's power topology is left out (<see cref="NvidiaPowerTopology"/>).
/// </summary>
internal sealed class LhmGpus(bool cpuGroup) : IGpuDevices
{
    // The display adapters' setup class, as devmgmt.msc lists them.
    private const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";

    private readonly Computer _computer = new() { IsGpuEnabled = true, IsCpuEnabled = cpuGroup };
    private readonly UpdateThreads _threads = new();

    /// <summary>The GPUs, with the CPU group as Windows' display adapters ask.</summary>
    public static LhmGpus OfThisPc() => new(IntelAdapters.OpenCpuGroup(DisplayAdapters()));

    public async Task<IReadOnlyList<GpuDevice>> OpenAsync()
    {
        await _threads.Run(_computer.Open, pins: true);
        foreach (var gpu in _computer.Hardware)
        {
            NvidiaPowerTopology.Leave(gpu);
        }

        return [.. _computer.Hardware
            .Where(hardware => hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .SelectMany(LhmSensorSource.Each)
            .Select(device => new GpuDevice(device.Identifier.ToString(), device.Name, () => _threads.Run(device.Update), read => Sensors(device, read)))];
    }

    // The library is left to the process's end, which closes its handles even under an update still running.
    public void Dispose() => _threads.Dispose();

    // Read each second, a GPU's speeds always hold.
    private static List<RawSensor> Sensors(IHardware device, DeviceRead read)
    {
        var sensors = new List<RawSensor>();
        LhmSensorSource.Collect(device, sensors, read, speedsHold: true);
        return sensors;
    }

    // Present display adapters' device ids, or null when Windows cannot list them.
    private static unsafe string[]? DisplayAdapters()
    {
        const uint flags = SensorPInvoke.CM_GETIDLIST_FILTER_CLASS | SensorPInvoke.CM_GETIDLIST_FILTER_PRESENT;
        if (SensorPInvoke.CM_Get_Device_ID_List_Size(out var length, DisplayClass, flags) != CONFIGRET.CR_SUCCESS)
        {
            return null;
        }

        var ids = new char[length];
        fixed (char* buffer = ids)
        {
            return SensorPInvoke.CM_Get_Device_ID_List(DisplayClass, new PZZWSTR(buffer), length, flags) == CONFIGRET.CR_SUCCESS
                ? new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                : null;
        }
    }
}
