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

    private Task? _running;
    private Task? _opened;
    private long _began;
    private long _ended;
    private List<string> _waking = [];

    public void Read(string gpu, DeviceRead read, bool values)
    {
        _ = (gpu, read, values, rest);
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
