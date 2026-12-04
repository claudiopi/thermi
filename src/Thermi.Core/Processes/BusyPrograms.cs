using Thermi.Core.Bridge;

namespace Thermi.Core.Processes;

/// <summary>What the busiest programs are sorted by: the CPU pill's measure or the memory pill's.</summary>
public enum ProgramSort
{
    Cpu,
    Memory,
}

/// <summary>
/// A program and its processes as the second listing found them: its share of the whole PC's CPU between the two
/// listings, in %, the sum of its processes' working sets in bytes, and why none of them is offered to end, if so.
/// </summary>
public sealed record BusyProgram(string Name, double Cpu, long Memory, IReadOnlyList<ListedProcess> Processes, KeptFromEnd? Kept)
{
    /// <summary>The processes an end reaches: the person's own, none where the program is kept.</summary>
    public IReadOnlyList<ListedProcess> Endable => Kept is null ? [.. Processes.Where(process => process.Right == EndRight.Yours)] : [];
}

/// <summary>
/// The busiest programs, and whether only the person's own processes were read, as on a Mac, where the rest are read
/// through a service of the system's that thermi does not use.
/// </summary>
public sealed record ProgramCount(IReadOnlyList<BusyProgram> Programs, bool OwnOnly);

/// <summary>
/// Two listings of the processes turned into the busiest programs, each a program's processes counted as one: the panel's,
/// <c>thermi-cli top</c>'s and <c>end</c>'s rows alike.
/// </summary>
public static class BusyPrograms
{
    /// <summary>The most programs the panel lists, and <c>top</c> by default.</summary>
    public const int Listed = 10;

    /// <summary>
    /// The <paramref name="count"/> programs busiest by <paramref name="by"/>, from <paramref name="before"/> and
    /// <paramref name="after"/>, read <paramref name="between"/> apart on <paramref name="os"/>. Only a process listed at
    /// both, as the same process, adds CPU, and process 0, Windows' idle time, never counts. A program with no CPU and no
    /// memory read, as one the OS kept from thermi, is no row.
    /// </summary>
    public static ProgramCount Count(ProcessListing before, ProcessListing after, TimeSpan between, HostOs os, ProgramSort by, int count = Listed)
    {
        var earlier = before.Processes.GroupBy(process => process.Id).ToDictionary(same => same.Key, same => same.First());
        var spent = between.TotalSeconds * Math.Max(1, after.Processors);
        var programs = after.Processes
            .Where(process => process.Id != 0)
            .GroupBy(process => ProgramOf(process, os), Comparer(os))
            .Select(program => Program(program.Key, [.. program], os, process => Used(earlier, process) / spent * 100))
            .Where(program => program.Cpu > 0 || program.Memory > 0);
        var sorted = by == ProgramSort.Cpu
            ? programs.OrderByDescending(program => program.Cpu).ThenByDescending(program => program.Memory)
            : programs.OrderByDescending(program => program.Memory).ThenByDescending(program => program.Cpu);
        return new ProgramCount([.. sorted.ThenBy(program => program.Name, StringComparer.Ordinal).Take(count)], os == HostOs.MacOS);
    }

    /// <summary>
    /// The program a process belongs to: its executable's file name, without <c>.exe</c> on Windows; on a Mac, the outermost
    /// app bundle holding it, so an app's helpers count as the app; and the process's own name where the OS keeps its
    /// path from thermi.
    /// </summary>
    public static string ProgramOf(ListedProcess process, HostOs os)
    {
        if (string.IsNullOrEmpty(process.Path))
        {
            return process.Name;
        }

        var parts = process.Path.Split(os == HostOs.Windows ? ['\\', '/'] : ['/'], StringSplitOptions.RemoveEmptyEntries);
        if (os == HostOs.MacOS && Array.Find(parts, part => part.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) is { } bundle)
        {
            return bundle[..^".app".Length];
        }

        var file = parts.Length > 0 ? parts[^1] : process.Name;
        return os == HostOs.Windows && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^".exe".Length] : file;
    }

    /// <summary>How programs' names compare: without case on Windows and a Mac, whose file systems ignore it, and with it on Linux.</summary>
    public static StringComparer Comparer(HostOs os) => os == HostOs.Linux ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static BusyProgram Program(string name, List<ListedProcess> processes, HostOs os, Func<ListedProcess, double> share)
    {
        var kept = OsPrograms.Kept(name, os)
            ?? (processes.TrueForAll(process => process.Right == EndRight.NotYours) ? KeptFromEnd.NotYours : null);
        return new BusyProgram(name, processes.Sum(share), processes.Sum(process => process.Memory), processes, kept);
    }

    // The CPU seconds a process used since the first listing, none for one not listed there as itself, or unread at either.
    private static double Used(Dictionary<int, ListedProcess> earlier, ListedProcess process) =>
        earlier.TryGetValue(process.Id, out var before) && before.Same(process) && before.Cpu is { } from && process.Cpu is { } to && to >= from
            ? (to - from).TotalSeconds
            : 0;
}
