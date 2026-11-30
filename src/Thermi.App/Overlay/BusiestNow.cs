using System.ComponentModel;
using System.Diagnostics;
using Thermi.Core.Tray;

namespace Thermi.App.Overlay;

/// <summary>
/// What is busiest on the CPU where no counters of the OS's say it, as Windows' performance counters do: each process's CPU
/// time between two reads, the processes of one name counted as one program. Only the processes
/// the OS lets thermi read count: on a Mac, the person's own, as Activity Monitor reads the rest through a service of the
/// system's. It names nothing on the GPU, whose use by each process a Mac tells only in its accelerator's statistics in
/// IOKit, which thermi does not read.
/// </summary>
internal sealed class BusiestNow(TimeProvider time, Func<IReadOnlyList<BusiestNow.ProcessTime>> processes) : IBusiestReader
{
    private Dictionary<int, ProcessTime> _last = [];
    private long _readAt;

    /// <summary>
    /// The sampler of the processes the OS lists, which tells <paramref name="found"/> what it found busiest each time.
    /// </summary>
    public static BusiestSampler Sampler(TimeProvider time, Action<Busiest>? found = null) => new(() => new BusiestNow(time, Listed), found);

    public Busiest? Read()
    {
        var now = processes().ToDictionary(process => process.Id);
        var at = time.GetTimestamp();
        Busiest? busiest = null;

        // No time between two reads, as a clock that stood still, makes no rate.
        var spent = _last.Count > 0 ? time.GetElapsedTime(_readAt, at).TotalSeconds * Environment.ProcessorCount : 0;
        if (spent > 0)
        {
            var cpu = now.Values
                .Where(each => _last.TryGetValue(each.Id, out var before) && before.Name == each.Name)
                .GroupBy(each => each.Name, StringComparer.Ordinal)
                .Select(program => new BusyProcess(program.Key, program.Sum(each => (each.Used - _last[each.Id].Used).TotalSeconds) / spent * 100))
                .Where(program => program.Share >= 1)
                .MaxBy(program => program.Share);
            busiest = new Busiest(cpu, null);
        }

        (_last, _readAt) = (now, at);
        return busiest;
    }

    public void Dispose()
    {
        // What it read is only numbers, which go with it.
    }

    // Each process's name and CPU time so far: one the OS keeps from thermi, or gone since it was listed, has none to read.
    private static List<ProcessTime> Listed()
    {
        var used = new List<ProcessTime>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    used.Add(new ProcessTime(process.Id, process.ProcessName, process.TotalProcessorTime));
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    // One the OS keeps from thermi, or gone, counts for nothing.
                }
            }
        }

        return used;
    }

    /// <summary>A process, its program's name, and the CPU time it used so far.</summary>
    internal readonly record struct ProcessTime(int Id, string Name, TimeSpan Used);
}
