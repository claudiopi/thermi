using Thermi.App.Processes;
using Thermi.Core.Processes;
using Thermi.Core.Tray;

namespace Thermi.App.Overlay;

/// <summary>
/// What is busiest on the CPU as the settings window's busiest page counts it, Core's <see cref="BusyPrograms"/>, so the
/// two never name a program differently: the top row by CPU between two listings of a reader of the processes of its own,
/// which keeps only the last listing and goes with it. It names nothing on the GPU, whose use by each process only Windows'
/// counters tell.
/// </summary>
internal sealed class BusiestNow(TimeProvider time, IProcesses processes) : IBusiestReader
{
    private (ProcessListing Listing, long At)? _last;

    /// <summary>
    /// The sampler of the processes <paramref name="processes"/> opens a reader of, which tells <paramref name="found"/> what it
    /// found busiest each time.
    /// </summary>
    public static BusiestSampler Sampler(TimeProvider time, Func<IProcesses> processes, Action<Busiest>? found = null) =>
        new(() => new BusiestNow(time, processes()), found);

    public Busiest? Read()
    {
        var now = processes.List();
        var at = time.GetTimestamp();
        var last = _last;
        _last = (now, at);

        // No time between two reads, as a clock that stood still, makes no rate.
        if (last is not { } before || time.GetElapsedTime(before.At, at) is not { Ticks: > 0 } between)
        {
            return null;
        }

        var top = BusyPrograms.Count(before.Listing, now, between, processes.Os, ProgramSort.Cpu, 1, processes.Raised).Programs;
        return new Busiest(top is [{ Cpu: >= 1 } busiest] ? new BusyProcess(busiest.Name, busiest.Cpu) : null, null);
    }

    public void Dispose()
    {
        _last = null;
        processes.Forget();
    }
}
