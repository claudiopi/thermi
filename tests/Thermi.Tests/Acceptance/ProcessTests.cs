using Thermi.Core.Bridge;
using Thermi.Core.Processes;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The busiest programs (<c>docs/specs/015-processes/spec.md</c>, R3, R4 and R6 to R9): two listings of the processes, read
/// a second apart on each OS while a program of the recorder's own spun one core, counted as rows, which of them the
/// person may end, and what an end reaches.
/// </summary>
public sealed class ProcessTests
{
    // Each recording's spinner: on Windows `cmd` running a `pwsh` that spins, on Linux `sh` running `yes`, and on a Mac an
    // app's main process running its helper, which spins.
    private const int WindowsSpinner = 77964;
    private const int WindowsShell = 89732;
    private const int Thermi = 75912;

    // The console Windows gave the spinner's `cmd`.
    private const int Console = 17956;

    // Linux's spinner's shell, and GNOME's Shell, which a login shell may start as a desktop's session leader.
    private const int LinuxShell = 3961496;
    private const int LinuxSpinner = 3961498;
    private const int GnomeShell = 677298;

    // The Mac's spinning app, and a shell of Apple's, which a terminal app runs.
    private const int MacSpinner = 45646;
    private const int MacShell = 45638;
    private const string WebKit = "/System/Library/Frameworks/WebKit.framework/Versions/A/XPCServices";

    // Rows: each a kind of process the count treats apart, on the OS whose listing holds it.
    [Theory]
    [InlineData(HostOs.Windows, "a browser and a spinning shell")]
    [InlineData(HostOs.MacOS, "an app with its helper")]
    [InlineData(HostOs.Linux, "gone, new and reused")]
    [InlineData(HostOs.Linux, "shells and others' apart")]
    [InlineData(HostOs.Windows, "no time between")]
    [InlineData(HostOs.MacOS, "kept from thermi")]
    public void TheBusiestAreCountedByProgram(HostOs os, string kind)
    {
        var recorded = TestFiles.Processes(os);
        var (before, after) = kind == "gone, new and reused" ? Churned(recorded) : (recorded.Before, recorded.After);
        var between = kind == "no time between" ? TimeSpan.Zero : recorded.Between;

        var count = BusyPrograms.Count(before, after, between, os, ProgramSort.Cpu, count: 500);

        Assert.Equal(count.Programs.Select(row => row.Cpu).OrderDescending(), count.Programs.Select(row => row.Cpu));
        Assert.InRange(count.Programs.Sum(row => row.Cpu), 0, 100);
        Assert.Equal(os == HostOs.MacOS, count.OwnOnly);
        Assert.Equal(BusyPrograms.Listed, BusyPrograms.Count(before, after, between, os, ProgramSort.Memory).Programs.Count);
        var rows = count.Programs.ToLookup(row => row.Name, BusyPrograms.Comparer(os));
        switch (kind)
        {
            case "a browser and a spinning shell":
                // One core of 32 is 3.125 % of the PC; a service and the kernel count, read without opening them.
                Assert.Equal($"pwsh ({WindowsSpinner})", count.Programs[0].Name);
                Assert.InRange(count.Programs[0].Cpu, 3.0, 3.2);
                var chrome = after.Processes.Where(process => process.Name == "chrome").ToList();
                var browser = Assert.Single(rows["CHROME"]);
                Assert.Equal((chrome.Count, chrome.Sum(process => process.Memory)), (browser.Processes.Count, browser.Memory));
                Assert.True(chrome.Count > 5 && rows["System"].Single().Cpu > 0 && rows["dwm"].Single().Cpu > 0);
                Assert.Single(rows["explorer"]);
                break;
            case "an app with its helper":
                // One core of 10 is 10 % of the Mac; Chrome, another user's, is read not at all.
                var spinner = Assert.Single(rows["Spinner"]);
                var spun = after.Processes.Where(process => process.Name.StartsWith("Spinner", StringComparison.Ordinal)).Sum(process => process.Memory);
                Assert.Equal((2, spun), (spinner.Processes.Count, spinner.Memory));
                Assert.InRange(spinner.Cpu, 9.5, 10.1);
                Assert.Empty(rows["Google Chrome"]);
                break;
            case "gone, new and reused":
                // `yes` spun one core of 24; listed again under another start, it is another process, which adds nothing.
                Assert.Equal(0, Assert.Single(rows["yes"]).Cpu);
                var whole = BusyPrograms.Count(recorded.Before, recorded.After, recorded.Between, os, ProgramSort.Cpu, count: 500)
                    .Programs.ToLookup(row => row.Name, StringComparer.Ordinal);
                Assert.InRange(whole["yes"].Single().Cpu, 4.0, 4.3);
                Assert.Equal(whole["firefox"].Single().Cpu - Share(recorded, "Web Content"), rows["firefox"].Single().Cpu, precision: 6);
                break;
            case "shells and others' apart":
                var bash = after.Processes.Where(process => process.Name == "bash").ToList();
                Assert.All(bash, shell => Assert.Single(rows[$"bash ({shell.Id})"]));
                var others = count.Programs.Count(row => row.Name.StartsWith("bash", StringComparison.Ordinal) && row.Kept == KeptFromEnd.NotYours);
                Assert.Equal(bash.Count(shell => shell.Right == EndRight.NotYours), others);
                Assert.Equal(2, rows["systemd"].Count());
                break;
            case "no time between":
                Assert.All(count.Programs, row => Assert.Equal(0, row.Cpu));
                break;
            default:
                Assert.DoesNotContain(count.Programs, row => row.Name is "WindowServer" or "Finder" or "Dock");
                Assert.All(count.Programs, row => Assert.True(row.Cpu > 0 || row.Memory > 0));
                break;
        }
    }

