using System.Buffers.Binary;
using System.Net.Sockets;
using Microsoft.Extensions.Time.Testing;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;
using Thermi.Sensors.Linux.Frames;

namespace Thermi.Linux.Tests.Frames;

/// <summary>The service's seconds of frames when it reads the layer's messages late, as on a loaded PC.</summary>
[Trait("Page", "None")]
public sealed class LateFramesTests
{
    // The tests' own process, which no layer is installed beside: the service's checks of the PC are FramesTests'.
    private static readonly Func<FrameBlock?> NoBlock = () => null;

    private const double Rate = 60;

    // A game at 60 FPS whose messages pile up in the socket while the service is slow to read them, as each connection is
    // read one message a pace: every second still reads 60, as a second waits for the presents the socket still holds.
    [Fact(Timeout = Bound.Test)]
    public async Task ASecondWaitsForThePresentsTheSocketHolds()
    {
        var cancel = TestContext.Current.CancellationToken;
        var time = new PacedTime();
        // The times below are the service's clock's milliseconds from 100 s before it now reads.
        var origin = FramesSocket.Now(time) - 100_000;
        var name = $"thermi-frames-late-{Guid.NewGuid():N}";
        using var frames = new LayerFrames(name, time, NoBlock);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var running = Task.Run(() => frames.RunAsync(_ => { }, stop.Token), cancel);
        using var layer = await ConnectAsync(name, cancel);
        var read = 0;

        // A second's worth each second, read at once, for the seconds the tally takes to count the game as presenting.
        for (var second = 100_000; second < 104_000; second += 1000)
        {
            await SendAsync(layer, origin, second - 1050, second - 50, cancel);
            await time.ReadAsync(++read, cancel);
            _ = RateOf(frames);
            time.Advance(TimeSpan.FromSeconds(1));
        }

        // The second message waits in the socket while the connection's pace holds the first's reader.
        await SendAsync(layer, origin, 102_950, 103_400, cancel);
        await time.ReadAsync(++read, cancel);
        await SendAsync(layer, origin, 103_400, 103_950, cancel);
        List<double> rates = [RateOf(frames)];
        time.Advance(TimeSpan.FromSeconds(1));
        // The pace let go reads the second message, and holds the third.
        await SendAsync(layer, origin, 103_950, 104_950, cancel);
        await time.ReadAsync(read + 1, cancel);
        rates.Add(RateOf(frames));
        await stop.CancelAsync();
        await running;

        Assert.True(rates.All(rate => Math.Abs(rate - Rate) <= 1), string.Join(" ", rates));
    }

    // A game at 60 FPS that stops while another client keeps messages of old presents waiting in the socket, more than its
    // pace lets the service read: the game's FPS still goes, as a second waits at most a second for what the socket holds.
    [Fact(Timeout = Bound.Test)]
    public async Task AClientThatKeepsMessagesWaitingHoldsNoSecondBack()
    {
        var cancel = TestContext.Current.CancellationToken;
        var time = new PacedTime();
        var origin = FramesSocket.Now(time) - 100_000;
        var name = $"thermi-frames-late-{Guid.NewGuid():N}";
        using var frames = new LayerFrames(name, time, NoBlock);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var running = Task.Run(() => frames.RunAsync(_ => { }, stop.Token), cancel);
        using var layer = await ConnectAsync(name, cancel);
        using var holder = await ConnectAsync(name, cancel);
        var read = 0;

        for (var second = 100_000; second < 104_000; second += 1000)
        {
            await SendAsync(layer, origin, second - 1050, second - 50, cancel);
            await time.ReadAsync(++read, cancel);
            _ = RateOf(frames);
            time.Advance(TimeSpan.FromSeconds(1));
        }

        // Each a present of long ago, as a client that is no layer may send: one is read each time the clock moves.
        for (var held = 0; held < 20; held++)
        {
            await SendAsync(holder, origin, 0, 1000 / Rate, cancel);
        }

        await time.ReadAsync(++read, cancel);
        List<double> rates = [];
        for (var second = 0; second < (FrameTally.KeptFor / 1000) + 3; second++)
        {
            rates.Add(RateOf(frames));
            time.Advance(TimeSpan.FromSeconds(1));
            await time.ReadAsync(++read, cancel);
        }

        await stop.CancelAsync();
        await running;

        Assert.True(rates[^1] == 0, string.Join(" ", rates));
    }

    // The service listens once its task runs, a moment after it starts.
    private static async Task<Socket> ConnectAsync(string name, CancellationToken cancel)
    {
        var tried = 0;
        while (true)
        {
            tried++;
            var layer = new Socket(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);
            try
            {
                await layer.ConnectAsync(new UnixDomainSocketEndPoint($"\0{name}"), cancel);
                return layer;
            }
            catch (SocketException ex)
            {
                layer.Dispose();
                if (tried == 50)
                {
                    throw new TimeoutException($"The service took no connection on @{name} in 5 s.", ex);
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, cancel);
        }
    }

    // The presents a layer counted in (from, to], in milliseconds of the service's clock, as one message.
    private static async Task SendAsync(Socket layer, double origin, double from, double to, CancellationToken cancel)
    {
        var times = new List<ulong>();
        for (var at = from + (1000 / Rate); at <= to + 0.001; at += 1000 / Rate)
        {
            times.Add((ulong)((origin + at) * 1e6));
        }

        var message = new byte[8 + (times.Count * sizeof(ulong))];
        BinaryPrimitives.WriteUInt32LittleEndian(message, 0x52464854);
        BinaryPrimitives.WriteUInt16LittleEndian(message.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(message.AsSpan(6), (ushort)times.Count);
        for (var i = 0; i < times.Count; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(message.AsSpan(8 + (i * sizeof(ulong))), times[i]);
        }

        await layer.SendAsync(message, SocketFlags.None, cancel);
    }

    private static double RateOf(LayerFrames frames) =>
        FrameSlots.Read(frames.With(new Snapshot([]))) is [var rate, ..] ? rate.Fps : 0;

    // The service's clock, near its start, as CLOCK_MONOTONIC is, whose nanoseconds fit the layer's times. A connection
    // begins its pace once it counted a message's presents, so the paces it began tell how many messages it read.
    private sealed class PacedTime() : FakeTimeProvider(DateTimeOffset.MinValue.AddDays(1))
    {
        private int _paced;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == FramesSocket.Pace)
            {
                Interlocked.Increment(ref _paced);
            }

            return base.CreateTimer(callback, state, dueTime, period);
        }

        // Until the service read the messages, of every connection, that make up the count.
        public async Task ReadAsync(int messages, CancellationToken cancel)
        {
            var from = TimeProvider.System.GetTimestamp();
            while (Volatile.Read(ref _paced) < messages)
            {
                if (TimeProvider.System.GetElapsedTime(from) > Bound.Line)
                {
                    throw new TimeoutException($"The service read {_paced} of {messages} messages in {Bound.Line.TotalSeconds:0} s.");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(10), TimeProvider.System, cancel);
            }
        }
    }
}
