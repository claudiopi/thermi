extern alias sensors;

using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Pipe;
using Thermi.App.Sensors;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;
using Thermi.Core.Pipe;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Tray;
using Thermi.Windows.Agents;
using Thermi.Windows.Overlay;
using Thermi.Windows.Tests.Sensors;
using Thermi.Windows.Ui;
using Thermi.Windows.Win32;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>
/// Agents beside the overlay on the service's one pipe (<c>docs/adr/0013-agents-cli-and-mcp.md</c>): a call holds its
/// connection only while it reads, so idle MCP servers take no slot, and three watches leave room for everyone else.
/// </summary>
public sealed class AgentPipeTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static readonly Snapshot Sent = new([new RawSensor("/amdcpu/0/load/0", "Cpu", "AMD Ryzen 9 9950X", "Load", "CPU Total", 40)]);

    private readonly string _pipe = $"thermi-test-{Guid.NewGuid():N}";
    private readonly FakeTimeProvider _service = new();
    private readonly FakeTimeProvider _clock = new();
    private readonly Feeds _feeds = new();
    private readonly SettingsFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task AgentsNeverHoldThePipe()
    {
        _folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        using var stop = new CancellationTokenSource();
        using var server = new SensorPipeServer(_ => Task.FromResult(Sent), _service, _pipe) { Hung = () => Assert.Fail("No read should hang.") };
        var serving = Task.Run(() => server.RunAsync(stop.Token), CancellationToken.None);
        var ticking = Tick(stop.Token);
        var environment = new AgentEnvironment(
            _folder.File,
            () => _feeds.Add(new SystemFeed(new SensorClient(_clock, NullLogger.Instance, new FixedPipe(_pipe, _ => true)), _clock)),
            new StartWithWindows(@"Software\thermi-tests\unused", @"Software\thermi-tests\unused", "thermi.exe"),
            NullLogger.Instance);
        var clients = new List<NamedPipeClientStream>();
        try
        {
            // Four MCP servers' commands, each after its read; then a read of 2 s, which hangs up as it answers.
            var idle = Enumerable.Range(0, 4).Select(_ => new AgentCommands(environment, _clock)).ToList();
            foreach (var commands in idle)
            {
                Assert.Equal(AgentExit.Done, (await Within(commands.RunAsync(new AgentRequest(AgentVerb.Read), stop.Token))).Exit);
            }

            var sampled = await Within(idle[0].RunAsync(new AgentRequest(AgentVerb.Read) { Ids = ["cpu.load"], Seconds = 2 }, stop.Token));
            Assert.Equal(2, (int)JsonNode.Parse(sampled.Json!)!["values"]![0]!["samples"]!);

            // Three watches, each a line a second until its stdin closes.
            var watches = Enumerable.Range(0, 3).Select(_ => new Watch()).ToList();
            var watching = watches.Select(watch => AgentRun.RunAsync(
                new AgentRequest(AgentVerb.Watch) { Ids = ["cpu.load"] },
                environment,
                new AgentConsole(watch.Read, watch.Write, TextWriter.Null),
                NullLoggerFactory.Instance,
                _clock)).ToList();
            foreach (var watch in watches)
            {
                for (var line = 0; line < 2; line++)
                {
                    var said = await Within(watch.Lines.ReadLineAsync(TestContext.Current.CancellationToken).AsTask());
                    Assert.Equal(AgentSchema.Current, (int)JsonNode.Parse(said!)!["schema"]!);
                }
            }

            // The overlay, the window and three more: with the watches, the session's whole share, each of them reads.
            for (var each = 0; each < 5; each++)
            {
                var client = new NamedPipeClientStream(".", _pipe, PipeDirection.In, PipeOptions.Asynchronous);
                clients.Add(client);
                await client.ConnectAsync(Patience, TestContext.Current.CancellationToken);
                Assert.Equal(Sent.Sensors, (await PipeReading.NextSnapshotAsync(client, _service, Patience)).Sensors);
            }

            watches.ForEach(watch => watch.Input.Dispose());
            var ended = await Within(Task.WhenAll(watching));
            Assert.Equal([0, 0, 0], ended);
            watches.ForEach(watch => watch.Dispose());
            idle.ForEach(commands => commands.Dispose());
        }
        finally
        {
            clients.ForEach(client => client.Dispose());
            await stop.CancelAsync();
            await serving.WaitAsync(Patience, TimeProvider.System, CancellationToken.None)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            await ticking.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }
    }

    // A pipe that admits SYSTEM alone refuses the test as the service's refuses a scheduled task's or a service's logon:
    // thermi-cli, through the feeds the agents' environment stacks, says so, never that the service stopped.
    [Fact]
    public async Task APipeThatRefusesThisLogonIsNoStoppedService()
    {
        _folder.Write(ThermiConfigJson.Write(new ThermiConfig()));
        var system = new PipeSecurity();
        system.AddAccessRule(
            new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        using var server = NamedPipeServerStreamAcl.Create(
            _pipe, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, system);
        using var stop = new CancellationTokenSource();
        var listening = server.WaitForConnectionAsync(stop.Token);
        var busy = $"{_pipe}-busy";
        using var held = new NamedPipeServerStream(busy, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var holder = new NamedPipeClientStream(".", busy, PipeDirection.In);
        await Task.WhenAll(held.WaitForConnectionAsync(stop.Token), holder.ConnectAsync(stop.Token));
        var made = new Made();
        var ticking = EndFirstWaits(made, stop.Token);
        var environment = new AgentEnvironment(
            _folder.File,
            () =>
            {
                var reader = new FakeTimeProvider();
                var feed = new SystemFeed(new SensorClient(reader, NullLogger.Instance, new RetriedPipe(_pipe, busy)), _clock);
                made.Add(feed, reader);
                return feed;
            },
            new StartWithWindows(@"Software\thermi-tests\unused", @"Software\thermi-tests\unused", "thermi.exe"),
            NullLogger.Instance)
        {
            Echo = null,
            Installed = () => true,
            PerUser = () => false,
            Overlay = () => false,
            SensorsOnly = () => false,
        };
        using var commands = new AgentCommands(environment, _clock);
        try
        {
            var status = await Within(commands.RunAsync(new AgentRequest(AgentVerb.Status), stop.Token));
            var read = await Within(commands.RunAsync(new AgentRequest(AgentVerb.Read), stop.Token));

            var said = AgentStatus.Said(AgentProblem.ServiceRefused);
            Assert.Equal(["service-refused"], JsonNode.Parse(status.Json!)!["problems"]!.AsArray().Select(problem => (string)problem!["code"]!));
            Assert.Equal((AgentExit.NoSensors, $"{said.Cause} {said.Fix}"), (read.Exit, read.Error));
        }
        finally
        {
            await stop.CancelAsync();
            await listening.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            await ticking.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }
    }

    // Once the last call's feed failed its first try, its reader's own clock starts its next try, and the call's clock ends
    // the call's wait for a first snapshot, at every turn, as the call may not wait yet. A clock that ran on its own would
    // end the pipe's two seconds to answer first, on a PC slow to run the connect, and the call would take a service that
    // never answered for a stopped one; on one clock, a jump that came before the call's wait would leave it waiting for good.
    private async Task EndFirstWaits(Made made, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            made.EndFirstWait(_clock);
            await Task.Delay(TimeSpan.FromMilliseconds(10), TimeProvider.System, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>The feeds the calls made, each with its reader's clock, and whether the last one failed its first try.</summary>
    private sealed class Made
    {
        private readonly Lock _lock = new();
        private (ISensorFeed Feed, FakeTimeProvider Clock)? _last;
        private bool _failed;

        public void Add(ISensorFeed feed, FakeTimeProvider clock)
        {
            lock (_lock)
            {
                _last = (feed, clock);
                _failed = false;
            }
        }

        // Under the lock a call's feed is made in, so no jump ends the wait of a call whose feed has yet to fail.
        public void EndFirstWait(FakeTimeProvider calls)
        {
            lock (_lock)
            {
                if (_last is not { } last)
                {
                    return;
                }

                if (!_failed && last.Feed.State == ServiceState.Stopped)
                {
                    _failed = true;
                    last.Clock.Advance(SensorReader.Retry);
                }

                if (_failed)
                {
                    calls.Advance(AgentSamples.FirstWait);
                }
            }
        }
    }

    // A wait the real clock bounds, as the agents' clock stands still while a feed hears nothing.
    private static Task<T> Within<T>(Task<T> work) => work.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);

    // The service writes once a second on its clock, which runs ten times as fast as a person's. The agents' clock moves a
    // second only once each of their feeds has heard the service since it last moved: on one clock, a feed the PC starved
    // behind the service's seconds would take it as gone quiet, and the test would measure the PC's scheduling.
    private async Task Tick(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            _service.Advance(TimeSpan.FromMilliseconds(100));
            _feeds.Step(_clock);
            await Task.Delay(TimeSpan.FromMilliseconds(10), TimeProvider.System, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// The refused pipe at a feed's first try, and one whose every instance is taken at the next, which waits until the call
    /// ends: what the first try told of the pipe must stand past a try the call's end cancelled.
    /// </summary>
    private sealed class RetriedPipe(string refused, string busy) : ISensorPipe
    {
        private int _tries;

        public string Name => Interlocked.Increment(ref _tries) == 1 ? refused : busy;

        public bool Trusts(NamedPipeClientStream pipe) => true;

        public void Missing()
        {
            // No service restarts here.
        }
    }

    /// <summary>The agents' sensor feeds, and which of those running have not heard the service since their clock last moved.</summary>
    private sealed class Feeds
    {
        private readonly Lock _lock = new();
        private readonly HashSet<Feed> _running = [];
        private readonly HashSet<Feed> _waiting = [];

        public ISensorFeed Add(ISensorFeed feed)
        {
            var added = new Feed(feed, this);
            lock (_lock)
            {
                _running.Add(added);
                _waiting.Add(added);
            }

            return added;
        }

        public void Step(FakeTimeProvider clock)
        {
            lock (_lock)
            {
                if (_waiting.Count > 0)
                {
                    return;
                }
            }

            clock.Advance(TimeSpan.FromSeconds(1));

            // What a feed heard while the clock moved counts for the second before, so it waits for the next.
            lock (_lock)
            {
                _waiting.UnionWith(_running);
            }
        }

        private void Heard(Feed feed)
        {
            lock (_lock)
            {
                _waiting.Remove(feed);
            }
        }

        private void Ended(Feed feed)
        {
            lock (_lock)
            {
                _running.Remove(feed);
                _waiting.Remove(feed);
            }
        }

        // Hears after the agent's own handler, which subscribed before running it, has taken the snapshot.
        private sealed class Feed(ISensorFeed feed, Feeds feeds) : ISensorFeed
        {
            public event EventHandler? Received
            {
                add => feed.Received += value;
                remove => feed.Received -= value;
            }

            public Snapshot? Latest => feed.Latest;

            public ServiceState State => feed.State;

            public bool Taken => feed.Taken;

            public bool PipeDenied => feed.PipeDenied;

            public async Task RunAsync(CancellationToken stop)
            {
                feed.Received += Heard;
                try
                {
                    await feed.RunAsync(stop);
                }
                finally
                {
                    feed.Received -= Heard;
                    feeds.Ended(this);
                }
            }

            private void Heard(object? sender, EventArgs e) => feeds.Heard(this);
        }
    }

    /// <summary>A watch's stdin, which the test closes, and its stdout, which the test reads line by line.</summary>
    private sealed class Watch : IDisposable
    {
        public Watch()
        {
            Read = new AnonymousPipeClientStream(PipeDirection.In, Input.ClientSafePipeHandle);
            Write = new AnonymousPipeClientStream(PipeDirection.Out, Output.ClientSafePipeHandle);
            Lines = new StreamReader(Output);
        }

        public AnonymousPipeServerStream Input { get; } = new(PipeDirection.Out);

        public AnonymousPipeClientStream Read { get; }

        public AnonymousPipeServerStream Output { get; } = new(PipeDirection.In);

        public AnonymousPipeClientStream Write { get; }

        public StreamReader Lines { get; }

        public void Dispose()
        {
            Input.Dispose();
            Read.Dispose();
            Write.Dispose();
            Lines.Dispose();
        }
    }
}
