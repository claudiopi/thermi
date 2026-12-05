using Thermi.Core.Bridge;
using Thermi.Core.Processes;

namespace Thermi.App.Processes;

/// <summary>A program's file as its own maker names and draws it: its icon as a PNG and its title, each null where it has none.</summary>
public sealed record ProgramFile(byte[]? Icon, string? Title);

/// <summary>An OS's processes, as the person's own program reads and ends them (docs/adr/0039-processes-are-measured-and-ended-as-the-person.md).</summary>
public interface IProcesses
{
    HostOs Os { get; }

    /// <summary>Whether this process runs as administrator or root, which then ends nothing.</summary>
    bool Raised { get; }

    /// <summary>Every process the OS lists now, each with whether the person may end it.</summary>
    ProcessListing List();

    /// <summary>Ends <paramref name="process"/> if it still has the start it was listed with.</summary>
    EndOutcome End(ListedProcess process);

    /// <summary>What <paramref name="process"/>'s program calls itself and shows, or null where the OS will not say.</summary>
    ProgramFile? FileOf(ListedProcess process) => null;

    /// <summary>The OS's own monitor of its processes, or null where none is found.</summary>
    SystemMonitor? Monitor => null;

    /// <summary>Opens <see cref="Monitor"/>, as the person.</summary>
    void OpenMonitor()
    {
    }

    /// <summary>Lets go of what was kept between two listings, as the page that read them is done.</summary>
    void Forget()
    {
    }
}
