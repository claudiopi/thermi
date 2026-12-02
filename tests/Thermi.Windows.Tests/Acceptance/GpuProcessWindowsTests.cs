extern alias sensors;

using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Gpus;
using sensors::Thermi.Sensors.Windows.Pipe;
using sensors::Thermi.Sensors.Windows.Reading;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Gpus;
using Thermi.Windows.Tests.Processes;
using Thermi.Windows.Tests.Sensors.Gpus;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// Spec 011: the GPUs read in a process of their own (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md). The
/// host is this assembly above normal, unelevated on a desktop of its own, running <c>thermi-sensors</c>' own modes on
/// the recording's devices, and its GPUs' processes are this assembly again, started by the real starter, writing the
/// recording's GPUs only as the test signals them (<see cref="GpuRig"/>).
/// </summary>
public sealed class GpuProcessWindowsTests
{
    private static readonly TimeSpan Patience = GpuRig.Patience;

    private static long Now => TimeProvider.System.GetTimestamp();

    // A child killed, one that faults, one silent after a line, one that never writes, and one whose slow reads name many
    // devices, on one host: each death is logged with its exit code and rests the GPUs, the CPU and the fans never stop.
    [Fact]
    public async Task AGpuChildThatDiesBlanksOnlyTheGpus()
    {
        // The faulting child is told its first line only once the killed one's GPUs aged out, about 3 s after it started: its
        // first-line window leaves room for a loaded runner, where the host's ticks come late.
        await using var rig = new GpuRig("console", "rest=1;firstLine=15;quiet=10");
        await rig.ListenAsync();

        using var killed = await rig.NextChildAsync();
        killed.Tell("line");
        await rig.SnapshotAsync(GpuRig.HasGpus, what: "with the GPUs");
        End(killed.Id);
        await rig.SaidAsync(said => said.Contains($"process {killed.Id} ended with exit code", StringComparison.Ordinal), "the killed child's end");
        await rig.SnapshotAsync(GpuRig.HasNoGpus, Now, "with the GPUs aged out");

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
        slow.Tell("slow");
        await rig.SnapshotAsync(GpuRig.HasGpus, Now, "with the slow child's GPUs");
        slow.Tell("slow");
        await rig.SnapshotAsync(GpuRig.HasGpus, Now, "after the second slow line");

        var said = rig.Log.Where(line => line.StartsWith("Reading ", StringComparison.Ordinal)).ToList();
        Assert.Equal(10, said.Count);
        Assert.All(said, line => Assert.Contains($"Reading {SignalledGpus.Gpu} failed after 0.7 s ({new string('x', 200)}).", line, StringComparison.Ordinal));
        Assert.All(rig.Snapshots, each => Assert.True(GpuRig.HasOwn(each.Snapshot)));
        // The first read waits for its child's first line (R10) after its devices' stamp, so its gap may hold that wait too.
        var reads = rig.Snapshots.Select(each => GpuTestModes.ReadAt(each.Snapshot)).ToList();
        var gaps = reads.Zip(reads.Skip(1), TimeProvider.System.GetElapsedTime).ToList();
        Assert.True(gaps[0] < new GpuPeriods().FirstWait + TimeSpan.FromSeconds(2.5), $"The host's first read took {gaps[0].TotalSeconds:0.0} s.");
        Assert.All(gaps.Skip(1), gap => Assert.True(
            gap < TimeSpan.FromSeconds(2.5), $"The host read its own devices {gap.TotalSeconds:0.0} s after the last."));
    }

