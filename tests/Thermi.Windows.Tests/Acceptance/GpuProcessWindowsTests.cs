extern alias sensors;

using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Children;
using sensors::Thermi.Sensors.Windows.Pipe;
using sensors::Thermi.Sensors.Windows.Reading;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Windows.Tests.Processes;
using Thermi.Windows.Tests.Sensors.Children;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// Spec 011: the GPUs read in a process of their own (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md). The
/// host is this assembly above normal, unelevated on a desktop of its own, running <c>thermi-sensors</c>' own modes on
/// the recording's devices, and its GPUs' processes are this assembly again, started by the real starter, writing the
/// recording's GPUs only as the test signals them (<see cref="ChildRig"/>).
/// </summary>
public sealed class GpuProcessWindowsTests
{
    private static readonly TimeSpan Patience = ChildRig.Patience;

    private static long Now => TimeProvider.System.GetTimestamp();

    // A child killed, one that faults, one silent after a line, one that never writes, and one whose slow reads name many
    // devices, on one host: each death is logged with its exit code and rests the GPUs, the CPU and the fans never stop.
    [Fact]
    public async Task AGpuChildThatDiesBlanksOnlyTheGpus()
    {
        // The faulting child is told its first line only once the killed one's GPUs aged out, about 3 s after it started: its
        // first-line window leaves room for a loaded runner, where the host's ticks come late.
        await using var rig = new ChildRig("console", "rest=1;firstLine=15;quiet=10");
        await rig.ListenAsync();

        // The killed child and the slow one write on: a loaded runner may hold a first line back until its values aged out.
        using var killed = await rig.NextChildAsync();
        killed.Tell("free");
        await rig.SnapshotAsync(ChildRig.HasGpus, what: "with the GPUs");
        ChildProcesses.End(killed.Id);
        await rig.SaidAsync(said => said.Contains($"process {killed.Id} ended with exit code", StringComparison.Ordinal), "the killed child's end");
        await rig.SnapshotAsync(ChildRig.HasNoGpus, Now, "with the GPUs aged out");

        using var faulting = await rig.NextChildAsync();
        faulting.Tell("line");
        faulting.Tell("fault");
        await rig.SaidAsync(said => said.Contains($"process {faulting.Id} ended with exit code 0xC0000005", StringComparison.Ordinal), "the fault's code");

        using var silent = await rig.NextChildAsync();
        silent.Tell("line");
        await rig.SaidAsync(said => said.Contains($"process {silent.Id} wrote no line for 10 s", StringComparison.Ordinal), "the silent child's end");

        using var mute = await rig.NextChildAsync();
        await rig.SaidAsync(said => said.Contains($"process {mute.Id} wrote no first line within 15 s", StringComparison.Ordinal), "the mute child's end");

        using var slow = await rig.NextChildAsync();
        slow.Tell("slow", "free");
        await rig.SnapshotAsync(ChildRig.HasGpus, Now, "with the slow child's GPUs");
        // The host takes a child's lines in turn, so it said the second slow line before the refused one after it.
        slow.Tell("slow", "refused");
        await rig.SaidAsync(said => said.Contains($"process {slow.Id} could not join MMCSS", StringComparison.Ordinal), "the line after the second slow one");

        var said = rig.Log.Where(line => line.StartsWith("Reading ", StringComparison.Ordinal)).ToList();
        Assert.Equal(10, said.Count);
        Assert.All(said, line => Assert.Contains($"Reading {SignalledChild.Gpu} failed after 0.7 s ({new string('x', 200)}).", line, StringComparison.Ordinal));
        Assert.All(rig.Snapshots, each => Assert.True(ChildRig.HasOwn(each.Snapshot)));
        // The first read waits for its child's first line (R10) after its devices' stamp, so its gap may hold that wait too.
        var reads = rig.Snapshots.Select(each => ChildTestModes.ReadAt(each.Snapshot)).ToList();
        var gaps = reads.Zip(reads.Skip(1), TimeProvider.System.GetElapsedTime).ToList();
        var firstWait = ChildPeriods.Of(ChildKind.Gpus).FirstWait;
        Assert.True(gaps[0] < firstWait + TimeSpan.FromSeconds(2.5), $"The host's first read took {gaps[0].TotalSeconds:0.0} s.");
        Assert.All(gaps.Skip(1), gap => Assert.True(
            gap < TimeSpan.FromSeconds(2.5), $"The host read its own devices {gap.TotalSeconds:0.0} s after the last."));
    }

