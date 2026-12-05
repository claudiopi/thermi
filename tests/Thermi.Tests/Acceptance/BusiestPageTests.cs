using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Processes;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Processes;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The settings window's busiest page (<c>docs/specs/015-processes/spec.md</c>, R1, R2, R6, R9 and R10): the rows it shows
/// from Core's count, an end the person confirmed on a row, and a pill's click that waits for the double-click time.
/// </summary>
public sealed class BusiestPageTests
{
    private const int WindowsShell = 89732;

    // The console Windows gave the shell, which counts as the shell's.
    private const int Console = 17956;
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly ValueFormat Format = new(Texts.English, CultureInfo.InvariantCulture);

    // Rows: each a way rows of one name become one on the page, or stay apart.
    [Theory]
    [InlineData("a shell's processes")]
    [InlineData("kept rows of one name")]
    [InlineData("every program, by name as shown")]
    public void ThePageJoinsRowsOfOneProgram(string kind)
    {
        IReadOnlyList<BusyProgram> rows = kind switch
        {
            "a shell's processes" => [Row("node (1)", "node"), Row("node (2)", "node"), Row("chrome", "chrome", cpu: 5)],
            "kept rows of one name" => [Row("svchost", "svchost", KeptFromEnd.OsNeeds), Row("svchost", "svchost", KeptFromEnd.NotYours)],
            _ =>
            [
                .. Enumerable.Range(0, 20).Select(at => Row($"app{at:D2}", $"app{at:D2}", cpu: at)),
                Row("chrome", "chrome"),
                Row("cmd (7)", "cmd"),
                Row("devenv", "devenv"),
            ],
        };

        // By name, as each row shows: its maker's title where it has one, a lone shell's process its shell's.
        var faces = new Dictionary<string, ProgramFace>
        {
            ["chrome"] = new(null, "Google Chrome"),
            ["cmd"] = new(null, "Windows Command Processor"),
            ["devenv"] = new(null, "Microsoft Visual Studio"),
        };
        var byCpu = ProcessView.Of(new ProgramCount(rows, false), ProgramSort.Cpu, true, false, 8L << 30, Format);
        var byName = ProcessView.Of(new ProgramCount(rows, false), ProgramSort.Name, true, false, 8L << 30, Format, faces);

        switch (kind)
        {
            case "a shell's processes":
                Assert.Equal(["chrome", "node"], byCpu.Programs.Select(program => program.Name));
                Assert.Equal(["node (1)", "node (2)"], byCpu.Programs[1].Instances!.Select(each => each.Name));
                Assert.Null(byCpu.Programs[0].Instances);
                break;
            case "kept rows of one name":
                var kept = Assert.Single(byCpu.Kept);
                Assert.Equal((2, KeptFromEnd.OsNeeds), (kept.Processes, kept.Kept));
                Assert.Null(kept.Instances);
                break;
            default:
                Assert.Equal((rows.Count, "app19"), (byCpu.Programs.Count, byCpu.Programs[0].Name));
                Assert.Equal(["app19", "chrome", "devenv", "cmd (7)"], byName.Programs.Skip(19).Select(program => program.Name));
                break;
        }
    }

    // Rows: each what became of a row between the view the person saw and the end they confirmed.
    [Theory]
    [InlineData("still running")]
    [InlineData("gone")]
    [InlineData("its id given again")]
    [InlineData("replaced before the end")]
    [InlineData("nothing listed")]
    public void AnEndReachesTheRowThePersonSaw(string kind)
    {
        var recorded = TestFiles.Processes(HostOs.Windows);
        static ListedProcess Later(ListedProcess process)
        {
            return process.Id is WindowsShell or Console ? process with { Started = process.Started + 1 } : process;
        }

        var again = recorded.After with { Processes = [.. recorded.After.Processes.Select(Later)] };
        var gone = recorded.After with { Processes = [.. recorded.After.Processes.Where(process => process.Id is not WindowsShell and not Console)] };
        var (later, atEnd) = kind switch
        {
            "gone" => (recorded.After, gone),
            "its id given again" => (again, again),
            "replaced before the end" => (recorded.After, again),
            "nothing listed" => (recorded.After with { Processes = [] }, recorded.After),
            _ => (recorded.After, recorded.After),
        };
        var time = new FakeTimeProvider();
        var processes = new ListedProcesses([recorded.Before, recorded.After, later, atEnd]);
        var page = new WindowProcesses(processes, time, NullLogger.Instance);
        _ = page.View(ProgramSort.Cpu, Format);
        time.Advance(Second);
        var name = $"cmd ({WindowsShell})";
        var seen = page.View(ProgramSort.Cpu, Format)!.Programs.SelectMany(program => program.Instances ?? [program]).Single(program => program.Name == name);
        time.Advance(Second);
        var polled = page.View(ProgramSort.Cpu, Format);

        var left = page.End(name, seen.Shown);

        Assert.Equal(kind == "nothing listed", polled is null);
        Assert.Equal(kind == "still running" ? 0 : null, left);
        Assert.Equal(kind == "still running", processes.Ended.Contains(WindowsShell));
    }

    // Rows: each a click the wait for the double-click time tells apart.
    [Theory]
    [InlineData("the CPU pill")]
    [InlineData("the memory pill")]
    [InlineData("a double-click")]
    [InlineData("another pill")]
    [InlineData("a hold that lifted the CPU pill")]
    public void APillsClickOpensTheBusiestOnceNoSecondComes(string kind)
    {
        var overlay = OverlayConfig.First;
        string Pill(ProgramSort? by)
        {
            return overlay.Items.First(item => BusyPrograms.SortOf(overlay, item.Id) == by).Id;
        }

        var time = new FakeTimeProvider();
        var due = 0;
        var click = new BusiestClick(time, TimeSpan.FromMilliseconds(500)) { Due = () => due++ };

        click.Click(
            2,
            overlay,
            Pill(kind switch { "another pill" => null, "the memory pill" => ProgramSort.Memory, _ => ProgramSort.Cpu }),
            lifted: kind == "a hold that lifted the CPU pill");
        time.Advance(TimeSpan.FromMilliseconds(200));
        if (kind == "a double-click")
        {
            click.Cancel();
        }

        time.Advance(Second);

        var opens = kind is "the CPU pill" or "the memory pill";
        Assert.Equal(opens ? 1 : 0, due);
        Assert.Equal(opens ? (2, kind == "the CPU pill" ? ProgramSort.Cpu : ProgramSort.Memory) : null, click.Take());
    }

    private static BusyProgram Row(string name, string program, KeptFromEnd? kept = null, double cpu = 1) =>
        new(name, cpu, 1 << 20, [new ListedProcess(1, 0, 1, program, null, null, 1 << 20, EndRight.Yours)], kept) { Program = program };

    // Windows' processes as listed one after another, each end of one a success.
    private sealed class ListedProcesses(IReadOnlyList<ProcessListing> listings) : IProcesses
    {
        private int _next;

        public HashSet<int> Ended { get; } = [];

        public HostOs Os => HostOs.Windows;

        public bool Raised => false;

        public ProcessListing List() => listings[Math.Min(_next++, listings.Count - 1)];

        public EndOutcome End(ListedProcess process)
        {
            Ended.Add(process.Id);
            return EndOutcome.Ended;
        }
    }
}
