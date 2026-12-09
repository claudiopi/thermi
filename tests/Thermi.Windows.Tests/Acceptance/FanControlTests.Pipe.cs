extern alias sensors;

using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using sensors::Thermi.Sensors.Windows.Pipe;
using Thermi.Core.Fans;
using Thermi.Windows.Agents;

namespace Thermi.Windows.Tests.Acceptance;

/// <summary>The fans' pipe, which any user signed in at the PC reaches.</summary>
public sealed partial class FanControlTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static readonly string Asked = new FanMessage(FanMessageKind.Read).Write() + "\n";

    // Each row talks to the pipe as a client of this PC: lines split anyhow, one past 16 KB, refused and closed, and one
    // whose answer fails, which ends its connection alone; 11 messages at once, the last answered a second later; 9
    // connections of one session, the last closed unanswered; and the callers: one that lets no one impersonate it, which
    // only reads, and thermi-cli's own, judged by its logon, which reads no pipe of an owner it does not trust, nor a stopped one.
    [Theory]
    [InlineData("lines")]
    [InlineData("rate")]
    [InlineData("sessions")]
    [InlineData("callers")]
    public async Task TheFansPipeTakesOnlyWhatItShould(string row)
    {
        var name = $"thermi-test-{Guid.NewGuid():N}";
        var time = new FakeTimeProvider();
        var answered = new List<DateTimeOffset>();
        using var stop = new CancellationTokenSource();
        var server = new FansPipeServer(
            message =>
            {
                lock (answered)
                {
                    answered.Add(time.GetUtcNow());
                }

                return message.Kind == FanMessageKind.GiveBack ? throw new InvalidOperationException("A failure of the tests") : new FanView(On: true);
            },
            time,
            name).RunAsync(stop.Token);
        switch (row)
        {
            case "lines":
                await Lines(name);
                break;
            case "rate":
                await Rate(name, time, answered);
                break;
            case "sessions":
                await Sessions(name);
                break;
            default:
                await Callers(name);
                break;
        }

        await stop.CancelAsync();
        await server.WaitAsync(Patience, TimeProvider.System, TestContext.Current.CancellationToken);
        if (row == "callers")
        {
            var clock = new FakeTimeProvider();
            var asking = new FanPipe(name, _ => true).AskAsync(new FanMessage(FanMessageKind.Read), clock, TestContext.Current.CancellationToken);
            clock.Advance(TimeSpan.FromSeconds(2));
            Assert.Null(await asking);
        }
    }

    private static async Task Callers(string name)
    {
        var full = new FanMessage(FanMessageKind.Full);
        await using (var client = await Client.Connect(name, TokenImpersonationLevel.Anonymous))
        {
            Assert.Contains("readsOnly", await client.Ask(full.Write() + "\n"), StringComparison.Ordinal);
            Assert.DoesNotContain("refused", await client.Ask(Asked), StringComparison.Ordinal);
        }

        // Run over SSH, the tests hold a network logon, which only reads.
        using var self = WindowsIdentity.GetCurrent();
        var remote = self.Groups?.Contains(new SecurityIdentifier(WellKnownSidType.NetworkSid, null)) == true;
        var never = new FakeTimeProvider();
        var cli = await new FanPipe(name, owner => owner is not null).AskAsync(full, never, TestContext.Current.CancellationToken);
        Assert.Equal(remote ? FanMessageRefusal.ReadsOnly : null, cli?.Refused);
        Assert.Equal(!remote, cli?.View?.On == true);
        Assert.Null(await new FanPipe(name, _ => false).AskAsync(full, never, TestContext.Current.CancellationToken));
    }

    private static async Task Lines(string name)
    {
        await using (var client = await Client.Connect(name))
        {
            await client.Send(Asked + Asked + Asked[..5]);
            await client.Send(Asked[5..]);
            for (var answer = 0; answer < 3; answer++)
            {
                Assert.DoesNotContain("refused", await client.Line(), StringComparison.Ordinal);
            }

            Assert.Contains("tooLarge", await client.Ask(new string('x', FanMessage.MaxBytes + 1) + "\n"), StringComparison.Ordinal);
            Assert.Null(await client.Line());
        }

        await using var failing = await Client.Connect(name);
        Assert.Null(await failing.Ask(new FanMessage(FanMessageKind.GiveBack).Write() + "\n"));
    }

    private static async Task Rate(string name, FakeTimeProvider time, List<DateTimeOffset> answered)
    {
        var start = time.GetUtcNow();
        await using var client = await Client.Connect(name);
        await client.Send(string.Concat(Enumerable.Repeat(Asked, FansPipeServer.PerSecond + 1)));
        for (var answer = 0; answer < FansPipeServer.PerSecond; answer++)
        {
            await client.Line();
        }

        var last = client.Line();
        using var bound = new CancellationTokenSource(Patience);
        while (!last.IsCompleted && !bound.IsCancellationRequested)
        {
            time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Yield();
        }

        Assert.NotNull(await last);
        lock (answered)
        {
            Assert.All(answered.Take(FansPipeServer.PerSecond), at => Assert.Equal(start, at));
            Assert.True(answered[^1] - start >= TimeSpan.FromSeconds(1));
        }
    }

    private static async Task Sessions(string name)
    {
        var clients = new List<Client>();
        try
        {
            for (var each = 0; each < FansPipeServer.PerSession; each++)
            {
                clients.Add(await Client.Connect(name));
                Assert.NotNull(await clients[^1].Ask(Asked));
            }

            clients.Add(await Client.Connect(name));
            Assert.Null(await clients[^1].Ask(Asked));
        }
        finally
        {
            foreach (var client in clients)
            {
                await client.DisposeAsync();
            }
        }
    }

    // A client of the pipe that sends lines and reads each answer, or null once the server closed it.
    private sealed class Client : IAsyncDisposable
    {
        private readonly NamedPipeClientStream _pipe;
        private readonly StreamReader _reader;

        private Client(NamedPipeClientStream pipe)
        {
            _pipe = pipe;
            _reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        }

        public static async Task<Client> Connect(string name, TokenImpersonationLevel level = TokenImpersonationLevel.Impersonation)
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, level);
            await pipe.ConnectAsync((int)Patience.TotalMilliseconds, TestContext.Current.CancellationToken);
            return new Client(pipe);
        }

        public async Task Send(string text)
        {
            try
            {
                await _pipe.WriteAsync(Encoding.UTF8.GetBytes(text), TestContext.Current.CancellationToken);
            }
            catch (IOException)
            {
                // The server closed it first, which the next line's read says.
            }
        }

        public async Task<string?> Line()
        {
            using var bound = new CancellationTokenSource(Patience);
            try
            {
                return await _reader.ReadLineAsync(bound.Token);
            }
            catch (IOException)
            {
                return null;
            }
        }

        public async Task<string?> Ask(string text)
        {
            await Send(text);
            return await Line();
        }

        public async ValueTask DisposeAsync()
        {
            _reader.Dispose();
            await _pipe.DisposeAsync();
        }
    }
}
