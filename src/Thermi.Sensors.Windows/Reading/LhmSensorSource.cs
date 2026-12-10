using LibreHardwareMonitor.Hardware;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Gpus;
using Thermi.Sensors.Windows.Service;

namespace Thermi.Sensors.Windows.Reading;

/// <summary>
/// LibreHardwareMonitor in the host, or every device of it in a dump: the host's CPU and GPUs are read in processes of
/// their own (docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md,
/// docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md), through <c>Cpu/LhmCpu.cs</c> and <c>Gpus/LhmGpus.cs</c>,
/// so it reads them only when <c>all</c> says, as for a dump; and so only then does a thread of it pin itself to each core.
/// Drives are updated every <see cref="StorageEvery"/> and send their
/// last values between: each of their updates reads SMART and opens every volume, about 3 ms of CPU and a round of disk
/// requests, for values that change slowly. A device whose update stalls past <c>patience</c> or fails holds back none
/// of the others (<see cref="DeviceUpdates"/>), and <c>slow</c> is told its name, how long it took and how it failed;
/// <c>say</c> is told a drive whose sensors go out under new ids (<see cref="SensorIds"/>).
/// </summary>
internal sealed class LhmSensorSource(TimeProvider time, Action<string> say, Action<string, TimeSpan, Exception?> slow, TimeSpan patience, bool all)
    : ISensorSource, IBoardSource
{
    public static readonly TimeSpan StorageEvery = TimeSpan.FromSeconds(5);

    private const int FreeSpace = 31;
    private const int TotalSpace = 32;
    private const double Gibibyte = 1L << 30;

    private readonly Computer _computer = new()
    {
        IsCpuEnabled = all,
        IsGpuEnabled = all,
        IsMemoryEnabled = true,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true,
        IsNetworkEnabled = true,
        IsStorageEnabled = true,
        IsBatteryEnabled = true,
    };

    private readonly NetworkAdapters _adapters = new();

    // Stopping the service may close the library while a read is still running on another thread.
    private readonly SemaphoreSlim _gate = new(1);
    private readonly ReadPace _reads = new(time, TimeSpan.Zero);
    private readonly ReadPace _drives = new(time, StorageEvery);
    private readonly ReadPace _rescans = new(time, RescanEvery);
    private readonly DeviceUpdates _updates = DeviceUpdates.Host(time, slow, patience, SnapshotBroadcast.End);
    private readonly UpdateThreads _threads = new();
    private readonly SensorIds _ids = new(say);
    private bool _open;
    private bool _boardOpen;
    private bool _leaveOpen;

    /// <summary>
    /// How often the kinds of hardware that come and go while Windows runs are looked for again: a USB drive or a USB fan or
    /// pump controller would otherwise appear only once the service restarts, and an external GPU or a GPU driver updated
    /// under the host until the next GPUs' process.
    /// </summary>
    public static TimeSpan RescanEvery { get; } = TimeSpan.FromMinutes(10);

    public async Task<Snapshot> ReadAsync(CancellationToken stop)
    {
        await _gate.WaitAsync(stop);
        try
        {
            await OpenOrRescanAsync();
            var adapters = _adapters.Of([.. _computer.Hardware
                .Where(hardware => hardware.HardwareType == HardwareType.Network)
                .Select(hardware => hardware.Identifier.ToString())]);

            var drivesDue = _drives.Due;
            _reads.Updated();
            if (drivesDue)
            {
                _drives.Updated();
            }

            // A filter's layer repeats its adapter's traffic, and a PC has a few for each adapter: it is neither read nor sent.
            var devices = _computer.Hardware
                .Where(hardware => adapters.GetValueOrDefault(hardware.Identifier.ToString()) != AdapterKind.Layer)
                .SelectMany(hardware => Each(hardware).Select(device => (Device: device, Pace: PaceOf(hardware))))
                .ToList();
            var read = await _updates.UpdateAsync(
                [.. devices.Select(each => new DeviceUpdate(
                    each.Device.Identifier.ToString(),
                    each.Device.Name,
                    () => _threads.Run(each.Device.Update, pins: each.Device.HardwareType == HardwareType.Cpu),
                    Due: each.Pace == _reads || drivesDue))],
                stop);
            var sensors = new List<RawSensor>();
            foreach (var (device, pace) in devices)
            {
                Collect(device, sensors, read[device.Identifier.ToString()], pace.SpeedsHold, _ids);
            }

            List<string> virtualAdapters = [.. adapters.Where(adapter => adapter.Value == AdapterKind.Virtual).Select(adapter => adapter.Key)];
            var sampled = ReadingRules.Sampled(sensors);
            return new Snapshot(sampled) { VirtualAdapters = virtualAdapters.Count > 0 ? virtualAdapters : null };
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// The board's device, its group opened alone where nothing is open yet, as a start that finds a fan a crashed run held
    /// sets it before it opens anything else (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md);
    /// the first read opens the rest. Opening the board writes no header; opening it again, as one that missed a chip a
    /// crashed run held, opens its group alone again.
    /// </summary>
    public IHardware? Board(bool again)
    {
        _gate.Wait();
        try
        {
            if (!_open && !_boardOpen)
            {
                Enable(false);
                _computer.Open();
                _boardOpen = true;
            }
            else if (again)
            {
                _computer.IsMotherboardEnabled = false;
                _computer.IsMotherboardEnabled = true;
            }

            return _computer.Hardware.FirstOrDefault(hardware => hardware.HardwareType == HardwareType.Motherboard);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void LeaveOpen() => _leaveOpen = true;

    // An update still running when the service stops is left to the process's end, which closes the library's handles too;
    // so is a library a crashed run's fans were set through, whose close would restore that run's duties as the board's.
    public void Dispose()
    {
        _gate.Wait();
        try
        {
            if ((_open || _boardOpen) && !_updates.Busy && !_leaveOpen)
            {
                _computer.Close();
                _open = false;
            }
        }
        finally
        {
            _threads.Dispose();
            _gate.Release();
            _gate.Dispose();
        }
    }

    // A device and the ones on it, each updated on its own, as the library's own update visits them.
    internal static IEnumerable<IHardware> Each(IHardware hardware) => [hardware, .. hardware.SubHardware.SelectMany(Each)];

    private ReadPace PaceOf(IHardware hardware) => hardware.HardwareType == HardwareType.Storage ? _drives : _reads;

    /// <summary>How the last update that pinned joined MMCSS's class; null where none did, as in a host.</summary>
    public MmcssJoin? Joined => _threads.Joined;

    // Opening reads each core's id and clock with the thread pinned to it, as the CPU's update does: in a dump alone.
    private async Task OpenOrRescanAsync()
    {
        if (_boardOpen && !_open)
        {
            await _threads.Run(() => Enable(true));
            _open = true;
            _rescans.Updated();
            _drives.Found();
        }

        if (!_open)
        {
            await _threads.Run(_computer.Open, pins: all);
            await NvidiaLoop.StopAsync(_computer, time);
            NvidiaPowerTopology.LeaveAll(_computer);
            _open = true;
            _rescans.Updated();
            _drives.Found();
        }

        // Not while a stalled update runs: looking again closes the devices it may be updating.
        if (_rescans.Due && !_updates.Busy)
        {
            Rescan();
        }
    }

    // Every group the host opens but the board's: the library adds or removes each as it is turned on or off.
    private void Enable(bool on)
    {
        _computer.IsMemoryEnabled = on;
        _computer.IsControllerEnabled = on;
        _computer.IsNetworkEnabled = on;
        _computer.IsStorageEnabled = on;
        _computer.IsBatteryEnabled = on;
    }

    // The library looks for a kind of hardware again when it is turned off and on, and only for it: the CPU, the board's
    // chip and the memory, which never come or go, keep their state, and the pipe sends the new catalog if it changed. The
    // GPUs are looked for again by the next GPUs' process.
    private void Rescan()
    {
        _rescans.Updated();
        _computer.IsControllerEnabled = false;
        _computer.IsStorageEnabled = false;
        _computer.IsControllerEnabled = true;
        _computer.IsStorageEnabled = true;
        _drives.Found();
    }

    /// <summary>
    /// What a sensor reads as thermi counts it. The library gives data in bytes, as it did not before 0.9.7, and thermi in GB,
    /// as Linux's and the Mac's readers do (docs/adr/0045-librehardwaremonitor-0-9-7-from-its-preview.md): a drive's free and
    /// total space in 10^9 bytes, as 0.9.6 counted them, and the rest in 2^30.
    /// </summary>
    internal static double? ValueOf(IHardware device, ISensor sensor) =>
        sensor is { SensorType: SensorType.Data, Value: { } bytes }
            ? bytes / (device.HardwareType == HardwareType.Storage && sensor.Index is FreeSpace or TotalSpace ? 1e9 : Gibibyte)
            : sensor.Value;

    // A device not updated now sends its last values, and with speeds that do not hold, no speed; one that never read
    // has no values to send, so it is left out and shows as missing. Each sensor goes out under thermi's id. Its sensors
    // are listed only once its update ended, as one still running on another thread changes them.
    internal static void Collect(IHardware device, List<RawSensor> sensors, DeviceRead read, bool speedsHold, SensorIds ids)
    {
        if (read is DeviceRead.Updated or DeviceRead.Failed)
        {
            KeepNoValues(device);
        }

        if (read == DeviceRead.Failed)
        {
            return;
        }

        foreach (var (sensor, id, type, name) in ids.Of(device, read))
        {
            var speed = type == SensorType.Throughput;
            var raw = new RawSensor(
                id,
                device.HardwareType.ToString(),
                ReadingRules.NameOf(device.Name),
                type.ToString(),
                name,
                sensor is null || read == DeviceRead.Missing || (speed && !speedsHold) ? null : ValueOf(device, sensor))
            {
                // Named as LhmFanBoard names it, which a fan's calibration keeps and compares.
                Board = device.HardwareType == HardwareType.SuperIO && device.Parent is { } board ? ReadingRules.NameOf(board.Name) : null,
            };

            // The types thermi cannot show (currents, energy, ...) never leave this process.
            if (SensorMap.KindOf(raw) is not null)
            {
                sensors.Add(raw);
            }
        }
    }

    // The library keeps a day of each sensor's values unless told not to, which nothing of thermi's reads, and holds them
    // in arrays that double as they fill: tens of megabytes by the end of the day. The sensors an update adds, a failed
    // one's too, keep none either, as each read reaches them.
    private static void KeepNoValues(IHardware device)
    {
        foreach (var sensor in device.Sensors)
        {
            sensor.ValuesTimeWindow = TimeSpan.Zero;
        }
    }
}
