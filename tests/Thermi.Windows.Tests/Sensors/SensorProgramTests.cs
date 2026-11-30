extern alias sensors;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Reading;
using sensors::Thermi.Sensors.Windows.Service;
using sensors::Thermi.Sensors.Windows.User;
using Thermi.Core.Frames;
using Thermi.Core.Install;
using Thermi.Core.Sensors;
using Thermi.Core.Updates;

namespace Thermi.Windows.Tests.Sensors;

/// <summary>
/// <c>thermi-sensors</c> as its command line runs it, on sensors that replay the recording without admin rights, a fake
/// clock, a pipe and files of the test's own: no LibreHardwareMonitor, no driver and no admin rights.
/// </summary>
public sealed class SensorProgramTests : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "dumps", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _clock = new();
    private readonly WatchClock _host;
    private readonly FakeSensors _sensors = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _error = new();
    private readonly string _pipeName = $"thermi-test-{Guid.NewGuid():N}";
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task<int>> _runs = [];
    private readonly ConcurrentQueue<string> _logged = new();

    public SensorProgramTests()
    {
        _host = new WatchClock(_clock);
        Directory.CreateDirectory(_folder);
    }

    private string File => Path.Combine(_folder, "dump.json");

    // A test that failed midway leaves its run going, a series with its file open, and deleting the folder would then fail
    // over the test's own failure: the stop ends serving, and the clock the series, first.
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        Task runs = Task.WhenAll(_runs);
        // A second at a time until they end; the real clock only bounds a run that hangs.
        var ended = SpinWait.SpinUntil(() =>
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            return runs.IsCompleted;
        }, Patience);
        if (ended)
        {
            await runs.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        _sensors.Dispose();
        await _out.DisposeAsync();
        await _error.DisposeAsync();
        _stop.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // Its device of the counter takes a second to update, longer than the service waits for one: the dump waits for it.
    [Fact]
    public async Task ADumpSavesWhatTheSensorsReadNow()
    {
        _sensors.FirstUpdate = TimeSpan.FromSeconds(1);
        var running = RunAsync(["--dump", File]);
        await _sensors.ReadCountAsync(1);
        _clock.Advance(_sensors.FirstUpdate);
        var exit = await running.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal(0, exit);
        var saved = SnapshotJson.Read(await System.IO.File.ReadAllTextAsync(File, TestContext.Current.CancellationToken))!.Sensors;
        Assert.Equal(FakeSensors.Recorded.Sensors, saved.Where(sensor => sensor.Id != FakeSensors.Counter));
        Assert.Equal(1, saved.Single(sensor => sensor.Id == FakeSensors.Counter).Value);
        Assert.Equal((1, 1, true), (_sensors.Opened, _sensors.Reads, _sensors.Closed));
    }

    // A snapshot a second of the clock, the first at once, each on its own line as the pipe sends them.
    [Fact]
    public async Task ASeriesSavesOneSnapshotPerSecond()
    {
        var running = RunAsync(["--dump", File, "--seconds", "3"]);
        var early = new List<bool>();
        for (var second = 1; second < 3; second++)
        {
            await _sensors.ReadCountAsync(second);
            early.Add(running.IsCompleted);
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        var exit = await running.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);

        var lines = await System.IO.File.ReadAllLinesAsync(File, TestContext.Current.CancellationToken);
        Assert.Equal(0, exit);
        Assert.Equal([false, false], early);
        Assert.Equal([1d, 2d, 3d], lines.Select(line => SnapshotJson.Read(line)!.Sensors.Single(sensor => sensor.Id == FakeSensors.Counter).Value!.Value));
        Assert.True(_sensors.Closed);
    }

    // Which arguments make no sense is the command line's, in CommandLineTests; one proves none opens a sensor or a file.
    [Fact]
    public async Task ArgumentsThatMakeNoSenseExitWith2BeforeAnySensorOpens()
    {
        var exit = await RunAsync(["--dump", "dump.json", "--seconds", "0"]);

        Assert.Equal(2, exit);
        Assert.NotEmpty(_error.ToString().Trim());
        Assert.Equal(0, _sensors.Opened);
        Assert.False(System.IO.File.Exists(Path.Combine(_folder, "dump.json")));
    }

    // What System.CommandLine answers itself goes to the program's own output, as the rest of what it says does.
    [Theory]
    [InlineData("--help", "--dump")]
    [InlineData("--version", @"^\d+\.\d+")]
    public async Task HelpAndVersionAnswerInItsOwnOutput(string asked, string answer)
    {
        var exit = await RunAsync([asked]);

        Assert.Equal(0, exit);
        Assert.Matches(answer, _out.ToString());
        Assert.Empty(_error.ToString());
        Assert.Equal(0, _sensors.Opened);
    }

    [Fact]
    public async Task InATerminalItServesReadingsUntilStopped()
    {
        var serving = RunAsync(["--console"]);
        await using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.In, PipeOptions.Asynchronous);
        await client.ConnectAsync(Patience, TestContext.Current.CancellationToken);

        var snapshot = await PipeReading.NextSnapshotAsync(client, _clock, Patience);
        var early = serving.IsCompleted;
        await _stop.CancelAsync();
        var exit = await serving.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal(FakeSensors.Recorded.Sensors, snapshot.Sensors.Where(sensor => sensor.Id != FakeSensors.Counter));
        Assert.False(early, "It stopped serving before it was asked to.");
        Assert.Equal(0, exit);
        Assert.NotEmpty(_out.ToString().Trim());
        Assert.True(_sensors.Closed);
    }

    // Spec 004, A21: the pipe named for the user, owned by the user and shut to the rest but SYSTEM and administrators, and
    // a host that ends 10 s after its last client left, or when none came within 30 s. Its frames say they need thermi
    // installed for everyone, as it has no rights to trace them.
    [Fact]
    public async Task AUsersHostServesItsUserUntilTheLastClientLeaves()
    {
        using var user = WindowsIdentity.GetCurrent();
        var pipe = _pipeName + "-" + user.User!.Value;
        var serving = RunAsync(["--user"]);
        await using var client = new NamedPipeClientStream(".", pipe, PipeDirection.In, PipeOptions.Asynchronous);
        await client.ConnectAsync(Patience, TestContext.Current.CancellationToken);
        var snapshot = await PipeReading.NextSnapshotAsync(client, _clock, Patience);
        var security = client.GetAccessControl();
        var readers = security.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>()
            .Where(rule => rule.AccessControlType == AccessControlType.Allow).Select(rule => ((SecurityIdentifier)rule.IdentityReference).Value).Order();

        // A second the host's watch handles with the client in, from which its linger counts once the client leaves.
        await PassAsync(TimeSpan.FromSeconds(1), serving);
        await client.DisposeAsync();
        var lingered = await PassAsync(UserMode.Linger - TimeSpan.FromSeconds(1), serving, pipe);
        await PassAsync(TimeSpan.FromSeconds(4), serving);
        var served = await EndedAsync(serving, pipe);

        var lonely = RunAsync(["--user"]);
        var early = await PassAsync(UserMode.FirstClient - TimeSpan.FromSeconds(1), lonely);
        await PassAsync(TimeSpan.FromSeconds(3), lonely);
        var alone = await lonely.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal([.. FakeSensors.Recorded.Sensors, .. FrameSlots.WithoutRights()], snapshot.Sensors.Where(sensor => sensor.Id != FakeSensors.Counter));
        Assert.Equal(user.User, security.GetOwner(typeof(SecurityIdentifier)));
        Assert.Equal(new[] { "S-1-5-18", "S-1-5-32-544", user.User.Value }.Order(), readers);
        Assert.Equal((false, 0, false, 0), (lingered, served, early, alone));
    }

    // Spec 004, A24: the host's stop event ends it while a client still reads, or while another program holds its pipe's
    // name, and an event someone made before the host, even one that shuts the user out, keeps it from running at all, so
    // no other process steers it. What it says goes to its own file, never to the service's log.
    [Fact]
    public async Task TheUsersHostIsSteeredOnlyByItsOwnEvents()
    {
        using var user = WindowsIdentity.GetCurrent();
        var pipe = _pipeName + "-" + user.User!.Value;
        var serving = RunAsync(["--user"]);
        await using var client = new NamedPipeClientStream(".", pipe, PipeDirection.In, PipeOptions.Asynchronous);
        await client.ConnectAsync(Patience, TestContext.Current.CancellationToken);
        await PipeReading.NextSnapshotAsync(client, _clock, Patience);
        using (var stop = EventWaitHandle.OpenExisting(UserHost.EventOf(pipe, UserMode.StopEvent)))
        {
            stop.Set();
        }

        await PassAsync(TimeSpan.FromSeconds(2), serving);
        var stopped = await EndedAsync(serving, pipe);
        int squatted;
        await using (new NamedPipeServerStream(pipe, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            var held = RunAsync(["--user"]);
            await StopOnceSquattedAsync(pipe, held);
            await PassAsync(TimeSpan.FromSeconds(2), held);
            squatted = await EndedAsync(held, pipe);
        }

        int refused;
        using (new EventWaitHandle(false, EventResetMode.AutoReset, UserHost.EventOf(pipe, "129")))
        {
            refused = await RunAsync(["--user"]).WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);
        }

        var deny = new EventWaitHandleSecurity();
        deny.AddAccessRule(new EventWaitHandleAccessRule(user.User, EventWaitHandleRights.FullControl, AccessControlType.Deny));
        using var shut = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, UserHost.EventOf(pipe, "130"), out _, deny);
        var shutOut = await RunAsync(["--user"]).WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);

        Assert.Equal((0, 0, UserMode.Taken, UserMode.Taken), (stopped, squatted, refused, shutOut));
        Assert.Empty(_logged);
    }

    // Sets a host's stop event once it said another program holds its pipe, so it waits to try again as it hears it.
    private async Task StopOnceSquattedAsync(string pipe, Task held)
    {
        var log = Path.Combine(_folder, "thermi-sensors.log");
        var start = TimeProvider.System.GetTimestamp();
        while (!held.IsCompleted && !(System.IO.File.Exists(log) && Said(log, "Another program holds")))
        {
            Assert.True(TimeProvider.System.GetElapsedTime(start) < Patience, "The host never said another program holds its pipe.");
            await Task.Delay(TimeSpan.FromMilliseconds(50), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        if (EventWaitHandle.TryOpenExisting(UserHost.EventOf(pipe, UserMode.StopEvent), out var stop))
        {
            using (stop)
            {
                stop.Set();
            }
        }
    }

    // The exit of a host run in this process, once none of its events is left. A host's own process closes them as it
    // exits, but here the thread pool's wait thread lets go of the last one it waited on only after the host's unregister
    // returned, and the next host would find it there and refuse to run.
    private static async Task<int> EndedAsync(Task<int> run, string pipe)
    {
        var exit = await run.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);
        int[] codes = [UpdateSchedule.QuietCode, UpdateSchedule.CheckCode, UpdateSchedule.RestartCode, InstallForEveryone.Code];
        string[] events = [UserMode.StopEvent, .. codes.Select(code => code.ToString(CultureInfo.InvariantCulture))];
        var start = TimeProvider.System.GetTimestamp();
        while (events.Any(each => Exists(UserHost.EventOf(pipe, each))))
        {
            Assert.True(TimeProvider.System.GetElapsedTime(start) < Patience, "The host that ended left one of its events.");
            await Task.Delay(TimeSpan.FromMilliseconds(20), TimeProvider.System, TestContext.Current.CancellationToken);
        }

        return exit;
    }

    private static bool Exists(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var found))
        {
            return false;
        }

        found.Dispose();
        return true;
    }

    private static bool Said(string log, string what)
    {
        using var reading = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var text = new StreamReader(reading);
        return text.ReadToEnd().Contains(what, StringComparison.Ordinal);
    }

    // Moves the clock a second at a time, each once the host's watch has handled the last and no write of its pipe is on
    // its way, and, given its pipe, once the host holds no client that left: moved sooner, a host the PC holds back would
    // count its linger, or its wait for a first client, from a later second, and a write still on its way as the client
    // leaves has the host skip that client at the next second, so the drop would wait for a second the clock never reaches.
    // Whether the run had ended by the last.
    private async Task<bool> PassAsync(TimeSpan time, Task run, string? pipe = null)
    {
        await _host.HandledAsync(() => run.IsCompleted);
        for (var passed = TimeSpan.Zero; passed < time; passed += TimeSpan.FromSeconds(1))
        {
            await _host.WrittenAsync(() => run.IsCompleted);
            _clock.Advance(TimeSpan.FromSeconds(1));
            await DroppedAsync(pipe, () => run.IsCompleted);
            await _host.HandledAsync(() => run.IsCompleted);
        }

        return run.IsCompleted;
    }

    // Until the pipe has only the instance it listens on: the server drops a client that left at its next write, and Windows
    // lists a pipe's instances as its length.
    private static async Task DroppedAsync(string? pipe, Func<bool> ended)
    {
        var start = TimeProvider.System.GetTimestamp();
        while (pipe is not null && !ended() && new DirectoryInfo(@"\\.\pipe\").EnumerateFiles(pipe).Sum(found => found.Length) > 1)
        {
            Assert.True(TimeProvider.System.GetElapsedTime(start) < Patience, "The host never dropped the client that left.");
            await Task.Delay(TimeSpan.FromMilliseconds(20), TimeProvider.System, TestContext.Current.CancellationToken);
        }
    }

    private Task<int> RunAsync(string[] args)
    {
        var environment = new SensorHostEnvironment((_, patience) => _sensors.Open(_clock, patience), _host, _out, _error, (said, _) => _logged.Enqueue(said))
        {
            PipeName = _pipeName,
            UserLog = Path.Combine(_folder, "thermi-sensors.log"),
        };
        var run = Task.Run(
            () => sensors::Thermi.Sensors.Windows.Program.RunAsync(
                [.. args.Select(arg => arg == "dump.json" ? File : arg)],
                environment,
                _stop.Token),
            CancellationToken.None);
        _runs.Add(run);
        return run;
    }

    /// <summary>
    /// The sensors of the author's PC as a user without admin rights reads them, many of them missing, with one more that
    /// counts the reads, on a device updated as the service updates its devices, missing when it did not update in time.
    /// </summary>
    private sealed class FakeSensors : ISensorSource
    {
        public const string Counter = "/test/0/load/0";

        private readonly SemaphoreSlim _read = new(0);

        public static Snapshot Recorded { get; } = TestRecordings.Read(TestRecordings.NoAdmin);

        public int Opened { get; private set; }

        public int Reads { get; private set; }

        public bool Closed { get; private set; }

        /// <summary>How long the counter's device takes to update the first time, as a device slow to answer does.</summary>
        public TimeSpan FirstUpdate { get; set; }

        private DeviceUpdates? _updates;
        private TimeProvider _clock = TimeProvider.System;
        private int _begun;

        public FakeSensors Open(TimeProvider clock, TimeSpan patience)
        {
            Opened++;
            (_clock, _updates) = (clock, new DeviceUpdates(clock, (_, _, _) => { }, () => { }, patience));
            return this;
        }

        public async Task<Snapshot> ReadAsync(CancellationToken stop)
        {
            var reads = ++Reads;
            var read = await _updates!.UpdateAsync([new DeviceUpdate("/test", "Test", () => Update(reads, stop), Due: true)], stop);
            var counter = read["/test"] == DeviceRead.Updated ? reads : (double?)null;
            return new Snapshot([.. Recorded.Sensors, new RawSensor(Counter, "Test", "Test", "Load", "Reads", counter)]);
        }

        /// <summary>
        /// Waits for the read numbered <paramref name="count"/>, from 1, to have its update under way, its delay already on
        /// the clock: told any sooner, a test that moves the clock could move it before the delay began, which then never ends.
        /// </summary>
        public async Task ReadCountAsync(int count)
        {
            // Counted from the update's own signal, not from Reads, which a read counts before its update puts the delay on.
            while (_begun < count)
            {
                Assert.True(await _read.WaitAsync(Patience, TestContext.Current.CancellationToken), $"Read {count} never came: {_begun} so far.");
                _begun++;
            }
        }

        private Task Update(int reads, CancellationToken stop)
        {
            var update = Task.Delay(reads == 1 ? FirstUpdate : TimeSpan.Zero, _clock, stop);
            _read.Release();
            return update;
        }

        public void Dispose()
        {
            Closed = true;
            _read.Dispose();
        }
    }
}
