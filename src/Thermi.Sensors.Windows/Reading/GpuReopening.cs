namespace Thermi.Sensors.Windows.Reading;

/// <summary>
/// Opens the GPUs again before a GPU back from its rest is read: LibreHardwareMonitor keeps NVML's handle from before a
/// driver reset, which then faults in a way .NET cannot catch. The opening is an update of its own, under
/// <see cref="Id"/>, so one that blocks on a driver still recovering holds back no other device; never while a GPU's
/// update runs, which closing would pull from under. The GPUs wait while it is due or runs, late from then as any device
/// held back. Those that woke are woken once it returned well; when it failed they rest again, and <c>slow</c> is told.
/// See docs/adr/0025-a-resetting-gpu-is-left-alone.md.
/// </summary>
internal sealed class GpuReopening(DeviceUpdates updates, Func<Task> reopen, Action<string, TimeSpan, Exception?> slow, TimeProvider time, TimeSpan rest)
{
    public const string Id = "/gpus/reopened";

    private const string Name = "the GPUs again";

    private const int SilentReads = 3;

    // The GPUs that read values, each with the updates in a row since that read none.
    private readonly Dictionary<string, int> _silent = new(StringComparer.Ordinal);

    private Task? _running;
    private Task? _opened;
    private long _began;
    private long _ended;
    private List<string> _waking = [];

    /// <summary>
    /// Takes what a GPU's update read. One that read values and then none, <see cref="SilentReads"/> updates in a row, as
    /// after its driver was replaced under the service, rests and is opened again as one back from a failed update. That
    /// happens once, until it reads values again: one whose driver is gone for good waits for the next rescan instead.
    /// </summary>
    public void Read(string gpu, DeviceRead read, bool values)
    {
        if (read != DeviceRead.Updated)
        {
            return;
        }

        if (values)
        {
            _silent[gpu] = 0;
        }
        else if (_silent.TryGetValue(gpu, out var reads) && reads + 1 < SilentReads)
        {
            _silent[gpu] = reads + 1;
        }
        else if (_silent.Remove(gpu))
        {
            updates.Rest(gpu, rest);
        }
    }

    /// <summary>The opening to update first in this pass, if one is due, and whether the GPUs, by id, wait for it.</summary>
    public (DeviceUpdate[] Reopen, bool GpusWait) Next(IReadOnlyList<string> gpus)
    {
        if (_running is { IsCompleted: false })
        {
            Hold(gpus);
            return ([], true);
        }

        if (_running is not null)
        {
            Returned();
        }

        var woke = gpus.Where(updates.Woke).ToList();
        if (woke.Count == 0 || gpus.Any(updates.Updating))
        {
            return ([], false);
        }

        _waking = woke;
        Hold(gpus);
        return ([new DeviceUpdate(Id, Name, Start, Due: true)], true);
    }

    // Its failure is told here, once, so the update the devices' updates wait for always returns well; its end is stamped
    // as it comes, as the next pass may be a second away.
    private Task Start()
    {
        _began = time.GetTimestamp();
        _running = reopen().ContinueWith(
            opened =>
            {
                _ended = time.GetTimestamp();
                _opened = opened;
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return _running;
    }

    private void Returned()
    {
        var opened = _opened;
        (_running, _opened) = (null, null);
        if (opened is { IsCompletedSuccessfully: true })
        {
            _waking.ForEach(updates.Wake);
        }
        else
        {
            _waking.ForEach(updates.RestAgain);
            slow(Name, time.GetElapsedTime(_began, _ended), opened?.Exception?.InnerException ?? opened?.Exception);
        }

        _waking = [];
    }

    private void Hold(IEnumerable<string> gpus)
    {
        foreach (var gpu in gpus)
        {
            updates.Hold(gpu);
        }
    }
}
