extern alias sensors;

using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Children;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Windows.Tests.Processes;
using Thermi.Windows.Tests.Sensors;
using Thermi.Windows.Tests.Sensors.Children;
using CreationFlags = sensors::Windows.Win32.System.Threading.PROCESS_CREATION_FLAGS;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// Spec 013: the CPU read in a process of its own (docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md). The host is
/// this assembly above normal, unelevated on a desktop of its own, running <c>thermi-sensors</c>' own modes on the Intel
/// desktop's recorded board, memory and drives, and its CPU's and GPUs' processes are this assembly again, started by the
/// real starter, writing the recording's CPU and GPUs only as the test signals them (<see cref="ChildRig"/>).
/// </summary>
public sealed class CpuProcessWindowsTests
{
    private const string Cpu = "12th Gen Intel Core i9-12900K";

    private static readonly TimeSpan Patience = ChildRig.Patience;

    private static long Now => TimeProvider.System.GetTimestamp();

    // A CPU's child hushed for less than its silence and held for longer, one killed, and one whose lines tell failed reads,
    // a refused MMCSS class and a line past its cap, beside a GPUs' child writing throughout: only the CPU ever blanks.
    [Fact]
    public async Task ACpuChildThatStallsBlanksOnlyTheCpu()
    {
        await using var rig = new ChildRig("console", "cpu.firstLine=15;cpu.quiet=10;cpu.rest=1", children: "cpu gpus", recording: TestRecordings.IntelAdmin);
        await rig.ListenAsync();
        using var gpus = await rig.NextChildAsync("gpus");
        using var starved = await rig.NextChildAsync("cpu");
        gpus.Tell("free");
        starved.Tell("free");
        await rig.SnapshotAsync(each => ChildRig.HasCpu(each) && ChildRig.HasGpus(each), what: "with the CPU and the GPUs");

        var hushed = Now;
        starved.Tell("hush 6");
        await rig.SnapshotAsync(ChildRig.HasNoCpu, hushed, "with the CPU aged out");

        await rig.SnapshotAsync(ChildRig.HasCpu, Now, "with the CPU read again");
        Assert.DoesNotContain(
            rig.Log, said => said.Contains($"process {starved.Id} ", StringComparison.Ordinal) && !said.Contains("started", StringComparison.Ordinal));
        using (ChildProcesses.Held(starved.Id))
        {
            await rig.SaidAsync(
                said => said.Contains(
                    $"The CPU's process {starved.Id} wrote no fresh read for 10 s, so it was ended with exit code 0x54480001", StringComparison.Ordinal),
                "the starved child's end");
        }

        using var killed = await rig.NextChildAsync("cpu");
        killed.Tell("free");
        await rig.SnapshotAsync(ChildRig.HasCpu, Now, "with the next child's CPU");
        ChildProcesses.End(killed.Id);
        await rig.SaidAsync(
            said => said.Contains($"The CPU's process {killed.Id} ended with exit code 0xFFFFFFFF", StringComparison.Ordinal), "the killed child's end");

        using var telling = await rig.NextChildAsync("cpu");
        telling.Tell("refused", "refused", "long", "long", "failed", "free");
        // The failed read comes last, so once it is said every line before it was heard.
        await rig.SaidAsync(said => said.Contains($"Reading {Cpu} failed after 0.2 s", StringComparison.Ordinal), "the CPU's failed read");
        await rig.SnapshotAsync(ChildRig.HasCpu, Now, "with the telling child's CPU");

        Assert.Single(rig.Log, said => said.Contains("could not join MMCSS", StringComparison.Ordinal));
        Assert.Single(rig.Log, said => said.Contains("wrote a line longer than 256 KB", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Log, said => said.Contains("Reading NVIDIA GeForce RTX 5050", StringComparison.Ordinal));
        var read = rig.Snapshots.First(each => ChildRig.HasGpus(each.Snapshot)).At;
        var missed = rig.Snapshots.Where(each => each.At >= read && !(ChildRig.HasBoard(each.Snapshot) && ChildRig.HasGpus(each.Snapshot)))
            .Select(each => $"{TimeProvider.System.GetElapsedTime(read, each.At).TotalSeconds:0.0} s: "
                + (ChildRig.HasBoard(each.Snapshot) ? "" : "no board ") + (ChildRig.HasGpus(each.Snapshot) ? "" : "no GPUs"));
        Assert.True(!missed.Any(), "Seconds went out without the board's, the memory's or the GPUs' values: " + string.Join("; ", missed));
        var reads = rig.Snapshots.Select(each => ChildTestModes.ReadAt(each.Snapshot)).ToList();
        Assert.All(reads.Zip(reads.Skip(1), TimeProvider.System.GetElapsedTime).Skip(1), gap => Assert.True(
            gap < TimeSpan.FromSeconds(2.5), $"The host read its own devices {gap.TotalSeconds:0.0} s after the last."));
        Assert.False(rig.Host.WaitForExit(TimeSpan.Zero), "The host ended.");
    }

    // The shipped thermi-sensors --cpu on this PC's own CPU, started by the host's starter and unelevated: its lines.
    [Fact]
    public async Task ACpuChildStartsAsItsHostSays()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "thermi-sensors.exe");
        await using var rig = new ChildRig($"driver cpu {shipped}");
        await rig.SaidAsync(said => rig.Log.Count(line => line.StartsWith('{')) >= 3, "three lines");

