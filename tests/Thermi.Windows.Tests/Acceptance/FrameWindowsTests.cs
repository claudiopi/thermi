extern alias sensors;

using System.Diagnostics;
using System.IO.Pipes;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Frames;
using sensors::Thermi.Sensors.Windows.Pipe;
using sensors::Thermi.Sensors.Windows.Service;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;
using Thermi.Windows.Tests.Sensors;
using Thermi.Windows.Tests.Logging;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// <c>thermi-sensors</c> as its command line runs it, with a trace that tells of this test's own process presenting, and
/// Windows' real list of processes, which holds its name.
/// </summary>
public sealed class FrameWindowsTests : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "frames", Guid.NewGuid().ToString("N"));
    private readonly HostClock _clock = new();
    private readonly string _pipeName = $"thermi-test-{Guid.NewGuid():N}";
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task<int>> _runs = [];
    private readonly StringWriter _out = new();
    private readonly StringWriter _error = new();
    private int _entered;
    private int _traces;
    private int _begun;
    private int _ended;

    public FrameWindowsTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        Task runs = Task.WhenAll(_runs);
        if (SpinWait.SpinUntil(() =>
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            return runs.IsCompleted;
        }, Patience))
        {
            await runs.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await _out.DisposeAsync();
        await _error.DisposeAsync();
        _stop.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task FramesLeaveTheServiceWithoutNames()
    {
        using var current = Process.GetCurrentProcess();
        var file = Path.Combine(_folder, "frames.jsonl");

        var recording = Run(["--frames", file, "--seconds", "1"]);
        Tick(recording, file);
        var exit = await recording;
        var recorded = await File.ReadAllLinesAsync(file, TestContext.Current.CancellationToken);

        _ = Run(["--console"]);
        await using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.In, PipeOptions.Asynchronous);
        await client.ConnectAsync(Patience, TestContext.Current.CancellationToken);
        var served = await PipeReading.NextSnapshotAsync(client, _clock, Patience, _clock.Ready);
        for (var read = 0; read < FrameTally.SteadyFor + 2 && FrameSlots.Read(served) is not [_, ..]; read++)
        {
            served = await PipeReading.NextSnapshotAsync(client, _clock, Patience, _clock.Ready);
        }

        Assert.Equal(0, exit);
        Assert.All(recorded, line => Assert.Equal(current.Id, PresentJson.Read(line)?.Process));
        Assert.All(recorded, line => Assert.True(PresentJson.Read(line) is { Arrived: { } arrived } present && arrived >= present.At));
        Assert.NotEmpty(recorded);
        Assert.Equal<int?>(current.Id, FrameSlots.Read(served) is [var busiest, ..] ? busiest.Process : null);
        Assert.DoesNotContain(
            [.. recorded, SnapshotJson.Write(served with { Sensors = [.. served.Sensors.Where(FrameSlots.Is)] })],
            line => line.Contains(current.ProcessName, StringComparison.OrdinalIgnoreCase));
    }

    private Task<int> Run(string[] args)
    {
        var environment = new SensorHostEnvironment((_, _, _, _) => new NoSensors(), _clock, _out, _error, new ListLogger())
        {
            Machine = LogPc.Nowhere,
            PipeName = _pipeName,
            Trace = () =>
            {
                Interlocked.Increment(ref _traces);
                return new OwnPresents(_clock, () => Interlocked.Increment(ref _begun), () => Interlocked.Increment(ref _ended));
            },
        };
        var run = Task.Run(
            () =>
            {
                Interlocked.Increment(ref _entered);
                return sensors::Thermi.Sensors.Windows.Program.RunAsync(args, environment, _stop.Token);
            },
            CancellationToken.None);
        _runs.Add(run);
        return run;
    }

    // A second at a time until it ends; the real clock only bounds a run that hangs, and then says where it was. The trace's
    // seconds after its first run here, as the clock moves, so one that hangs holds this thread too, and no bound comes.
    private void Tick(Task<int> run, string file) =>
        Assert.True(
            SpinWait.SpinUntil(() =>
            {
                _clock.Advance(TimeSpan.FromSeconds(1));
                return run.IsCompleted;
            }, Patience),
            $"The run had not ended after {Patience.TotalSeconds} s: {Volatile.Read(ref _entered)} runs begun, {Volatile.Read(ref _traces)} " +
            $"traces made, {_clock.Timers} timers made (the trace's, then the recording's tick), {Volatile.Read(ref _begun)} seconds of " +
            $"presents begun and {Volatile.Read(ref _ended)} sent, the clock at {_clock.GetUtcNow():O}, {ThreadPool.ThreadCount} threads in the pool and " +
            $"{ThreadPool.PendingWorkItemCount} items waiting for one, and " +
            (new FileInfo(file) is { Exists: true } written
                ? $"{written.Length} bytes recorded, none until its first second has ended."
                : "no recording yet."));

    /// <summary>
    /// The fake clock, which also tells when the host last began to read its sensors, and so keeps a step from running out
    /// the trace's idle limit while the PC holds the host back: the trace would stop, and its count start again.
    /// </summary>
    private sealed class HostClock : FakeTimeProvider
    {
        // In ticks, none before the first read.
        private long _read = long.MinValue;
        private int _timers;

        public int Timers => Volatile.Read(ref _timers);

        public bool Ready() =>
            Interlocked.Read(ref _read) is var read
            && (read == long.MinValue || GetUtcNow().UtcTicks + TimeSpan.TicksPerSecond - read < FramedSource.Idle.Ticks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Increment(ref _timers);
            if (dueTime == SensorPipeServer.ReadLimit)
            {
                Interlocked.Exchange(ref _read, GetUtcNow().UtcTicks);
            }

            return base.CreateTimer(callback, state, dueTime, period);
        }
    }

    // Each second, as the clock moves, 15 presents of this test's process in the last 0.4 s, which the service has not
    // closed yet, so it counts as presenting from the third second it closes, and one of the compositor's, which neither
    // the recording nor the slots hold.
    private sealed class OwnPresents(FakeTimeProvider clock, Action begun, Action ended) : IPresentTrace
    {
        private ITimer? _timer;

        public bool Start(Action<TracedPresent> sink)
        {
            _timer = clock.CreateTimer(_ => Present(sink), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
            return true;
        }

        public bool Running => true;

        public void Dispose() => _timer?.Dispose();

        private void Present(Action<TracedPresent> sink)
        {
            begun();
            var now = clock.GetTimestamp() * 1000.0 / clock.TimestampFrequency;
            for (var at = now - 375; at < now; at += 25)
            {
                sink(new TracedPresent(Environment.ProcessId, at, PresentSource.Kernel));
            }

            foreach (var compositor in Process.GetProcessesByName("dwm"))
            {
                using (compositor)
                {
                    sink(new TracedPresent(compositor.Id, now - 200, PresentSource.Kernel));
                }
            }

            ended();
        }
    }
}
