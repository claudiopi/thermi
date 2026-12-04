using Thermi.Core.Bridge;
using Thermi.Core.Processes;

namespace Thermi.App.Processes;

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
}