    // A child that asks, whose successor writes its first line only after a value of the old one would have aged out; the
    // rescan; a successor that dies before its first line; the child read dying while a successor starts; and a replaced
    // child deaf to its closed pipe: the GPUs blank only while no child is read.
    [Fact]
    public async Task TheHostReplacesAGpuChildWithoutABlank()
    {
        await using var rig = new ChildRig("console", "rest=1;rescan=15");
        await rig.ListenAsync();

        using var first = await rig.NextChildAsync();
        first.Tell("free");
        await rig.SnapshotAsync(ChildRig.HasGpus, what: "with the first child's GPUs");
        first.Tell("ask");
        using var second = await rig.NextChildAsync();
        await Task.Delay(LatestSnapshot.MaxAge + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);
        second.Tell("free");
        Assert.True(ChildProcesses.Exits(first.Id, TimeSpan.FromSeconds(10)), "The replaced child did not exit once its pipe closed.");

        using var third = await rig.NextChildAsync();
        ChildProcesses.End(third.Id);
        await rig.SaidAsync(said => said.Contains($"process {third.Id} ended", StringComparison.Ordinal), "the successor's death");
        using var fourth = await rig.NextChildAsync();
        var blankFrom = Now;
        ChildProcesses.End(second.Id);
        await rig.SnapshotAsync(ChildRig.HasNoGpus, Now, "with the GPUs aged out");
        fourth.Tell("free");
        await rig.SnapshotAsync(ChildRig.HasGpus, Now, "with the fourth child's GPUs");
        var blankTo = Now;

        fourth.Tell("ask");
        using var fifth = await rig.NextChildAsync();
        // Held from now, so Windows still tells when it ended once it did.
        using var deaf = Process.GetProcessById(fourth.Id);
        _ = deaf.SafeHandle;
        fourth.Tell("deaf");
        fifth.Tell("free");
        var replaced = TimeProvider.System.GetUtcNow();
        Assert.True(deaf.WaitForExit(TimeSpan.FromSeconds(10)), "The deaf child was not ended.");
        var gone = ChildProcesses.EndOf(deaf) - replaced;
        await rig.SnapshotAsync(ChildRig.HasGpus, Now, "after the deaf child's end");

        fifth.Tell("deaf");
        rig.Host.Kill();
        var orphaned = ChildProcesses.Exits(fifth.Id, TimeSpan.FromSeconds(10));

        var read = rig.Snapshots.First(each => ChildRig.HasGpus(each.Snapshot)).At;
        Assert.All(
            rig.Snapshots.Where(each => each.At > read && (each.At < blankFrom || each.At > blankTo)),
            each => Assert.True(ChildRig.HasGpus(each.Snapshot), "A second went out without the GPUs while a child was read."));
        Assert.True(gone < TimeSpan.FromSeconds(10), $"The deaf child lived {gone.TotalSeconds:0.0} s after its successor began writing.");
        Assert.DoesNotContain(rig.Log, said => Died(said, first.Id) || Died(said, fourth.Id));
        Assert.True(orphaned, "Killing the host left its child running.");
    }

