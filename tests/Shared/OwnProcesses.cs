using Thermi.App.Processes;
using Thermi.Core.Bridge;
using Thermi.Core.Processes;

namespace Thermi.Tests.Shared;

/// <summary>
/// An OS's own processes, narrowed to the test process, or the one given, and every process it started, so a program busy
/// elsewhere on the PC never decides what the busiest list first: on Linux the test process also starts the desktops,
/// whose Shell draws on the CPU, so a test there gives its spinner. Each is listed and ended as the OS does, by a thermi
/// that is not raised even
/// where the tests run as administrator, as on a GitHub runner: a test's spinner runs as the person, so its end is the OS's
/// own there too, and A2 proves a raised thermi keeps every row from an end. Counts the lists, and the times the page let
/// go of what it read.
/// </summary>
internal sealed class OwnProcesses(IProcesses os, int? root = null) : IProcesses
{
    public int Lists { get; private set; }

    public int Forgotten { get; private set; }

    public HostOs Os => os.Os;

    public bool Raised => false;

    public SystemMonitor? Monitor => os.Monitor;

    public ProcessListing List()
    {
        Lists++;
        var all = os.List();
        var started = all.Processes.ToLookup(process => process.Parent);
        var own = new List<ListedProcess>();
        void Add(ListedProcess process)
        {
            own.Add(process);
            foreach (var child in started[process.Id].Where(child => child.Started >= process.Started))
            {
                Add(child);
            }
        }

        if (all.ById().TryGetValue(root ?? Environment.ProcessId, out var first))
        {
            Add(first);
        }

        return all with { Processes = own };
    }

    public EndOutcome End(ListedProcess process) => os.End(process);

    public ProgramFile? FileOf(ListedProcess process) => os.FileOf(process);

    public void Forget()
    {
        Forgotten++;
        os.Forget();
    }
}