    // Rows: the OS's own by name, by path and by kernel, thermi's, another user's, and the person's from a thermi raised or not:
    // on a Mac an app and a shell of Apple's the person runs among them, and the web view's process of an app's WebKit.
    [Theory]
    [InlineData(HostOs.Windows, "svchost", KeptFromEnd.OsNeeds)]
    [InlineData(HostOs.Windows, "thermi", KeptFromEnd.Thermi)]
    [InlineData(HostOs.Linux, "kthreadd", KeptFromEnd.OsNeeds)]
    [InlineData(HostOs.Linux, "gnome-shell (deleted)", KeptFromEnd.OsNeeds)]
    [InlineData(HostOs.Linux, "NetworkManager", KeptFromEnd.NotYours)]
    [InlineData(HostOs.MacOS, "Dock", KeptFromEnd.OsNeeds)]
    [InlineData(HostOs.MacOS, "Terminal mine", null)]
    [InlineData(HostOs.MacOS, "zsh", null)]
    [InlineData(HostOs.MacOS, "com.apple.WebKit.WebContent", KeptFromEnd.ServesAnApp)]
    [InlineData(HostOs.Windows, "chrome raised", KeptFromEnd.Raised)]
    [InlineData(HostOs.Windows, "chrome", null)]
    public void WhatTheOsNeedsIsNeverEnded(HostOs os, string program, KeptFromEnd? kept)
    {
        var recorded = TestFiles.Processes(os);
        var name = program.Split(' ')[0];
        var deleted = program.EndsWith("(deleted)", StringComparison.Ordinal);
        var processes = recorded.After.Processes
            .Where(process => BusyPrograms.Comparer(os).Equals(BusyPrograms.ProgramOf(process, os), name))
            .Select(process => process with { Memory = Math.Max(1, process.Memory), Path = deleted ? "/usr/bin/gnome-shell (deleted)" : process.Path })
            .Select(process => program.EndsWith("mine", StringComparison.Ordinal) ? process with { Right = EndRight.Yours, Started = 1 } : process);
        // The recording holds no web view's process: one as a Mac lists it, which launchd starts for the app.
        ListedProcess[] webView = name.StartsWith("com.apple.WebKit", StringComparison.Ordinal)
            ? [new ListedProcess(9001, 1, 1, name, $"{WebKit}/{name}.xpc/Contents/MacOS/{name}", TimeSpan.Zero, 1 << 20, EndRight.Yours)]
            : [];
        var listing = recorded.After with { Processes = [.. processes, .. webView] };
        var raised = program.EndsWith("raised", StringComparison.Ordinal);

        var rows = BusyPrograms.Count(recorded.Before, listing, recorded.Between, os, ProgramSort.Memory, raised: raised).Programs;

        var named = rows.Where(each => BusyPrograms.Comparer(os).Equals(each.Program, name)).ToList();
        Assert.NotEmpty(named);
        Assert.All(named, row => Assert.Equal(kept, row.Kept));
        Assert.Equal(kept is null, ProgramEnd.Plan(named[0], listing, os, asking: 0).Reach.Count > 0);
    }