        var lines = rig.Log.Where(line => line.StartsWith('{')).Select(line => ChildLines.Read(Encoding.UTF8.GetBytes(line))).ToList();
        Assert.All(lines, line => Assert.True(
            line is { Successor: false, Joined: not null, Sensors.Count: > 0 } && line.Sensors.All(ChildTestModes.IsCpu)
                && line.Read.Count > 0 && line.Read.Values.All(at => at <= Now),
            $"A line of the CPU's child was {(line is null ? "no line" : ChildTestModes.LineText(line))}."));
        await rig.Host.Input.WriteLineAsync("close");
        Assert.Equal("exit 0", await rig.SaidAsync(said => said.StartsWith("exit ", StringComparison.Ordinal), "the child's exit"));
    }

    // A host's first read: both children's first lines in time, the CPU's late, neither child's on the fake clock; the
    // GPUs' child replaced, the CPU's child asking too; and the user's host ending, whose log, unlike a console's, keeps
    // each child's start.
    [Theory] // Rows: each a way a first read meets the CPU's child, its never being replaced, and its end with the host
    [InlineData("in time")]
    [InlineData("late")]
    [InlineData("at once")]
    [InlineData("replaced")]
    [InlineData("user")]
    public async Task TheCpuChildLivesWhileTheHostReads(string kind)
    {
        if (kind == "at once")
        {
            await BothWaitAtOnce();
            return;
        }

        var periods = kind switch
        {
            "late" => "firstWait=20;cpu.firstWait=1",
            "replaced" => "firstWait=20;cpu.firstWait=20;rescan=5",
            _ => "firstWait=20;cpu.firstWait=20",
        };
        await using var rig = new ChildRig(
            kind == "user" ? "user" : "console", periods, children: "cpu gpus", recording: TestRecordings.IntelAdmin,
            first: kind == "in time" ? "gpus:free cpu:line" : "gpus:free");
        await rig.ListenAsync();
        using var gpus = await rig.NextChildAsync("gpus");
        using var cpu = await rig.NextChildAsync("cpu");
        switch (kind)
        {
            case "in time":
                await rig.SnapshotAsync(_ => true, what: "at all");
                var first = rig.Snapshots[0].Snapshot;
                Assert.True(ChildRig.HasCpu(first) && ChildRig.HasGpus(first), "The first snapshot left out a child's devices.");
                break;
            case "late":
                var early = await rig.SnapshotAsync(_ => true, what: "at all");
                Assert.DoesNotContain(early.Sensors, ChildTestModes.IsCpu);
                cpu.Tell("line");
                await rig.SaidAsync(said => said.Contains($"The CPU's process {cpu.Id} wrote its first line", StringComparison.Ordinal), "the late first line");
                break;
            case "replaced":
                cpu.Tell("line");
                cpu.Tell("ask");
                gpus.Tell("ask");
                using (var next = await rig.NextChildAsync("gpus"))
                {
                    using var after = await rig.NextChildAsync("gpus");
                }

                Assert.False(rig.ChildJoined("cpu"), "The CPU's child was replaced.");
                Assert.False(ChildProcesses.Exits(cpu.Id, TimeSpan.Zero), "The CPU's child ended.");
                break;
            default:
                cpu.Tell("line");
                await rig.SnapshotAsync(ChildRig.HasCpu, what: "with the CPU");
                await rig.LeaveAsync();
                Assert.True(rig.Host.WaitForExit(Patience), "The user's host outlived its last client.");
                Assert.True(ChildProcesses.Exits(cpu.Id, TimeSpan.FromSeconds(5)), "The CPU's child outlived the user's host.");
                Assert.Contains(rig.Log, said => said.Contains($"The CPU's process {cpu.Id} started.", StringComparison.Ordinal));
                Assert.Contains(rig.Log, said => said.Contains($"The GPUs' process {gpus.Id} started.", StringComparison.Ordinal));
                break;
        }
    }

    // The CPU's child's reads on the fake clock, its CPU's update failing at its 2nd, stalling 2.5 s at its 4th and for
    // good from its 10th: each second's count of updates, and when the child ended itself, with what code.
    [Fact]
    public async Task ACpuChildEndsPastTheReadLimit()
    {
        var clock = new FakeTimeProvider();
        using var cpu = new RecordedChild(TestRecordings.IntelAdmin, ChildTestModes.IsCpu, (_, count) => count switch
        {
            2 => Task.FromException(new IOException("The read failed.")),
            4 => Task.Delay(TimeSpan.FromSeconds(2.5), clock),
            >= 10 => Task.Delay(Timeout.InfiniteTimeSpan, clock),
            _ => Task.CompletedTask,
        });
        var ended = new List<(int Second, int Code)>();
        var second = 0;
        using var reads = ChildReads.Cpu(clock, cpu, code => ended.Add((second, code)));
        var counts = new List<int>();
        var asked = false;
        for (; second < 75; second++)
        {
            var pass = reads.ReadAsync(TestContext.Current.CancellationToken);
            var waited = pass.IsCompleted ? TimeSpan.Zero : TimeSpan.FromMilliseconds(500);
            clock.Advance(waited);
            var line = await pass.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);
            clock.Advance(TimeSpan.FromSeconds(1) - waited);
            counts.Add(cpu.Updates("/intelcpu/0"));
            asked |= line.Successor;
        }

        Assert.Equal("1 2 3 4 4 4 5 6 7 8 9 10", string.Join(' ', counts.Take(12)));
        Assert.Equal([(11 + 61, ChildExits.Stuck)], ended);
        Assert.False(asked, "The CPU's child asked for a successor.");
    }

    // The host's class, below real-time and real-time itself: the class its children start in.
    [Theory] // Rows: each side of the real-time class
    [InlineData(ProcessPriorityClass.AboveNormal, ProcessPriorityClass.AboveNormal)]
    [InlineData(ProcessPriorityClass.RealTime, ProcessPriorityClass.High)]
    public void AChildNeverRunsInTheRealTimeClass(ProcessPriorityClass host, ProcessPriorityClass child) =>
        Assert.Equal((CreationFlags)(uint)child, ChildProcess.ClassOf((CreationFlags)(uint)host));

    // The host on the fake clock: four CPU's children that each write a fresh line as they start, then fall silent and
    // exit once ended; one that stays in a call once ended, and faults 400 s later; one that ends itself past its read
    // limit; then one left unread, retired, that stays in a call as the fifth did, while a read comes again. When each
    // child starts, and what the host said while the fifth was still there.
    [Fact]
    public void AnEndedCpuChildExitsBeforeTheNextStarts()
    {
        var clock = new FakeTimeProvider();
        var second = 0;
        var said = new List<(int Second, string Said)>();
        var children = new List<(int Second, FakeChild Child, Action<IChild, ChildLine> Line)>();
        string[] kinds = ["obeys", "obeys", "obeys", "obeys", "held", "stuck", "held", "obeys"];
        IChild Start(Action<IChild, ChildLine> line, Action<IChild> dropped)
        {
            var child = new FakeChild(children.Count + 1, kinds[Math.Min(children.Count, kinds.Length - 1)], clock);
            children.Add((second, child, line));
            return child;
        }

        using var host = new ChildHost(clock, ChildCommand.Cpu, Start, new ChildLogs(_ => { }, text => said.Add((second, text)), (_, _, _) => { }));
        _ = host.BeginAsync();
        for (var written = 0; second < 3000; second++, clock.Advance(TimeSpan.FromSeconds(1)))
        {
            for (; written < children.Count; written++)
            {
                children[written].Line(children[written].Child, Fresh(clock));
            }

            if (children.Count == 7 && second == children[6].Second + 1)
            {
                host.End();
            }
            else if (children.Count == 7 && second == children[6].Second + 80)
            {
                _ = host.BeginAsync();
            }
        }

        Assert.Equal("0 131 322 633 944 2015 2316 2782", string.Join(' ', children.Select(child => child.Second)));
        Assert.Equal(
            [(1075, "still there"), (1415, "ended with exit code 0xC0000005")],
            said.Where(each => each.Second > 1015 && each.Second < 2015)
                .Select(each => (each.Second, each.Said.Contains("still there", StringComparison.Ordinal)
                ? "still there"
                : each.Said[each.Said.IndexOf("ended with", StringComparison.Ordinal)..each.Said.IndexOf('.', StringComparison.Ordinal)])));
    }

    // The host on the fake clock: its child retired with the last read, which exits a second after its pipe closed, as a
    // read begins again: that first read waits for the next child's first line, not for none and not for its own wait.
    [Fact]
    public async Task AFirstReadWaitsForTheChildAfterOneExiting()
    {
        var clock = new FakeTimeProvider();
        var children = new List<(FakeChild Child, Action<IChild, ChildLine> Line)>();
        IChild Start(Action<IChild, ChildLine> line, Action<IChild> dropped)
        {
            var child = new FakeChild(children.Count + 1, "exiting", clock);
            children.Add((child, line));
            return child;
        }

        using var host = new ChildHost(clock, ChildCommand.Cpu, Start, new ChildLogs(_ => { }, _ => { }, (_, _, _) => { }));
        _ = host.BeginAsync();
        children[0].Line(children[0].Child, Fresh(clock));
        host.End();
        for (var second = 0; second < 300 && !children[0].Child.Closed; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var read = host.BeginAsync();
        Assert.False(read.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));
        children[^1].Line(children[^1].Child, Fresh(clock));
        await read.WaitAsync(Patience, TestContext.Current.CancellationToken);
        Assert.Equal(2, children.Count);
    }

    // The host's own library, unelevated, and a dump of this PC: only the dump lists the CPU, and the host pinned nothing.
    [Fact]
    public async Task TheHostOpensNoCpuOfItsOwn()
    {
        string said;
        await using (var rig = new ChildRig("library"))
        {
            var joined = await rig.SaidAsync(line => line.StartsWith("joined ", StringComparison.Ordinal), "what it read");
            said = string.Join('\n', [.. rig.Log, joined]);
        }

        var folder = Path.Combine(AppContext.BaseDirectory, "dumps", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "dump.json");
        var exe = Path.Combine(AppContext.BaseDirectory, "thermi-sensors.exe");
        using (var dump = DesktopProcess.Start(exe, ["--dump", file], unelevated: true, folder: folder))
        {
            Assert.True(dump.WaitForExit(Patience) && dump.ExitCode == 0, "The dump did not end well.");
        }

        Assert.DoesNotContain("Cpu", said.Split('\n').Single(line => line.StartsWith("types ", StringComparison.Ordinal))["types ".Length..].Split(','));
        Assert.Contains("joined none", said.Split('\n'));
        Assert.Contains(SnapshotJson.Read(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken))!.Sensors, ChildTestModes.IsCpu);
    }

    // The CPU's child dies; a read after the host's last, while its rest holds the next back, waits for none, and none starts.
    // Two children that write nothing, on the fake clock: the first read is done once one first wait has passed, as a read
    // that waited for each in turn would still wait for the second.
    private static async Task BothWaitAtOnce()
    {
        var clock = new FakeTimeProvider();
        var logs = new ChildLogs(_ => { }, _ => { }, (_, _, _) => { });
        IChild Silent(Action<IChild, ChildLine> line, Action<IChild> dropped)
        {
            return new FakeChild(1, "obeys", clock);
        }

        using var own = new NoSensors();
        using var cpu = new ChildHost(clock, ChildCommand.Cpu, Silent, logs);
        using var gpus = new ChildHost(clock, ChildCommand.Gpus, Silent, logs);
        using var source = new HostSensorSource(own, cpu, gpus);
        var read = source.ReadAsync(TestContext.Current.CancellationToken);
        clock.Advance(ChildPeriods.Of(ChildKind.Cpu).FirstWait);
        await read.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    private static ChildLine Fresh(FakeTimeProvider clock) =>
        new([new RawSensor("/intelcpu/0/temperature/0", "Cpu", Cpu, "Temperature", "Core", 50)])
        {
            Read = new Dictionary<string, long>(StringComparer.Ordinal) { ["/intelcpu/0"] = clock.GetTimestamp() },
        };

    // Exits as it is ended; as one held in a driver's call, only 400 s after, with a fault; stuck, on its own past its
    // read limit, as the CPU's child ends itself; or, exiting, a second after its pipe closed, at its next line.
    private sealed class FakeChild(int id, string kind, FakeTimeProvider clock) : IChild
    {
        private readonly long _started = clock.GetTimestamp();
        private long? _ended;
        private long? _closed;

        public int Id { get; } = id;

        public bool Closed => _closed is not null;

        public int? Exit => kind switch
        {
            "stuck" when clock.GetElapsedTime(_started) >= TimeSpan.FromSeconds(61) => ChildExits.Stuck,
            "exiting" when _closed is { } closed && clock.GetElapsedTime(closed) >= TimeSpan.FromSeconds(1) => ChildExits.Ended,
            _ when _ended is null => null,
            "held" => clock.GetElapsedTime(_ended.Value) >= TimeSpan.FromSeconds(400) ? unchecked((int)0xC0000005) : null,
            _ => ChildExits.Ended,
        };

        public void Close() => _closed ??= clock.GetTimestamp();

        public void Kill() => _ended ??= clock.GetTimestamp();

        public void Dispose()
        {
        }
    }
}
