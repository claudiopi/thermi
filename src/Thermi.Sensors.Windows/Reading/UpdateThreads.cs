using Thermi.Core.Sensors.Children;
using Windows.Win32;
using Windows.Win32.System.SystemInformation;
using Windows.Win32.System.Threading;

namespace Thermi.Sensors.Windows.Reading;

/// <summary>
/// The threads the library's devices are updated on, one update at a time, on a thread of the service's own and never the
/// pool's: an update may block in a driver for minutes, and the pool's threads serve the pipe. One still running
/// when the next device's is asked, as a board whose bus another program holds, keeps its thread, which ends once it
/// returns, and the next goes to a new one; so a stall ties up one thread, and the second it ends.
/// </summary>
internal sealed class UpdateThreads : IDisposable
{
    private Worker? _worker;
    private int _joined = -1;

    /// <summary>How the last update that pins joined MMCSS's class; null before the first, and where none pins.</summary>
    public MmcssJoin? Joined => Volatile.Read(ref _joined) is var joined and >= 0 ? (MmcssJoin)joined : null;

    /// <summary>
    /// Runs <paramref name="update"/> on the thread of the updates, or on a new one when it is still busy. One that
    /// <paramref name="pins"/> its thread to each core (the CPU's, and opening) runs in MMCSS's "Pro Audio" class at its
    /// critical level, 26, above any game's thread, which MMCSS's "Games" and "Audio" classes put at 17 to 23 (Zwift's at
    /// 21): Windows' starvation boost stops at 15, and a pinned thread stopped in managed code holds back the GC, which
    /// waits for every thread (docs/adr/0029-a-pinned-update-outranks-any-game.md). Where the class cannot be joined, it
    /// runs at time-critical priority.
    /// </summary>
    public Task Run(Action update, bool pins = false)
    {
        if (_worker is not { Idle: true })
        {
            _worker?.Retire();
            _worker = new Worker(joined => Volatile.Write(ref _joined, (int)joined));
        }

        return _worker.Run(update, pins);
    }

    public void Dispose() => _worker?.Retire();

    private sealed class Worker
    {
        private readonly Action<MmcssJoin> _joined;
        private readonly object _gate = new();
        private (Action Update, bool Pins, TaskCompletionSource Done)? _next;
        private bool _retired;
        private int _idle = 1;

        public Worker(Action<MmcssJoin> joined)
        {
            _joined = joined;
            new Thread(Loop) { IsBackground = true, Name = "thermi device updates" }.Start();
        }

        public bool Idle => Volatile.Read(ref _idle) == 1;

        public Task Run(Action update, bool pins)
        {
            // Its awaiter goes on elsewhere, so this thread is free for the next update as soon as this one returns.
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _idle, 0);
            lock (_gate)
            {
                _next = (update, pins, done);
                Monitor.Pulse(_gate);
            }

            return done.Task;
        }

        public void Retire()
        {
            lock (_gate)
            {
                _retired = true;
                Monitor.Pulse(_gate);
            }
        }

        // Idle again before the update's task completes, so whoever awaits it finds this thread free.
        private void Loop()
        {
            while (Next() is { } next)
            {
                var run = new Task(next.Update);
                if (next.Pins)
                {
                    _joined(RunRaised(run));
                }
                else
                {
                    run.RunSynchronously();
                }

                Volatile.Write(ref _idle, 1);
                next.Done.SetFromTask(run);
            }
        }

        // Leaving the class is closing its handle. The cores it may run on are put back too: the library restores them only
        // on some paths, as AMD's when another program holds the PCI bus, and the next device's update must not stay pinned.
        private static unsafe MmcssJoin RunRaised(Task run)
        {
            var thread = SensorPInvoke.GetCurrentThread();
            GROUP_AFFINITY before;
            var cores = SensorPInvoke.GetThreadGroupAffinity(thread, &before);
            var (audio, joined) = JoinProAudio();
            using var left = audio;
            bool raised = joined == MmcssJoin.Refused && SensorPInvoke.SetThreadPriority(thread, THREAD_PRIORITY.THREAD_PRIORITY_TIME_CRITICAL);
            try
            {
                run.RunSynchronously();
            }
            finally
            {
                if (cores)
                {
                    _ = SensorPInvoke.SetThreadGroupAffinity(thread, &before, null);
                }

                if (raised)
                {
                    _ = SensorPInvoke.SetThreadPriority(thread, THREAD_PRIORITY.THREAD_PRIORITY_NORMAL);
                }
            }

            return joined;
        }

        // A Windows without the scheduler's library cannot join it either. Should the critical level be refused, the class's
        // own, 24, still beats a game's.
        private static (AvRevertMmThreadCharacteristicsSafeHandle? Audio, MmcssJoin Joined) JoinProAudio()
        {
            try
            {
                uint index = 0;
                var audio = SensorPInvoke.AvSetMmThreadCharacteristics("Pro Audio", ref index);
                return audio.IsInvalid ? (audio, MmcssJoin.Refused)
                    : SensorPInvoke.AvSetMmThreadPriority(audio, AVRT_PRIORITY.AVRT_PRIORITY_CRITICAL) ? (audio, MmcssJoin.Critical)
                    : (audio, MmcssJoin.Class);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                return (null, MmcssJoin.Refused);
            }
        }

        private (Action Update, bool Pins, TaskCompletionSource Done)? Next()
        {
            lock (_gate)
            {
                while (_next is null && !_retired)
                {
                    Monitor.Wait(_gate);
                }

                var next = _next;
                _next = null;
                return next;
            }
        }
    }
}