    // Rows: a tree, the tree of the process that asks, an app's helper, a process replaced since, the children an end never
    // reaches, the shells a desktop and a screen reader run in, a shell given a gone parent's id, and an app over Apple's shell, which it ends too.
    [Theory]
    [InlineData(HostOs.Windows, "a tree")]
    [InlineData(HostOs.Windows, "asked from inside")]
    [InlineData(HostOs.MacOS, "an app's helper")]
    [InlineData(HostOs.Windows, "replaced")]
    [InlineData(HostOs.Windows, "children never reached")]
    [InlineData(HostOs.Linux, "the shell a desktop runs in")]
    [InlineData(HostOs.MacOS, "an app running a shell of Apple's")]
    [InlineData(HostOs.Linux, "the shell a screen reader runs in")]
    [InlineData(HostOs.Linux, "a shell given the desktop's parent's id")]
    public void AnEndReachesOnlyTheProcessesListed(HostOs os, string kind)
    {
        var recorded = TestFiles.Processes(os);
        var leaves = Leaves(recorded.After);
        var now = kind switch
        {
            "replaced" => Replace(recorded.After, WindowsShell, process => process with { Started = process.Started + 1 }),
            "children never reached" => Replace(
                Replace(Replace(recorded.After, Thermi, process => process with { Started = 1 }), leaves[0], process => process with { Parent = Thermi }),
                leaves[1],
                process => process with { Started = 0 }),
            "the shell a desktop runs in" => Under(recorded.After, GnomeShell, LinuxShell, process => process),
            "the shell a screen reader runs in" => Under(
                recorded.After, GnomeShell, LinuxShell, process => process with { Name = "orca", Path = "/usr/bin/orca" }),
            "a shell given the desktop's parent's id" => Replace(recorded.After, GnomeShell, process => process with { Parent = LinuxShell }),
            "an app running a shell of Apple's" => Under(recorded.After, MacShell, MacSpinner, process => process),
            _ => recorded.After,
        };
        var count = BusyPrograms.Count(recorded.Before, recorded.After, recorded.Between, os, ProgramSort.Cpu, count: 500);
        var named = kind switch
        {
            "an app's helper" or "an app running a shell of Apple's" => "Spinner",
            "children never reached" => "chrome",
            "the shell a desktop runs in" or "the shell a screen reader runs in" or "a shell given the desktop's parent's id" => $"dash ({LinuxShell})",
            _ => $"cmd ({WindowsShell})",
        };
        var row = count.Programs.Single(each => each.Name == named);

        var plan = ProgramEnd.Plan(row, now, os, asking: kind == "asked from inside" ? WindowsSpinner : 0);

        int[] expected = kind switch
        {
            "a tree" => [WindowsSpinner, WindowsShell, Console],
            "an app's helper" => [45648, MacSpinner],
            "an app running a shell of Apple's" => [45648, MacSpinner, MacShell, 45651],
            "children never reached" => [.. row.Processes.Select(process => process.Id).Except(leaves)],
            "a shell given the desktop's parent's id" => [LinuxShell, LinuxSpinner],
            _ => [],
        };
        var reached = plan.Reach.Select(process => process.Id).ToHashSet();
        if (kind == "children never reached")
        {
            // Chrome's processes, and what they started, as a console; never the one thermi started, nor the one with no start.
            Assert.Superset(expected.ToHashSet(), reached);
            Assert.DoesNotContain(reached, leaves.Contains);
        }
        else
        {
            Assert.Equal(expected.Order(), reached.Order());
        }

        // What the end may not reach of the row's own, the notice counts as not ended.
        Assert.Equal(kind == "replaced" ? 1 : 0, plan.Replaced);
        var barred = kind switch
        {
            "children never reached" => 2,
            "asked from inside" or "the shell a desktop runs in" or "the shell a screen reader runs in" => 1,
            _ => 0,
        };
        Assert.Equal(barred, plan.Barred);
        Assert.Equal(plan.Left + 2, ProgramEnd.NotEnded(plan, [EndOutcome.Ended, EndOutcome.Gone, EndOutcome.Refused, EndOutcome.Replaced]));
        // Deepest first: no process comes after one it started.
        Assert.All(
            plan.Reach.Select((process, at) => (process, at)),
            each => Assert.DoesNotContain(plan.Reach.Skip(each.at + 1), later => later.Parent == each.process.Id));
    }

