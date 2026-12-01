extern alias sensors;

using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using sensors::Thermi.Sensors.Windows.Pipe;
using sensors::Thermi.Sensors.Windows.Reading;
using Windows.Win32;
using Thermi.Windows.Overlay;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Sensors;

/// <summary>The test that spins every core, alone, after the others: any test beside it would only measure the load.</summary>
[CollectionDefinition(nameof(FullLoadTests), DisableParallelization = true)]
public sealed class AloneUnderLoad;

/// <summary>thermi's whole point is to keep reading while the PC cooks, on the real clock, since a load is real time.</summary>
[Collection(nameof(FullLoadTests))]
public sealed class FullLoadTests
{
    private static readonly TimeSpan Loaded = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // Night QA: "Find it" said the readings stopped as its load started. With every core spun by the finder's own load,
    // `thermi cpu-load`, the sensor pipe still gives a snapshot each second, and the load runs at idle priority. The pipe
    // here runs in the test process, which goes to the service's and the overlay's own above normal while it runs: at the
    // idle of scripts/check.ps1 anything busy on the PC above idle, another worktree's check included, would starve it.
    [Fact]
    public async Task UnderALoadOnEveryCoreTheReadingsKeepComing()
    {
        using var self = Process.GetCurrentProcess();
        var before = self.PriorityClass;
        self.PriorityClass = ProcessPriorityClass.AboveNormal;
        try
        {
            await ReadUnderLoadAsync();
        }
        finally
        {
            self.PriorityClass = before;
        }
    }

    // On a PC with a game's threads above the service's on all cores but one, the service sent nothing for 4 to 59 s at a
    // time. The library's CPU update pins its thread to each core in turn; on a core a busier thread holds, it runs only
    // when Windows lends it a turn every few seconds, and stopped in managed code it holds back the runtime's collections,
    // which wait for every thread, and so the whole service. An update that pins runs in the games' class meanwhile: beside one pinned
    // to a core that a high-priority load holds, a collection takes less than the patience, and the update ends.
    [Fact]
    public async Task AnUpdatePinnedToABusyCoreHoldsBackNoCollection()
    {
        using var self = Process.GetCurrentProcess();
        var before = self.PriorityClass;
        self.PriorityClass = ProcessPriorityClass.AboveNormal;
        try
        {
            await CollectBesideAPinnedUpdateAsync();
        }
        finally
        {
            self.PriorityClass = before;
        }
    }

