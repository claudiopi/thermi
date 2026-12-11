using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Processes;
using Thermi.Core.Look;
using Thermi.Core.Processes;
using Thermi.Core.Translations;
using Thermi.Windows.Processes;

namespace Thermi.Windows.Tests.Processes;

/// <summary>
/// The busiest page's processes on Windows (<c>docs/specs/015-processes/spec.md</c>, R2, R5, R6 and R7), as the window reads
/// them: a program the test started is a row the person may end, and its End ends it, unless the tests run as
/// administrator, as on a GitHub runner, where every row is kept from an end and none ends; and the page offers Task Manager.
/// A critical value's tooltip lists them asking Windows for no right to end any, every other second, into the same buffer.
/// </summary>
public sealed class WindowsProcessesTests
{
    private static readonly ValueFormat Format = new(Texts.English, CultureInfo.InvariantCulture);

    [Fact]
    public void AProgramTheTestStartedIsListedAndEndedUnlessRaised()
    {
        using var ping = DesktopProcess.Start(Path.Combine(Environment.SystemDirectory, "PING.EXE"), ["-n", "999", "127.0.0.1"], unelevated: true);
        var clock = new FakeTimeProvider();
        var listed = new WindowsProcesses();
        var tooltip = new WindowsProcesses(asksEndRight: false);
        var tip = tooltip.List().Processes.Single(process => process.Id == ping.Id);
        var before = GC.GetAllocatedBytesForCurrentThread();
        _ = tooltip.List();
        var again = GC.GetAllocatedBytesForCurrentThread() - before;
        var page = new WindowProcesses(listed, clock, NullLogger.Instance);

        _ = page.View(ProgramSort.Name, Format);
        clock.Advance(TimeSpan.FromSeconds(1));
        var view = page.View(ProgramSort.Name, Format);
        var row = view?.Programs.SingleOrDefault(program => string.Equals(program.Name, "ping", StringComparison.OrdinalIgnoreCase));
        var ended = row is null ? page.End("PING") : page.End(row.Name);

        Assert.Equal(SystemMonitor.TaskManager, page.Monitor);
        Assert.Equal((EndRight.NotYours, true), (tip.Right, again < 1 << 20));
        Assert.Equal(
            (true, !listed.Raised, listed.Raised ? null : 0, !listed.Raised),
            (view?.Measured, row is not null, ended, ping.WaitForExit(TimeSpan.FromSeconds(listed.Raised ? 0 : 10))));
    }
}
