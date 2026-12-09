using Thermi.Core.Processes;
using Thermi.MacOS.Cli.Processes;

namespace Thermi.MacOS.Tests;

/// <summary>A Mac's processes as the busiest page lists and ends them, through libproc and the kernel themselves.</summary>
[Trait("Page", "None")]
public sealed class ProcessesTests
{
    // A process of the person's is listed with its program, its parent and its start, and ends at once; once ended, an end
    // of it again finds it gone. Others' are not listed, as launchd, the system's first process, is not.
    [Fact(Timeout = Bound.Test)]
    public async Task APersonsProcessIsListedAndEnded()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var processes = new MacProcesses();
        var before = TimeProvider.System.GetUtcNow().AddSeconds(-1);
        var sleeper = session.Start("sleep", ["600"]);
        var after = TimeProvider.System.GetUtcNow().AddSeconds(1);

        var listing = processes.List().Processes;
        var listed = listing.Single(process => process.Id == sleeper.Id);
        var ended = processes.End(listed);
        await sleeper.WaitForExitAsync(cancel);
        var again = processes.End(listed);

        Assert.Equal((Environment.ProcessId, "sleep", "/bin/sleep", EndRight.Yours), (listed.Parent, listed.Name, listed.Path, listed.Right));
        Assert.InRange(listed.Started, before.UtcTicks, after.UtcTicks);
        Assert.True(listed.Memory > 0 && listed.Cpu is not null, "Its memory and CPU time are read.");
        Assert.Equal((EndOutcome.Ended, EndOutcome.Gone), (ended, again));
        Assert.True(processes.Raised || listing.All(process => process.Id != 1), "Only the person's own processes are listed.");
    }
}
