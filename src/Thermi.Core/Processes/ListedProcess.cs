namespace Thermi.Core.Processes;

/// <summary>Whether the person may end a process, by the OS's own rule: their own, or another user's or an administrator's.</summary>
public enum EndRight
{
    Yours,
    NotYours,
}

/// <summary>
/// A process as one listing read it. <see cref="Parent"/> is the process that started it, 0 where the OS did not say;
/// <see cref="Started"/> its start in UTC ticks, 0 where the OS did not say, which with <see cref="Id"/> tells it from a
/// later process given the same id; <see cref="Path"/> its executable's, null where the OS keeps it from thermi;
/// <see cref="Cpu"/> the CPU time it used so far, null where it is kept too; and <see cref="Memory"/> its working set in
/// bytes, 0 where it is kept.
/// </summary>
public sealed record ListedProcess(int Id, int Parent, long Started, string Name, string? Path, TimeSpan? Cpu, long Memory, EndRight Right)
{
    /// <summary>
    /// Whether <paramref name="later"/> is this same process listed again, not another given its id since: by its start
    /// where both listings gave one, as a Linux process renames itself, and by its name where either did not.
    /// </summary>
    public bool Same(ListedProcess later) =>
        later.Id == Id && (Started != 0 && later.Started != 0 ? later.Started == Started : string.Equals(later.Name, Name, StringComparison.Ordinal));
}

/// <summary>Every process one read listed, and how many logical processors the PC has, which a share of the CPU is out of.</summary>
public sealed record ProcessListing(IReadOnlyList<ListedProcess> Processes, int Processors)
{
    /// <summary>Each process by its id, the first listed where an id is listed twice, as a process may start while it is read.</summary>
    public Dictionary<int, ListedProcess> ById() => Processes.GroupBy(process => process.Id).ToDictionary(same => same.Key, same => same.First());
}