    private static async Task CollectBesideAPinnedUpdateAsync()
    {
        var clock = TimeProvider.System;
        var token = TestContext.Current.CancellationToken;
        var core = (nint)1 << (Environment.ProcessorCount - 1);
        using var load = DesktopProcess.Start(Path.Combine(AppContext.BaseDirectory, "thermi.exe"), ["cpu-load", $"{Loaded.TotalSeconds}"]);
        using var busy = Process.GetProcessById(load.Id);

        // The load lowers itself to idle as it starts: only then is it raised, onto the one core.
        while (busy.PriorityClass != ProcessPriorityClass.Idle)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), clock, token);
            busy.Refresh();
        }

        busy.ProcessorAffinity = core;
        busy.PriorityClass = ProcessPriorityClass.High;
        using var threads = new UpdateThreads();
        var update = threads.Run(() => WorkOn(core, clock), pins: true);
        var (longest, from) = (TimeSpan.Zero, clock.GetTimestamp());
        while (!update.IsCompleted && clock.GetElapsedTime(from) < Loaded)
        {
            var collecting = clock.GetTimestamp();
#pragma warning disable S1215 // The runtime's own collection is what waited on the pinned thread.
            GC.Collect();
#pragma warning restore S1215
            longest = TimeSpan.FromTicks(Math.Max(longest.Ticks, clock.GetElapsedTime(collecting).Ticks));
            await Task.Delay(TimeSpan.FromMilliseconds(100), clock, token);
        }

        var ended = update.IsCompleted;
        load.Kill();
        await update.WaitAsync(Patience, clock, token);
        Assert.True(ended && longest < DeviceUpdates.Patience, $"The update ended: {ended}; the longest collection took {longest.TotalSeconds:F1} s.");
    }

    // As the library's CPU update: its thread pinned to a core, then work in managed code longer than a turn of Windows'.
    // Only the bits of work that ran at once count, so a thread kept waiting does not count the wait as work.
    private static void WorkOn(nint core, TimeProvider clock)
    {
        var id = (int)TestPInvoke.GetCurrentThreadId();
        using var self = Process.GetCurrentProcess();
        var thread = self.Threads.Cast<ProcessThread>().First(each => each.Id == id);
        thread.ProcessorAffinity = core;
        try
        {
            var worked = TimeSpan.Zero;
            while (worked < TimeSpan.FromMilliseconds(300))
            {
                var from = clock.GetTimestamp();
                Thread.SpinWait(1000);
                var took = clock.GetElapsedTime(from);
                worked += took < TimeSpan.FromMilliseconds(5) ? took : TimeSpan.Zero;
            }
        }
        finally
        {
            thread.ProcessorAffinity = self.ProcessorAffinity;
        }
    }

    private static async Task ReadUnderLoadAsync()
    {
        var clock = TimeProvider.System;
        var pipe = $"thermi-test-{Guid.NewGuid():N}";
        var recorded = TestRecordings.Read(TestRecordings.Admin);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var server = new SensorPipeServer(_ => Task.FromResult(recorded), clock, pipe) { Hung = () => Assert.Fail("No read should hang.") };
        var client = new SensorClient(clock, NullLogger.Instance, new FixedPipe(pipe, _ => true));
        var heard = new List<long>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Received += (_, _) =>
        {
            lock (heard)
            {
                heard.Add(clock.GetTimestamp());
            }

            first.TrySetResult();
        };
        var serving = server.RunAsync(stop.Token);
        var reading = client.RunAsync(stop.Token);
        await first.Task.WaitAsync(Patience, clock, TestContext.Current.CancellationToken);

        var (priority, busy, from) = await LoadAsync(clock);
        await stop.CancelAsync();
        await Task.WhenAll(serving, reading).WaitAsync(Patience, clock, CancellationToken.None);

        List<long> loaded;
        lock (heard)
        {
            loaded = [.. heard.Where(at => at >= from)];
        }

        var gaps = loaded.Zip(loaded.Skip(1), (one, next) => clock.GetElapsedTime(one, next).TotalSeconds).ToList();
        Assert.Equal(ProcessPriorityClass.Idle, priority);
        Assert.True(busy >= Environment.ProcessorCount * Loaded.TotalSeconds * 0.5, $"The load kept the cores busy for {busy:F1} s.");
        Assert.True(loaded.Count >= Loaded.TotalSeconds - 1 && gaps.Max() < 2, $"{loaded.Count} snapshots, gaps {string.Join(", ", gaps)}.");
    }

    // The fan finder's own load, as the window starts it, run to its end: its priority class while it runs, how long it
    // kept the cores busy, and when it started.
    private static async Task<(ProcessPriorityClass Priority, double Busy, long From)> LoadAsync(TimeProvider clock)
    {
        using var load = DesktopProcess.Start(Path.Combine(AppContext.BaseDirectory, "thermi.exe"), ["cpu-load", $"{Loaded.TotalSeconds}"]);
        var from = clock.GetTimestamp();
        using var watched = Process.GetProcessById(load.Id);
        await Task.Delay(Loaded / 2, clock, TestContext.Current.CancellationToken);
        var priority = watched.PriorityClass;
        Assert.True(await Task.Run(() => load.WaitForExit(Loaded + Patience)), "The load never ended.");
        return (priority, watched.TotalProcessorTime.TotalSeconds, from);
    }
}