    // A host's first read: its child's first line in time, late, held back by a rest, after the child ended with the host's
    // last read, and the user's host ending with its child; and a successor's ask soon after the last, held back as a death.
    [Theory] // Rows: each a way a first read meets its child, the user's host's own end, and a second ask held back (R16)
    [InlineData("in time")]
    [InlineData("late")]
    [InlineData("resting")]
    [InlineData("ended")]
    [InlineData("user")]
    [InlineData("asking")]
    public async Task TheGpuChildLivesWhileTheHostReads(string kind)
    {
        var periods = kind switch
        {
            "late" => "firstWait=1",
            "resting" => "firstWait=20;rest=60;linger=2",
            "asking" => "firstWait=20;rest=60",
            "ended" => "firstWait=20;linger=2;tick=4",
            _ => "firstWait=20",
        };
        await using var rig = new ChildRig(kind == "user" ? "user" : "console", periods, first: kind == "in time" ? "gpus:line" : "");
        await rig.ListenAsync();
        using var child = await rig.NextChildAsync();
        switch (kind)
        {
            case "in time":
                await rig.SnapshotAsync(_ => true, what: "at all");
                Assert.True(ChildRig.HasGpus(rig.Snapshots[0].Snapshot));
                break;
            case "late":
                Assert.False(ChildRig.HasGpus(await rig.SnapshotAsync(_ => true, what: "at all")));
                child.Tell("line");
                await rig.SaidAsync(said => said.Contains($"process {child.Id} wrote its first line", StringComparison.Ordinal), "the late first line");
                break;
            case "resting":
                // Past the linger, as a child late to start on a loaded runner dies: the first read still waits for it.
                await Task.Delay(TimeSpan.FromSeconds(3), TimeProvider.System, TestContext.Current.CancellationToken);
                child.Tell("die 3");
                await rig.SaidAsync(said => said.Contains($"process {child.Id} ended with exit code 0x00000003", StringComparison.Ordinal), "the death");
                await rig.LeaveAsync();
                await Task.Delay(TimeSpan.FromSeconds(4), TimeProvider.System, TestContext.Current.CancellationToken);
                var listened = Now;
                await rig.ListenAsync();
                // On the host's own clock: a read that waited for a child holds the next back, and this process's delays count for none.
                await rig.SnapshotAsync(_ => rig.Snapshots.Count(each => each.At > listened) > 1, listened, "twice once listened again");
                var reads = rig.Snapshots.Where(each => each.At > listened).Take(2).Select(each => ChildTestModes.ReadAt(each.Snapshot)).ToList();
                Assert.True(TimeProvider.System.GetElapsedTime(reads[0], reads[1]) < TimeSpan.FromSeconds(10), "A read during a rest waited for a child.");
                await Task.Delay(TimeSpan.FromSeconds(3), TimeProvider.System, TestContext.Current.CancellationToken);
                Assert.False(rig.ChildJoined(), "A child started during a rest.");
                break;
            case "ended":
                child.Tell("free");
                await rig.SnapshotAsync(ChildRig.HasGpus, what: "with the GPUs");
                await rig.LeaveAsync();
                Assert.True(ChildProcesses.Exits(child.Id, Patience), "The child outlived the host's last read.");
                // At once, before the host's next tick could see the child gone: its first read still waits for the next.
                var again = Now;
                await rig.ListenAsync();
                using (var next = await rig.NextChildAsync())
                {
                    next.Tell("line");
                    // Looked at past the one line's age, as a loaded runner holds a test back: the first read is the one that waited.
                    await Task.Delay(LatestSnapshot.MaxAge + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);
                    var first = await rig.SnapshotAsync(_ => true, again, "once listened again");
                    Assert.True(ChildRig.HasGpus(first), $"The first read did not wait. {rig.Said()}");
                }

                Assert.DoesNotContain(rig.Log, said => Died(said, child.Id));
                break;
            case "asking":
                child.Tell("line");
                child.Tell("ask");
                using (var next = await rig.NextChildAsync())
                {
                    next.Tell("line");
                    next.Tell("ask");
                    await Task.Delay(TimeSpan.FromSeconds(4), TimeProvider.System, TestContext.Current.CancellationToken);
                    Assert.False(rig.ChildJoined(), "A second ask within ten rests was answered at once.");
                }

                break;
            default:
                child.Tell("line");
                await rig.SnapshotAsync(ChildRig.HasGpus, what: "with the GPUs");
                await rig.LeaveAsync();
                Assert.True(rig.Host.WaitForExit(Patience), "The user's host outlived its last client.");
                Assert.True(ChildProcesses.Exits(child.Id, TimeSpan.FromSeconds(5)), "The child outlived the user's host.");
                break;
        }
    }

