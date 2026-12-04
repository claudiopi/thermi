using Thermi.Core.Bridge;
using Thermi.Core.Processes;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The busiest programs (<c>docs/specs/015-processes/spec.md</c>, R3, R4, R7 and R8): two listings of the processes, read a
/// second apart on each OS, counted as programs, and which of them the person may end.
/// </summary>
public sealed class ProcessTests
{
    // Rows: each a kind of process the count treats apart, on the OS whose listing holds it.
    [Theory]
    [InlineData(HostOs.Windows, "a browser of many processes")]
    [InlineData(HostOs.MacOS, "an app with helpers in its bundle")]
    [InlineData(HostOs.Linux, "gone, new and reused")]
    [InlineData(HostOs.Windows, "kept from thermi")]
    [InlineData(HostOs.MacOS, "kept from thermi")]
    public void TheBusiestAreCountedByProgram(HostOs os, string kind)
    {
        var recorded = TestFiles.Processes(os);
        var (before, after) = kind == "gone, new and reused" ? Churned(recorded) : (recorded.Before, recorded.After);

        var byCpu = BusyPrograms.Count(before, after, recorded.Between, os, ProgramSort.Cpu, count: 100);
        var byMemory = BusyPrograms.Count(before, after, recorded.Between, os, ProgramSort.Memory, count: 100);

        Assert.Equal(byCpu.Programs.Select(program => program.Cpu).OrderDescending(), byCpu.Programs.Select(program => program.Cpu));
        Assert.Equal(byMemory.Programs.Select(program => program.Memory).OrderDescending(), byMemory.Programs.Select(program => program.Memory));
        Assert.InRange(byCpu.Programs.Sum(program => program.Cpu), 0, 100);
        Assert.Equal(os == HostOs.MacOS, byCpu.OwnOnly);
        var listed = BusyPrograms.Count(before, after, recorded.Between, os, ProgramSort.Cpu).Programs;
        Assert.Equal(Math.Min(BusyPrograms.Listed, byCpu.Programs.Count), listed.Count);
        var named = byCpu.Programs.ToDictionary(program => program.Name, BusyPrograms.Comparer(os));
        switch (kind)
        {
            case "a browser of many processes":
                var chrome = after.Processes.Where(process => process.Name == "chrome").ToList();
                Assert.True(chrome.Count > 5);
                Assert.Equal(chrome.Count, named["chrome"].Processes.Count);
                Assert.Equal(chrome.Sum(process => process.Memory), named["chrome"].Memory);
                Assert.Equal(Share(recorded, "chrome"), named["chrome"].Cpu, precision: 6);
                break;
            case "an app with helpers in its bundle":
                var helpers = after.Processes.Where(process => process.Name.StartsWith("Google Chrome", StringComparison.Ordinal)).ToList();
                Assert.True(helpers.Count > 5);
                Assert.All(helpers, helper => Assert.Equal("Google Chrome", BusyPrograms.ProgramOf(helper, os)));
                break;
            case "gone, new and reused":
                // Firefox's content processes are Firefox, which keeps only the CPU of those listed at both as themselves.
                var whole = BusyPrograms.Count(recorded.Before, recorded.After, recorded.Between, os, ProgramSort.Cpu, count: 100)
                    .Programs.ToDictionary(program => program.Name, StringComparer.Ordinal);
                Assert.Equal(whole["firefox"].Cpu - Share(recorded, "Web Content"), named["firefox"].Cpu, precision: 6);
                Assert.Equal(whole["bash"].Cpu, named["bash"].Cpu, precision: 6);
                Assert.DoesNotContain("gone", named.Keys);
                break;
            default:
                // Windows' kernel shows its memory, its CPU time kept from thermi; a Mac's other users' processes show nothing.
                Assert.Equal(os == HostOs.Windows, named.TryGetValue("System", out var system) && system.Cpu == 0 && system.Memory > 0);
                Assert.DoesNotContain("Idle", named.Keys);
                Assert.True(os != HostOs.MacOS || !(named.ContainsKey("WindowServer") || named.ContainsKey("Google Chrome")));
                break;
        }
    }

    // Rows: the OS's own, thermi's, another user's, a program with some processes of the person's, and the person's alone.
    [Theory]
    [InlineData(HostOs.Windows, "svchost", KeptFromEnd.OsNeeds, 0)]
    [InlineData(HostOs.Windows, "thermi-sensors", KeptFromEnd.Thermi, 0)]
    [InlineData(HostOs.Linux, "gnome-shell", KeptFromEnd.OsNeeds, 0)]
    [InlineData(HostOs.Linux, "NetworkManager", KeptFromEnd.NotYours, 0)]
    [InlineData(HostOs.Linux, "bash", null, 13)]
    [InlineData(HostOs.Windows, "chrome", null, -1)]
    [InlineData(HostOs.MacOS, "loginwindow", KeptFromEnd.OsNeeds, 0)]
    public void WhatTheOsNeedsIsNeverEnded(HostOs os, string program, KeptFromEnd? kept, int endable)
    {
        var recorded = TestFiles.Processes(os);
        var processes = recorded.After.Processes.Where(process => BusyPrograms.Comparer(os).Equals(BusyPrograms.ProgramOf(process, os), program)).ToList();
        var listing = recorded.After with { Processes = [.. processes.Select(process => process with { Memory = Math.Max(1, process.Memory) })] };

        var row = Assert.Single(BusyPrograms.Count(recorded.Before, listing, recorded.Between, os, ProgramSort.Memory).Programs);

        Assert.Equal(kept, row.Kept);
        Assert.Equal(endable < 0 ? processes.Count : endable, row.Endable.Count);
        Assert.All(row.Endable, process => Assert.Equal(EndRight.Yours, process.Right));
    }

    // Firefox's content processes as Linux listed them, but one gone by the second listing, one new in it with CPU time
    // already, and one whose id the second listing gives to a process of another name.
    private static (ProcessListing Before, ProcessListing After) Churned(RecordedProcesses recorded)
    {
        var content = recorded.After.Processes.Where(process => process.Name == "Web Content").ToList();
        var gone = recorded.Before.Processes[0] with { Id = 999_001, Name = "gone" };
        var born = content[0] with { Id = 999_002, Cpu = TimeSpan.FromHours(1) };
        var reused = content[1] with { Name = "bash", Path = "/usr/bin/bash", Cpu = TimeSpan.FromHours(1) };
        var after = recorded.After.Processes.Where(process => process.Id != content[1].Id).Append(born).Append(reused);
        var before = recorded.Before.Processes.Where(process => process.Name != "Web Content" || process.Id == content[1].Id).Append(gone);
        return (recorded.Before with { Processes = [.. before] }, recorded.After with { Processes = [.. after] });
    }

    // A program's share of the whole PC's CPU between the recorded listings, from its processes listed at both.
    private static double Share(RecordedProcesses recorded, string name)
    {
        var before = recorded.Before.Processes.Where(process => process.Name == name).ToDictionary(process => process.Id);
        var used = recorded.After.Processes
            .Where(process => process.Name == name && before.ContainsKey(process.Id))
            .Sum(process => ((process.Cpu ?? TimeSpan.Zero) - (before[process.Id].Cpu ?? TimeSpan.Zero)).TotalSeconds);
        return used / (recorded.Between.TotalSeconds * recorded.After.Processors) * 100;
    }
}
