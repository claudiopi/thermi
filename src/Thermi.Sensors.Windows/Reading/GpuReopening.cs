namespace Thermi.Sensors.Windows.Reading;

/// <summary>
/// Opens the GPUs again before a GPU back from its rest is read: LibreHardwareMonitor keeps NVML's handle from before a
/// driver reset, which then faults in a way .NET cannot catch. The opening is an update of its own, under
/// <see cref="Id"/>, so one that blocks on a driver still recovering holds back no other device; never while a GPU's
/// update runs, which closing would pull from under. The GPUs wait while it is due or runs, late from then as any device
/// held back. Those that woke are woken once it returned well; when it failed they rest again, and <c>slow</c> is told.
/// See docs/adr/0025-a-resetting-gpu-is-left-alone.md.
/// </summary>
internal sealed class GpuReopening(DeviceUpdates updates, Func<Task> reopen, Action<string, TimeSpan, Exception?> slow, TimeProvider time)
{
    public const string Id = "/gpus/reopened";

    private const string Name = "the GPUs again";

    private Task? _running;
    private long _began;
    private List<string> _waking = [];

    /// <summary>The opening to update first in this pass, if one is due, and whether the GPUs, by id, wait for it.</summary>
    public (DeviceUpdate[] Reopen, bool GpusWait) Next(IReadOnlyList<string> gpus)
    {
        if (_running is { IsCompleted: false })
        {
            Hold(gpus);
            return ([], true);
        }

        if (_running is { } done)
        {
            Returned(done);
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

    // Its failure is told here, once, so the update the devices' updates wait for always returns well.
    private Task Start()
    {
        _began = time.GetTimestamp();
        _running = reopen();
        return _running.ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void Returned(Task done)
    {
        _running = null;
        if (done.IsCompletedSuccessfully)
        {
            _waking.ForEach(updates.Wake);
        }
        else
        {
            _waking.ForEach(updates.RestAgain);
            slow(Name, time.GetElapsedTime(_began), done.Exception?.InnerException ?? done.Exception);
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
