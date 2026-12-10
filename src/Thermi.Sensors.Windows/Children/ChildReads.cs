using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Gpus;
using Thermi.Sensors.Windows.Gpus.Adlx;
using Thermi.Sensors.Windows.Reading;

namespace Thermi.Sensors.Windows.Children;

/// <summary>A device a child reads: its id and name, its update, and its sensors as a read left them.</summary>
internal sealed record ChildDevice(string Id, string Name, Func<Task> Update, Func<DeviceRead, IReadOnlyList<RawSensor>> Sensors);

/// <summary>The devices a child reads, opened once.</summary>
internal interface IChildDevices : IDisposable
{
    /// <summary>How the thread that pins joined MMCSS's class, as the CPU's child tells its host; null where none pinned.</summary>
    MmcssJoin? Joined { get; }

    /// <summary>Whether the library's NVIDIA loop, which may close and add GPUs under them, was stopped as they opened.</summary>
    bool NvidiaLoopStopped { get; }

    /// <summary>The coolers the child can set once its devices opened: the GPUs' child's NVIDIA and AMD ones; none before.</summary>
    IReadOnlyList<CoolerControl> Coolers => [];

    /// <summary>The cards AMD's ADLX library tunes, which only the GPUs' child sets; none in a child of any other kind.</summary>
    IAdlxFans Adlx => NoAdlxFans.Instance;

    Task<IReadOnlyList<ChildDevice>> OpenAsync();
}

/// <summary>
/// A child's reads, a line each. Its devices are opened once, and each updated within the patience, as the host's devices
/// are. In the GPUs' child (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md), one whose update failed or
/// stalled rests <see cref="GpuRest"/> and is never updated again there: once its rest passed, the line asks for a
/// successor, a new process that opens the GPUs afresh, as opening them again in place reloads neither NVML's handles nor
/// NVAPI (docs/adr/0025-a-resetting-gpu-is-left-alone.md). In the CPU's
/// (docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md), one whose update failed is updated again the next second, and
/// one that stalled the second after it returns, with no rest and no ask. An update still running past the read limit
/// calls <c>hung</c>.
/// </summary>
internal sealed class ChildReads : IChildSource
{
    /// <summary>How long a GPU whose update failed or stalled is left alone: its driver may be resetting after a TDR.</summary>
    public static readonly TimeSpan GpuRest = TimeSpan.FromMinutes(1);

    private readonly IChildDevices _source;
    private readonly DeviceUpdates _updates;
    private readonly TimeSpan _rest;
    private readonly bool _listens;
    private GpuCoolers? _coolers;
    private bool _givesBack;
    private List<SlowRead> _slow = [];
    private IReadOnlyList<ChildDevice>? _devices;

    private ChildReads(TimeProvider time, IChildDevices source, TimeSpan rest, Action hung, bool listens)
    {
        (_source, _rest, _listens) = (source, rest, listens);
        _updates = new DeviceUpdates(time, Said, (_, _) => hung(), DeviceUpdates.Patience);
    }

    /// <summary>The GPUs' child's reads: one stuck past the read limit calls <paramref name="hung"/>, which ends the child as a crash.</summary>
    public static ChildReads Gpus(TimeProvider time, IChildDevices gpus, Action hung) => new(time, gpus, GpuRest, hung, listens: true);

    /// <summary>The CPU's child's reads: one stuck past the read limit ends the child through <paramref name="end"/>, with its own code.</summary>
    public static ChildReads Cpu(TimeProvider time, IChildDevices cpu, Action<int> end) =>
        new(time, cpu, TimeSpan.Zero, () => end(ChildExits.Stuck), listens: false);

    public async Task<ChildLine> ReadAsync(CancellationToken stop)
    {
        _devices ??= await _source.OpenAsync();
        var said = _coolers?.Said();
        if (_givesBack)
        {
            // A give-back child reads no device, which may be what a driver's fault left stuck: it only says it opened.
            return new ChildLine([]) { NvidiaLoopStopped = _source.NvidiaLoopStopped, HeardLine = said?.Heard ?? 0, Adlx = _source.Adlx.News.Take() };
        }

        var updates = _devices.Select(device => new DeviceUpdate(device.Id, device.Name, device.Update, Due: true) { Rest = _rest });
        var read = await _updates.UpdateAsync([.. updates], stop);
        var stamps = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var device in _devices)
        {
            if (_updates.ReadAt(device.Id) is { } at)
            {
                stamps[device.Id] = at;
            }
        }

        var slow = _slow;
        _slow = [];
        return new ChildLine([.. _devices.SelectMany(device => device.Sensors(read[device.Id]))])
        {
            Read = stamps,
            Slow = slow,
            Successor = _devices.Any(device => _updates.Woke(device.Id)),
            Joined = _source.Joined,
            NvidiaLoopStopped = _source.NvidiaLoopStopped,
            Coolers = said?.Offers is { Count: > 0 } coolers ? coolers : null,
            Holding = said?.Holding is { Count: > 0 } holding ? holding : null,
            Kept = said?.Kept == true,
            HeardLine = said?.Heard ?? 0,
            Taken = said?.Taken is { Count: > 0 } taken ? taken : null,
            Adlx = _source.Adlx.News.Take(),
        };
    }

    /// <summary>The GPUs' child's coolers, which set what its host writes on its own pipe; none for the CPU's child.</summary>
    public GpuCoolers? Coolers(TimeProvider time, Action<int> end, bool givesBack)
    {
        _givesBack = givesBack;
        return _coolers = _listens ? new GpuCoolers(time, () => _source.Coolers, end, givesBack, _source.Adlx) : null;
    }

    public void Dispose()
    {
        _coolers?.Dispose();
        _source.Dispose();
    }

    // Named as the host names the device's sensors, so it tells a device it kept by its name.
    private void Said(string name, TimeSpan took, Exception? failed) =>
        _slow.Add(new SlowRead(ReadingRules.NameOf(name), took.TotalSeconds, HostSensorSource.Failure(failed)));
}