    // A child that asks, whose successor writes its first line only after a value of the old one would have aged out; the
    // rescan; a successor that dies before its first line; the child read dying while a successor starts; and a replaced
    // child deaf to its closed pipe: the GPUs blank only while no child is read.
    [Fact]
    public async Task TheHostReplacesAGpuChildWithoutABlank()
    {
        await using var rig = new GpuRig("console", "rest=1;rescan=15");
        using var feeding = new CancellationTokenSource();
        var fed = new List<GpuTestChild>();
        var feeder = FeedAsync(fed, feeding.Token);
        await rig.ListenAsync();

        using var first = await rig.NextChildAsync();
        Feed(fed, first);
        await rig.SnapshotAsync(GpuRig.HasGpus, what: "with the first child's GPUs");
        first.Tell("ask");
        using var second = await rig.NextChildAsync();
        await Task.Delay(LatestSnapshot.MaxAge + TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken);
        Feed(fed, second);
        Assert.True(Exits(first.Id, TimeSpan.FromSeconds(10)), "The replaced child did not exit once its pipe closed.");

        using var third = await rig.NextChildAsync();
        End(third.Id);
        await rig.SaidAsync(said => said.Contains($"process {third.Id} ended", StringComparison.Ordinal), "the successor's death");
        using var fourth = await rig.NextChildAsync();
        var blankFrom = Now;
        Unfeed(fed, second);
        End(second.Id);
        await rig.SnapshotAsync(GpuRig.HasNoGpus, Now, "with the GPUs aged out");
        Feed(fed, fourth);
        await rig.SnapshotAsync(GpuRig.HasGpus, Now, "with the fourth child's GPUs");
        var blankTo = Now;

        fourth.Tell("ask");
        using var fifth = await rig.NextChildAsync();
        Unfeed(fed, fourth);
        fourth.Tell("deaf");
        Feed(fed, fifth);
        var replaced = Now;
        Assert.True(Exits(fourth.Id, TimeSpan.FromSeconds(10)), "The deaf child was not ended.");
        var gone = TimeProvider.System.GetElapsedTime(replaced);
        await rig.SnapshotAsync(GpuRig.HasGpus, Now, "after the deaf child's end");

        Unfeed(fed, fifth);
        fifth.Tell("deaf");
        rig.Host.Kill();
        var orphaned = Exits(fifth.Id, TimeSpan.FromSeconds(10));
        await feeding.CancelAsync();
        await feeder;

        var read = rig.Snapshots.First(each => GpuRig.HasGpus(each.Snapshot)).At;
        Assert.All(
            rig.Snapshots.Where(each => each.At > read && (each.At < blankFrom || each.At > blankTo)),
            each => Assert.True(GpuRig.HasGpus(each.Snapshot), "A second went out without the GPUs while a child was read."));
        Assert.True(gone < TimeSpan.FromSeconds(10), $"The deaf child lived {gone.TotalSeconds:0.0} s after its successor was fed.");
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
            "ended" => "firstWait=20;linger=2",
            _ => "firstWait=20",
        };
        await using var rig = new GpuRig(kind == "user" ? "user" : "console", periods);
        await rig.ListenAsync();
        using var child = await rig.NextChildAsync();
        switch (kind)
        {
            case "in time":
                child.Tell("line");
                Assert.True(GpuRig.HasGpus(await rig.SnapshotAsync(_ => true, what: "at all")));
                break;
            case "late":
                Assert.False(GpuRig.HasGpus(await rig.SnapshotAsync(_ => true, what: "at all")));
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
                await rig.SnapshotAsync(_ => true, listened, "once listened again");
                Assert.True(TimeProvider.System.GetElapsedTime(listened) < TimeSpan.FromSeconds(10), "A read during a rest waited for a child.");
                await Task.Delay(TimeSpan.FromSeconds(3), TimeProvider.System, TestContext.Current.CancellationToken);
                Assert.False(rig.ChildJoined, "A child started during a rest.");
                break;
            case "ended":
                child.Tell("line");
                await rig.SnapshotAsync(GpuRig.HasGpus, what: "with the GPUs");
                await rig.LeaveAsync();
                Assert.True(Exits(child.Id, Patience), "The child outlived the host's last read.");
                await rig.ListenAsync();
                using (var next = await rig.NextChildAsync())
                {
                    next.Tell("line");
                    Assert.True(GpuRig.HasGpus(await rig.SnapshotAsync(_ => true, Now, "once listened again")));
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
                    Assert.False(rig.ChildJoined, "A second ask within ten rests was answered at once.");
                }

                break;
            default:
                child.Tell("line");
                await rig.SnapshotAsync(GpuRig.HasGpus, what: "with the GPUs");
                await rig.LeaveAsync();
                Assert.True(rig.Host.WaitForExit(Patience), "The user's host outlived its last client.");
                Assert.True(Exits(child.Id, TimeSpan.FromSeconds(5)), "The child outlived the user's host.");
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

        await using (var rig = new GpuRig($"driver {shipped}", folder: folder))
        {
            var said = await rig.SaidAsync(line => line.StartsWith("child ", StringComparison.Ordinal), "the child's id");
            var id = int.Parse(said["child ".Length..], CultureInfo.InvariantCulture);
            await rig.SaidAsync(said => rig.Log.Count(line => line.StartsWith('{')) >= 3, "three lines");
            using var child = Process.GetProcessById(id);
            Assert.Equal(ProcessPriorityClass.AboveNormal, child.PriorityClass);
            Assert.Empty(planted.Intersect(Modules(child), StringComparer.OrdinalIgnoreCase));
            var lines = rig.Log.Where(line => line.StartsWith('{')).Select(line => GpuLines.Read(System.Text.Encoding.UTF8.GetBytes(line))).ToList();
            Assert.All(lines, line => Assert.True(line is not null && line.Read.Values.All(at => at <= Now)));
            await rig.Host.Input.WriteLineAsync("close");
            Assert.Equal("exit 0", await rig.SaidAsync(said => said.StartsWith("exit ", StringComparison.Ordinal), "the child's exit"));
        }

        await using (var rig = new GpuRig($"driver {GpuTestModes.Exe}", folder: folder))
        {
            using var child = await rig.NextChildAsync();
            child.Tell("report");
            var report = GpuLines.Read(System.Text.Encoding.UTF8.GetBytes(await rig.SaidAsync(said => said.StartsWith('{'), "the report")))!;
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
        using var gpus = new RecordedGpus(clock);
        var hung = new List<int>();
        var second = 0;
        using var reads = new GpuReads(clock, gpus, DeviceUpdates.Patience, () => hung.Add(second));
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

    // Whether the host told the child's death: an exit, or a silence it ended.
    private static bool Died(string said, int id) =>
        said.Contains($"process {id} ended", StringComparison.Ordinal) || said.Contains($"process {id} wrote no", StringComparison.Ordinal);

    private static void End(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            process.Kill();
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }

    private static bool Exits(int id, TimeSpan within)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.WaitForExit(within);
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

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

    // Lines a second to every child fed, as a child's own GPUs would come, until the test is done.
    private static async Task FeedAsync(List<GpuTestChild> fed, CancellationToken stop)
    {
        // As fast as a child takes signals, a line a second: each line is stamped as the child writes it.
        using var tick = new PeriodicTimer(TimeSpan.FromSeconds(1), TimeProvider.System);
        try
        {
            while (await tick.WaitForNextTickAsync(stop))
            {
                lock (fed)
                {
                    fed.ForEach(child => child.Tell("line"));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The test is done.
        }
    }

    private static void Feed(List<GpuTestChild> fed, GpuTestChild child)
    {
        lock (fed)
        {
            fed.Add(child);
        }
    }

    private static void Unfeed(List<GpuTestChild> fed, GpuTestChild child)
    {
        lock (fed)
        {
            fed.Remove(child);
        }
    }
}