    // The shipped thermi-sensors --gpus beside a planted NVIDIA's and AMD's library, a test's child that tells what it
    // inherited, and a dump in the same folder: the child loads no planted library, takes the host's priority, its young
    // generation and its pipe alone, writes stamped lines and exits once its pipe closes; the dump loads no planted library
    // and starts no child.
    [Fact]
    public async Task AGpuChildStartsAsItsHostSays()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "dumps", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string[] planted = [Path.Combine(folder, "nvapi64.dll"), Path.Combine(folder, "atiadlxx.dll")];
        Array.ForEach(planted, each => File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), each));
        var shipped = Path.Combine(AppContext.BaseDirectory, "thermi-sensors.exe");

        await using (var rig = new ChildRig($"driver gpus {shipped}", folder: folder))
        {
            var said = await rig.SaidAsync(line => line.StartsWith("child ", StringComparison.Ordinal), "the child's id");
            var id = int.Parse(said["child ".Length..], CultureInfo.InvariantCulture);
            await rig.SaidAsync(said => rig.Log.Count(line => line.StartsWith('{')) >= 3, "three lines");
            using var child = Process.GetProcessById(id);
            Assert.Equal(ProcessPriorityClass.AboveNormal, child.PriorityClass);
            Assert.Empty(planted.Intersect(Modules(child), StringComparer.OrdinalIgnoreCase));
            var lines = rig.Log.Where(line => line.StartsWith('{')).Select(line => ChildLines.Read(System.Text.Encoding.UTF8.GetBytes(line))).ToList();
            Assert.All(lines, line => Assert.True(line is not null && line.Read.Values.All(at => at <= Now)));
            await rig.Host.Input.WriteLineAsync("close");
            Assert.Equal("exit 0", await rig.SaidAsync(said => said.StartsWith("exit ", StringComparison.Ordinal), "the child's exit"));
        }

        await using (var rig = new ChildRig($"driver gpus {ChildTestModes.Exe}", folder: folder))
        {
            using var child = await rig.NextChildAsync();
            child.Tell("report");
            var report = ChildLines.Read(System.Text.Encoding.UTF8.GetBytes(await rig.SaidAsync(said => said.StartsWith('{'), "the report")))!;
            Assert.Equal("priority=AboveNormal gc=200000 held=no", report.Slow.Single().Name);
        }

        var file = Path.Combine(folder, "dump.jsonl");
        using var dump = DesktopProcess.Start(shipped, ["--dump", file, "--seconds", "4"], unelevated: true, folder: folder);
        var seen = new List<string>();
        using (var dumping = Process.GetProcessById(dump.Id))
        {
            while (!dump.WaitForExit(TimeSpan.FromMilliseconds(200)))
            {
                seen.AddRange(Modules(dumping));
                Assert.Empty(Children(dump.Id));
            }
        }

        Assert.Equal(0, dump.ExitCode);
        Assert.NotEmpty(seen);
        Assert.Empty(planted.Intersect(seen, StringComparer.OrdinalIgnoreCase));
    }

    // A child on the fake clock, reading the recording's GPUs: the NVIDIA one fails at its second update and is never asked
    // again, the line asking for a successor once its rest passed; the AMD one stalls from second 70 past the read limit.
    [Fact]
    public async Task AGpuBackFromItsRestMakesItsChildAskForASuccessor()
    {
        var clock = new FakeTimeProvider();
        using var gpus = new RecordedChild(TestRecordings.Admin, ChildTestModes.IsGpu, (id, count) => id switch
        {
            "/gpu-nvidia/0" when count == 2 => Task.FromException(new IOException("The driver reset.")),
            "/gpu-amd/0" when count > 70 => Task.Delay(Timeout.InfiniteTimeSpan, clock),
            _ => Task.CompletedTask,
        });
        var hung = new List<int>();
        var second = 0;
        using var reads = ChildReads.Gpus(clock, gpus, () => hung.Add(second));
        var asked = new List<int>();
        for (; second < 135; second++)
        {
            var pass = reads.ReadAsync(TestContext.Current.CancellationToken);
            var waited = pass.IsCompleted ? TimeSpan.Zero : DeviceUpdates.Patience;
            clock.Advance(waited);
            var line = await pass.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);
            clock.Advance(TimeSpan.FromSeconds(1) - waited);
            if (line.Successor)
            {
                asked.Add(second);
            }
        }

        Assert.Equal((61, 135 - 61), (asked[0], asked.Count));
        Assert.Equal((1, 2), (gpus.Opened, gpus.Updates("/gpu-nvidia/0")));
        Assert.Equal(70 + (int)SensorPipeServer.ReadLimit.TotalSeconds + 1, hung[0]);
    }

    // The host on the fake clock: the rescan's successor falls silent right after its first line, and exits once ended.
    // The next starts as it exited, with no rest, so the GPUs blank for 7 s, its 10 s of quiet and the tick that ends it
    // less the 3 s a value lasts. The next rescan's successor reads 20 s before it falls silent: a death that rests.
    [Fact]
    public void ASuccessorSilentAsItTookOverIsReplacedAtOnce()
    {
        var clock = new FakeTimeProvider();
        var second = 0;
        var children = new List<(int Second, FakeChild Child, Action<IChild, ChildLine> Line)>();
        IChild Start(Action<IChild, ChildLine> line, Action<IChild> dropped)
        {
            children.Add((second, new FakeChild(children.Count + 1, "exiting", clock), line));
            return children[^1].Child;
        }

        using var host = new ChildHost(clock, ChildCommand.Gpus, Start, new ChildLogs(_ => { }, _ => { }, (_, _, _) => { }));
        _ = host.BeginAsync();
        var blank = new List<int>();
        for (; second < 1400; second++, clock.Advance(TimeSpan.FromSeconds(1)))
        {
            foreach (var (_, child, line) in children.Where(each => each.Child.Exit is null && Writes(each.Child.Id, second - each.Second)))
            {
                line(child, Gpus(clock));
            }

            if (host.Sensors(new HashSet<string>()) is { Count: > 0 } sensors && sensors.All(sensor => sensor.Value is null))
            {
                blank.Add(second);
            }
        }

        Assert.Equal("0 600 611 1211 1301", string.Join(' ', children.Select(child => child.Second)));
        Assert.Equal(7, blank.Count(at => at < 611));

        static bool Writes(int id, int since)
        {
            return id switch
            {
                2 => since == 0,
                4 => since < 20,
                _ => true,
            };
        }
    }

    private static ChildLine Gpus(FakeTimeProvider clock) =>
        new([new RawSensor("/gpu-nvidia/0/temperature/0", "GpuNvidia", "NVIDIA GeForce RTX 5060 Ti", "Temperature", "GPU Core", 50)])
        {
            Read = new Dictionary<string, long>(StringComparer.Ordinal) { ["/gpu-nvidia/0"] = clock.GetTimestamp() },
        };

    // Whether the host told the child's death: an exit, or a silence it ended.
    private static bool Died(string said, int id) =>
        said.Contains($"process {id} ended", StringComparison.Ordinal) || said.Contains($"process {id} wrote no", StringComparison.Ordinal);

    private static string[] Modules(Process process)
    {
        try
        {
            process.Refresh();
            return [.. process.Modules.Cast<ProcessModule>().Select(module => module.FileName)];
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It ended meanwhile.
            return [];
        }
    }

    // The processes thermi-sensors started, by their parent's id.
    private static int[] Children(int parent) =>
        [.. Process.GetProcessesByName("thermi-sensors").Where(process => ParentOf(process) == parent).Select(process => process.Id)];

    private static int? ParentOf(Process process)
    {
        using (process)
        {
            return ProcessParents.Of(process.Id);
        }
    }
}
