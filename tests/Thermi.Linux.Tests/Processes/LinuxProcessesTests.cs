using Thermi.Core.Processes;
using Thermi.Linux.Processes;

namespace Thermi.Linux.Tests.Processes;

/// <summary>
/// The busiest processes on Linux (<c>docs/specs/015-processes/spec.md</c>): a process the test started is listed as the
/// person's, under its parent, with its start and program; its end, checked on its pidfd, ends it, and a second end of the
/// same listing finds it gone.
/// </summary>
[Trait("Page", "None")]
public sealed class LinuxProcessesTests
{
    [Fact(Timeout = Bound.Test)]
    public async Task ProcessIsListedAsThePersonsAndEndedOnce()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var sleeping = await session.StartAsync("sleep", ["999"], cancel: cancel);
        var processes = new LinuxProcesses();

        var listed = processes.List().Processes.Single(process => process.Id == sleeping.Id);
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var ended = processes.End(listed);

        Assert.Equal((Environment.ProcessId, "sleep", EndRight.Yours), (listed.Parent, listed.Name, listed.Right));
        Assert.Equal("sleep", BusyPrograms.ProgramOf(listed, Core.Bridge.HostOs.Linux));
        Assert.InRange(new DateTime(listed.Started, DateTimeKind.Utc), now.AddMinutes(-1), now);
        Assert.Equal(EndOutcome.Ended, ended);
        await sleeping.WaitForExitAsync(cancel);
        Assert.Equal(EndOutcome.Gone, processes.End(listed));
    }

    // The page's button opens the desktop's own system monitor where it is installed, another one found where not, and
    // none where none is.
    [Theory]
    [InlineData("ubuntu:GNOME", "gnome-system-monitor plasma-systemmonitor", "gnome-system-monitor")]
    [InlineData("KDE", "gnome-system-monitor plasma-systemmonitor", "plasma-systemmonitor")]
    [InlineData("X-Cinnamon", "resources", "resources")]
    [InlineData("GNOME", "", null)]
    public void TheDesktopsSystemMonitorIsFound(string desktop, string installed, string? found) =>
        Assert.Equal(found, SystemMonitors.Find(desktop, installed.Split(' ').Contains));
}
