using LibreHardwareMonitor.Hardware;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Core.Sensors.Gpus;
using Thermi.Sensors.Windows.Children;
using Thermi.Sensors.Windows.Reading;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Foundation;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>
/// LibreHardwareMonitor's GPUs, in the GPUs' process alone. The CPU group opens too where Windows lists an Intel display
/// adapter, or cannot list them, since the library builds Intel's GPUs only with it; it is never updated. Opening reads
/// each core with the thread pinned to it, above any game's thread (docs/adr/0029-a-pinned-update-outranks-any-game.md).
/// </summary>
internal sealed class LhmGpus(bool cpuGroup, TimeProvider time) : IChildDevices
{
    // The display adapters' setup class, as devmgmt.msc lists them.
    private const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";

    private readonly Computer _computer = new() { IsGpuEnabled = true, IsCpuEnabled = cpuGroup };
    private readonly UpdateThreads _threads = new();
    private readonly SensorIds _ids = new();

    /// <summary>The GPUs, with the CPU group as Windows' display adapters ask.</summary>
    public static LhmGpus OfThisPc(TimeProvider time) => new(IntelAdapters.OpenCpuGroup(DisplayAdapters()), time);

    /// <summary>None: the GPUs' child tells no join of the CPU group's opening, which never updates it.</summary>
    public MmcssJoin? Joined => null;

    public bool NvidiaLoopStopped { get; private set; }

    public IReadOnlyList<CoolerControl> Coolers { get; private set; } = [];

    // The NVIDIA loop is stopped first, before it can look for GPUs on its own.
    public async Task<IReadOnlyList<ChildDevice>> OpenAsync()
    {
        await _threads.Run(_computer.Open, pins: true);
        NvidiaLoopStopped = await NvidiaLoop.StopAsync(_computer, time);
        NvidiaPowerTopology.LeaveAll(_computer);
        Coolers = CoolersOf(_computer);

        return [.. _computer.Hardware
            .Where(hardware => hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .SelectMany(LhmSensorSource.Each)
            .Select(device => new ChildDevice(device.Identifier.ToString(), device.Name, () => _threads.Run(device.Update), read => Sensors(device, read)))];
    }

    // The library is left to the process's end, which closes its handles even under an update still running.
    public void Dispose() => _threads.Dispose();

    // Read each second, a GPU's speeds always hold.
    private List<RawSensor> Sensors(IHardware device, DeviceRead read)
    {
        var sensors = new List<RawSensor>();
        LhmSensorSource.Collect(device, sensors, read, speedsHold: true, _ids);
        return sensors;
    }

    // NVIDIA's coolers, through NVAPI, whose control's lowest value is the driver's own minimum, and AMD's, through Overdrive
    // 5, which the host offers only once a calibration saw one follow, as that call does nothing from RX 6000 on.
    private static CoolerControl[] CoolersOf(Computer computer) =>
        [.. computer.Hardware
            .Where(hardware => hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd)
            .SelectMany(hardware => hardware.Sensors.Where(sensor => sensor is { SensorType: SensorType.Control, Control: not null })
                .Select(sensor => new CoolerControl(
                    new CoolerOffer(sensor.Identifier.ToString(), sensor.Name, hardware.HardwareType.ToString(), sensor.Control.MinSoftwareValue),
                    sensor.Control)))];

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
