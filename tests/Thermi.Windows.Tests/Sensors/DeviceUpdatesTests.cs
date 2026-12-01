extern alias sensors;

using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Pipe;
using sensors::Thermi.Sensors.Windows.Reading;

namespace Thermi.Windows.Tests.Sensors;

/// <summary>The service's reads of its devices, one of which stalls, as a board whose bus another program holds.</summary>
public sealed class DeviceUpdatesTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // QA round 4: with a fan controller holding the board's bus under load, the whole snapshot waited for it, 3 to 5.5 s
    // at a time. A device whose update blocks for 5 s holds back none of the others: each second they are read, its last
    // values go out for 3 s from when its update came due, then as missing; it is not started again while it runs, and
    // once it returns it is said to be slow and read again.
    [Fact]
    public async Task ADeviceThatBlocksHoldsBackNoneOfTheOthers()
    {
        var clock = new FakeTimeProvider();
        var blocked = new TaskCompletionSource();
        var (started, said) = (0, new List<(string Name, TimeSpan Took)>());
        var updates = new DeviceUpdates(clock, (name, took, _) => said.Add((name, took)), () => Assert.Fail("No update should hang."), DeviceUpdates.Patience);
        DeviceUpdate[] devices =
        [
            new("/cpu", "CPU", () => Task.CompletedTask, Due: true),
            new("/board", "Board", () => ++started == 1 ? Task.CompletedTask : blocked.Task, Due: true),
            new("/gpu", "GPU", () => Task.CompletedTask, Due: true),
        ];

        var seconds = new List<string>();
        for (var second = 0; second < 7; second++)
        {
            var pass = updates.UpdateAsync(devices, TestContext.Current.CancellationToken);
            // A pass waits for the board on the fake clock; the real one only bounds the test.
            clock.Advance(pass.IsCompleted ? TimeSpan.Zero : DeviceUpdates.Patience);
            var read = await pass.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);
            seconds.Add(string.Join(' ', devices.Select(device => read[device.Id])));
            clock.Advance(TimeSpan.FromSeconds(second == 5 ? 0.5 : 1));
            if (second == 5)
            {
                blocked.SetResult();
                clock.Advance(TimeSpan.FromSeconds(0.5));
            }
        }

        Assert.Equal(
            [
                "Updated Updated Updated",
                "Updated Held Updated",
                "Updated Held Updated",
                "Updated Held Updated",
                "Updated Missing Updated",
                "Updated Missing Updated",
                "Updated Updated Updated",
            ],
            seconds);
        Assert.Equal(3, started);
        Assert.Equal("Board", Assert.Single(said).Name);
        Assert.InRange(said[0].Took, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(6));
    }

    // QA round 5: under Find it's load the CPU's update took 1.1 s, and its items went blank for a second at a time, 5 s
    // apart, long before 3 s: a busy driver answers late, or not at all, and an update that failed left the device out of
    // that second's snapshot. A device that stalls 1.5 s and then fails at once keeps its last values all along, as does
    // one that fails once, which is said with its failure; one that never read is left out, and never said. A drive, read
    // every 5 s, keeps its values between its reads; one whose read stalls and fails, and fails again 5 s later, keeps
    // them for 3 s from when that read came due, then sends them as missing, and its second failure, within a minute of
    // the first, is not said.
    [Fact]
    public async Task ADeviceThatStallsOrFailsKeepsItsLastValuesForThreeSeconds()
    {
        var clock = new FakeTimeProvider();
        var (board, gpu, broken, drive, said) = (0, 0, 0, 0, new List<string>());
        var updates = new DeviceUpdates(
            clock, (name, _, failed) => said.Add($"{name} {failed?.GetType().Name}"), () => Assert.Fail("No update should hang."), DeviceUpdates.Patience);
        DeviceUpdate[] devices =
        [
            new("/gpu", "GPU", () => ++gpu == 3 ? Task.FromException(new IOException("The driver reset.")) : Task.CompletedTask, Due: true),
            new("/board", "Board", () => ++board switch
            {
                2 => Task.Delay(TimeSpan.FromSeconds(1.5), clock),
                3 => Task.FromException(new IOException("The driver answered nothing.")),
                _ => Task.CompletedTask,
            }, Due: true),
            new("/broken", "Broken", () => ++broken > 0 ? Task.FromException(new IOException("No such device.")) : Task.CompletedTask, Due: true),
        ];
        var stalls = new DeviceUpdate("/drive", "Drive", () => ++drive == 1 ? Task.CompletedTask : StallsAndFails(clock), Due: false);

        var seconds = new List<string>();
        for (var second = 0; second < 11; second++)
        {
            DeviceUpdate[] read = [.. devices, stalls with { Due = second % 5 == 0 }];
            var pass = updates.UpdateAsync(read, TestContext.Current.CancellationToken);
            var waited = pass.IsCompleted ? TimeSpan.Zero : DeviceUpdates.Patience;
            clock.Advance(waited);
            var each = await pass.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);
            seconds.Add(string.Join(' ', read.Select(device => each[device.Id])));
            clock.Advance(TimeSpan.FromSeconds(1) - waited);
        }

        Assert.Equal(
            [
                "Updated Updated Failed Updated",
                "Updated Held Failed Held",
                "Held Held Failed Held",
                "Updated Held Failed Held",
                "Updated Updated Failed Held",
                "Updated Updated Failed Held",
                "Updated Updated Failed Held",
                "Updated Updated Failed Held",
                "Updated Updated Failed Held",
                "Updated Updated Failed Missing",
                "Updated Updated Failed Missing",
            ],
            seconds);
        Assert.Equal(["GPU IOException", "Board ", "Drive IOException"], said);

        static async Task StallsAndFails(TimeProvider clock)
        {
            await Task.Delay(TimeSpan.FromSeconds(0.7), clock);
            throw new IOException("The drive did not answer.");
        }
    }

    // On a PC whose GPU reset under a game, the service kept asking the resetting driver every second, and LibreHardwareMonitor
    // crashed it. A GPU whose update fails, or stalls past the patience and returns well, is not asked again until it is
    // woken, which its rest allows from when that update returned: its values go out for 3 s from when the update came due,
    // then as missing, and a GPU that woke is not asked until it is woken, here a second later. A device with no rest is
    // asked again the next second, and a GPU that never read never rests.
    [Fact]
    public async Task AGpuThatFailsOrStallsRestsAMinute()
    {
        var clock = new FakeTimeProvider();
        var (failing, stalling, cpu) = (0, 0, 0);
        var updates = new DeviceUpdates(clock, (_, _, _) => { }, () => Assert.Fail("No update should hang."), DeviceUpdates.Patience);
        var rest = TimeSpan.FromMinutes(1);
        DeviceUpdate[] devices =
        [
            new("/gpu-nvidia/0", "GPU", () => ++failing == 2 ? Task.FromException(new IOException("The driver reset.")) : Task.CompletedTask, Due: true)
            {
                Rest = rest,
            },
            new("/gpu-amd/0", "iGPU", () => ++stalling == 2 ? Task.Delay(TimeSpan.FromSeconds(0.7), clock) : Task.CompletedTask, Due: true) { Rest = rest },
            new("/cpu", "CPU", () => ++cpu == 2 ? Task.FromException(new IOException("The driver answered nothing.")) : Task.CompletedTask, Due: true),
            new("/gpu-intel/0", "Lost", () => Task.FromException(new IOException("No such GPU.")), Due: true) { Rest = rest },
        ];

        var (seconds, woken, woke) = (new List<(int From, int To, string Read)>(), new List<string>(), new HashSet<string>());
        for (var second = 0; second < 64; second++)
        {
            // As the source does once it opened the GPUs again, a pass after one woke.
            foreach (var device in devices.Where(device => updates.Woke(device.Id)))
            {
                if (!woke.Add(device.Id))
                {
                    updates.Wake(device.Id);
                    woken.Add($"{second} {device.Name}");
                }
            }

            Add(seconds, second, await PassAsync(updates, devices, devices, clock));
        }

        Assert.Equal(
            [
                (0, 0, "Updated Updated Updated Failed"),
                (1, 1, "Held Held Held Failed"),
                (2, 4, "Held Held Updated Failed"),
                (5, 61, "Missing Missing Updated Failed"),
                (62, 62, "Updated Missing Updated Failed"),
                (63, 63, "Updated Updated Updated Failed"),
            ],
            seconds);
        Assert.Equal((4, 3, 64), (failing, stalling, cpu));
        Assert.Equal(["62 GPU", "63 iGPU"], woken);
        Assert.False(updates.Rests("/gpu-intel/0"));
    }

    // A GPU back from its rest is read only through the GPUs opened again, an update of its own that holds back no other
    // device, and never while a GPU's update still runs, here the iGPU's for 1.7 s. While it runs, here 5 s, the GPUs are
    // not read, and their last values go out for 3 s, then as missing; one that failed rests again and is said, so the
    // next opening comes a minute later, and a GPU is read once one returned well.
    [Fact]
    public async Task TheGpusAreOpenedAgainBeforeAGpuBackFromItsRestIsRead()
    {
        var clock = new FakeTimeProvider();
        var (gpu, igpu, opened, said) = (0, 0, new List<int>(), new List<string>());
        var blocked = new TaskCompletionSource();
        var updates = new DeviceUpdates(clock, (_, _, _) => { }, () => Assert.Fail("No update should hang."), DeviceUpdates.Patience);
        var second = 0;
        var reopening = new GpuReopening(
            updates,
            () =>
            {
                opened.Add(second);
                return opened.Count == 1 ? blocked.Task : Task.CompletedTask;
            },
            (name, _, failed) => said.Add($"{name} {failed?.GetType().Name}"),
            clock,
            TimeSpan.FromMinutes(1));
        string[] gpus = ["/gpu-nvidia/0", "/gpu-intel/0"];
        DeviceUpdate[] devices =
        [
            new(gpus[0], "GPU", () => ++gpu == 2 ? Task.FromException(new IOException("The driver reset.")) : Task.CompletedTask, Due: true)
            {
                Rest = TimeSpan.FromMinutes(1),
            },
            new(gpus[1], "iGPU", () => ++igpu == 61 ? Task.Delay(TimeSpan.FromSeconds(1.7), clock) : Task.CompletedTask, Due: true)
            {
                Rest = TimeSpan.FromMinutes(1),
            },
            new("/cpu", "CPU", () => Task.CompletedTask, Due: true),
        ];

        var seconds = new List<(int From, int To, string Read)>();
        for (; second < 130; second++)
        {
            // The first opening, from second 63, fails 5 s later.
            if (second == 68)
            {
                blocked.SetException(new IOException("The driver is still resetting."));
            }

            var (reopen, wait) = reopening.Next(gpus);
            DeviceUpdate[] due = [.. reopen, .. devices.Select(device => device with { Due = !(wait && gpus.Contains(device.Id)) })];
            Add(seconds, second, await PassAsync(updates, due, devices, clock));
        }

        Assert.Equal(
            [
                (0, 0, "Updated Updated Updated"),
                (1, 4, "Held Updated Updated"),
                (5, 59, "Missing Updated Updated"),
                (60, 62, "Missing Held Updated"),
                (63, 122, "Missing Missing Updated"),
                (123, 127, "Missing Updated Updated"),
                (128, 128, "Missing Held Updated"),
                (129, 129, "Updated Updated Updated"),
            ],
            seconds);
        Assert.Equal([63, 122, 128], opened);
        Assert.Equal(3, gpu);
        Assert.Equal(["the GPUs again IOException"], said);
    }

    // A driver replaced under the running service, as an NVIDIA install does: the GPU's update returns well, with no value.
    // One that read values, then none three reads in a row, rests and is opened again; one that never read a value, as one
    // with no driver, is left as it is, and so is one whose values come back.
    [Fact]
    public async Task AGpuThatWentSilentIsOpenedAgainAfterItsRest()
    {
        var clock = new FakeTimeProvider();
        var updates = new DeviceUpdates(clock, (_, _, _) => { }, () => Assert.Fail("No update should hang."), DeviceUpdates.Patience);
        var (second, opened) = (0, new List<int>());
        var reopening = new GpuReopening(
            updates,
            () =>
            {
                opened.Add(second);
                return Task.CompletedTask;
            },
            (_, _, _) => { },
            clock,
            TimeSpan.FromMinutes(1));
        string[] gpus = ["/gpu-nvidia/0", "/gpu-intel/0", "/gpu-amd/0"];
        DeviceUpdate[] devices = [.. gpus.Select(gpu => new DeviceUpdate(gpu, gpu, () => Task.CompletedTask, Due: true) { Rest = TimeSpan.FromMinutes(1) })];
        for (; second < 100; second++)
        {
            var (reopen, wait) = reopening.Next(gpus);
            var reads = (await PassAsync(updates, [.. reopen, .. devices.Select(device => device with { Due = !wait })], devices, clock)).Split(' ');

            // The NVIDIA GPU's driver is replaced at 10 s, and the AMD one blinks once at 20 s.
            bool[] values = [second < 10 || opened.Count > 0, false, second != 20];
            for (var each = 0; each < gpus.Length; each++)
            {
                reopening.Read(gpus[each], Enum.Parse<DeviceRead>(reads[each]), values[each]);
            }
        }

        Assert.Equal(("73", false, false), (string.Join(" ", opened), updates.Rests(gpus[1]), updates.Rests(gpus[2])));
    }

    // A pass a second, as the service's: when a device stalls it waits the patience on the fake clock, the real one only
    // bounding the test.
    private static async Task<string> PassAsync(DeviceUpdates updates, IReadOnlyList<DeviceUpdate> due, IEnumerable<DeviceUpdate> shown, FakeTimeProvider clock)
    {
        var pass = updates.UpdateAsync(due, TestContext.Current.CancellationToken);
        var waited = pass.IsCompleted ? TimeSpan.Zero : DeviceUpdates.Patience;
        clock.Advance(waited);
        var each = await pass.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(1) - waited);
        return string.Join(' ', shown.Select(device => each[device.Id]));
    }

    // Seconds in a row that read the same are one run.
    private static void Add(List<(int From, int To, string Read)> seconds, int second, string read)
    {
        if (seconds is [.., var last] && last.Read == read)
        {
            seconds[^1] = last with { To = second };
        }
        else
        {
            seconds.Add((second, second, read));
        }
    }

    // The library's update blocks the thread it runs on, as one waiting on a bus does: the next devices' run on another
    // thread while it waits, and none on the pool's, which a stall as long as the read limit would starve.
    [Fact]
    public async Task AStalledUpdateHoldsOnlyAThreadOfItsOwn()
    {
        using var threads = new UpdateThreads();
        using var release = new ManualResetEventSlim();
        var pooled = new ConcurrentQueue<bool>();
        var token = TestContext.Current.CancellationToken;

        var stalled = threads.Run(() =>
        {
            pooled.Enqueue(Thread.CurrentThread.IsThreadPoolThread);
            release.Wait(token);
        });
        await threads.Run(() => pooled.Enqueue(Thread.CurrentThread.IsThreadPoolThread)).WaitAsync(Patience, TimeProvider.System, token);
        await threads.Run(() => pooled.Enqueue(Thread.CurrentThread.IsThreadPoolThread)).WaitAsync(Patience, TimeProvider.System, token);
        release.Set();
        await stalled.WaitAsync(Patience, TimeProvider.System, token);

        Assert.Equal([false, false, false], pooled);
    }

    // A stop that comes while an update still runs leaves it running, and the library open under it, as closing or
    // scanning it again would pull the device from under the update; one still running past the read limit ends the process.
    [Fact]
    public async Task AnUpdateStillRunningKeepsTheLibraryOpenAndPastTheReadLimitEndsTheProcess()
    {
        var clock = new FakeTimeProvider();
        using var blocked = new CancellationTokenSource();
        var hung = 0;
        var updates = new DeviceUpdates(clock, (_, _, _) => { }, () => hung++, DeviceUpdates.Patience);
        DeviceUpdate[] devices =
        [
            new("/board", "Board", () => Task.Delay(Timeout.InfiniteTimeSpan, clock, blocked.Token), Due: true),
            new("/gpu", "GPU", () => Task.CompletedTask, Due: true),
        ];
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(0.1), clock);

        var stopped = Assert.ThrowsAnyAsync<OperationCanceledException>(() => updates.UpdateAsync(devices, stop.Token));
        clock.Advance(TimeSpan.FromSeconds(0.1));
        await stopped;
        var busy = updates.Busy;
        clock.Advance(SensorPipeServer.ReadLimit - TimeSpan.FromSeconds(0.1));
        await Read();
        var atTheLimit = hung;
        clock.Advance(TimeSpan.FromSeconds(1));
        await Read();
        var past = hung;
        await blocked.CancelAsync();
        await Read();

        Assert.Equal((true, 0, 1, false), (busy, atTheLimit, past, updates.Busy));

        // A pass that waits on the fake clock would wait for ever; the real one only bounds the test.
        Task Read()
        {
            var token = TestContext.Current.CancellationToken;
            return updates.UpdateAsync(devices, token).WaitAsync(Patience, TimeProvider.System, token);
        }
    }
}
