namespace Thermi.Core.Processes;

/// <summary>Whether the person may end a process, as the OS tells: their own, or another user's or an administrator's.</summary>
public enum EndRight
{
    Yours,
    NotYours,
}

/// <summary>
/// A process as one listing read it. <see cref="Started"/> is its start in UTC ticks, 0 where the OS did not say, which
/// with <see cref="Id"/> tells it from a later process given the same id; <see cref="Path"/> is its executable's, null
/// where the OS keeps it from thermi; <see cref="Cpu"/> is the CPU time it used so far, null where it is kept too; and
/// <see cref="Memory"/> its working set in bytes, 0 where it is kept.
/// </summary>
public sealed record ListedProcess(int Id, long Started, string Name, string? Path, TimeSpan? Cpu, long Memory, EndRight Right)
{
    /// <summary>Whether <paramref name="later"/> is this same process, listed again, and not another given its id since.</summary>
    public bool Same(ListedProcess later) =>
        later.Id == Id && string.Equals(later.Name, Name, StringComparison.Ordinal) && (later.Started == Started || later.Started == 0 || Started == 0);
}

/// <summary>Every process one read listed, and how many logical processors the PC has, which a share of the CPU is out of.</summary>
public sealed record ProcessListing(IReadOnlyList<ListedProcess> Processes, int Processors);