    // Two chrome processes that started none, whose ends an end of chrome is kept from.
    private static int[] Leaves(ProcessListing listing) =>
        [.. listing.Processes
            .Where(process => process.Name == "chrome" && listing.Processes.All(other => other.Parent != process.Id))
            .Take(2)
            .Select(process => process.Id)];

    // The process started by another, after it, as a login shell starts a desktop.
    private static ProcessListing Under(ProcessListing listing, int id, int parent, Func<ListedProcess, ListedProcess> change) =>
        Replace(listing, id, process => change(process) with { Parent = parent, Started = listing.Processes.Single(each => each.Id == parent).Started + 1 });

    private static ProcessListing Replace(ProcessListing listing, int id, Func<ListedProcess, ListedProcess> change) =>
        listing with { Processes = [.. listing.Processes.Select(process => process.Id == id ? change(process) : process)] };

    // Firefox's content processes as Linux listed them, but one gone by the second listing, one new in it with CPU time
    // already, one whose id the second listing gives to a process of another name, and `yes` listed again under another start.
    private static (ProcessListing Before, ProcessListing After) Churned(RecordedProcesses recorded)
    {
        var content = recorded.After.Processes.Where(process => process.Name == "Web Content").ToList();
        var gone = content[2] with { Id = 999_001 };
        var born = content[0] with { Id = 999_002, Cpu = TimeSpan.FromHours(1) };
        var reused = content[1] with { Name = "bash", Path = "/usr/bin/bash", Started = content[1].Started + 1, Cpu = TimeSpan.FromHours(1) };
        var after = recorded.After.Processes
            .Where(process => process.Id != content[1].Id)
            .Select(process => process.Name == "yes" ? process with { Started = process.Started + 1 } : process)
            .Append(born).Append(reused);
        var before = recorded.Before.Processes.Where(process => process.Name != "Web Content" || process.Id == content[1].Id).Append(gone);
        return (recorded.Before with { Processes = [.. before] }, recorded.After with { Processes = [.. after] });
    }

    // A process name's share of the whole PC's CPU between the recorded listings, from its processes listed at both.
    private static double Share(RecordedProcesses recorded, string name)
    {
        var before = recorded.Before.Processes.Where(process => process.Name == name).ToDictionary(process => process.Id);
        var used = recorded.After.Processes
            .Where(process => process.Name == name && before.ContainsKey(process.Id))
            .Sum(process => ((process.Cpu ?? TimeSpan.Zero) - (before[process.Id].Cpu ?? TimeSpan.Zero)).TotalSeconds);
        return used / (recorded.Between.TotalSeconds * recorded.After.Processors) * 100;
    }
}
