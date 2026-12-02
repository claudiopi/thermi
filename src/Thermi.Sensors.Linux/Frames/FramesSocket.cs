using System.Buffers.Binary;
using System.Net.Sockets;
using Thermi.Core.Frames;
using Thermi.Core.Pipe;

namespace Thermi.Sensors.Linux.Frames;

/// <summary>
/// The frames' socket (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md): an abstract Unix socket of sequenced packets
/// to which thermi's Vulkan layer sends the times a process presented at. Any process may connect, so nothing it says is
/// trusted but its shape: its frames count for the process the kernel names by its pidfd, until that process ends; each
/// message is read whole and checked, one every <see cref="Pace"/> at most, and a connection that sends anything else, a
/// time ahead of the clock, or nothing for <see cref="Silence"/>, is dropped. At most <see cref="MaxClients"/> are held,
/// <see cref="PerOwner"/> of one user, and <see cref="NewPerSecond"/> taken in a second. The sensors' reads never wait on it.
/// </summary>
internal sealed class FramesSocket(Socket listener, TimeProvider time, Action<Present> add)
{
    public const int MaxClients = 32;

    public const int PerOwner = 8;

    /// <summary>How many connections a second it takes in at most, so the processes the tally keeps stay few.</summary>
    public const int NewPerSecond = 2;

    /// <summary>The most times one message holds, the layer's batch.</summary>
    public const int MaxTimes = 512;

    /// <summary>How long a connection waits after each message before its next is read, so none takes more of the service.</summary>
    public static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(50);

    /// <summary>How long a connection may send nothing: a layer whose process stopped presenting connects again once it does.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(5);

    // "THFR", its version, and its count of times, then the times in nanoseconds on CLOCK_MONOTONIC, in the machine's order.
    private const uint Magic = 0x52464854;
    private const ushort Version = 1;
    private const int Header = 8;
    private const int MaxMessage = Header + (MaxTimes * sizeof(ulong));

    // A time ahead of the service's own clock by more than this is no present's.
    private const double Ahead = 1000;

    private readonly Lock _gate = new();
    private readonly Dictionary<uint, int> _owners = [];
    private int _clients;
    private long _secondFrom;
    private int _newInSecond;

    /// <summary>The abstract socket named <paramref name="name"/>, or null when another process holds the name.</summary>
    public static Socket? Listen(string name)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint($"\0{name}"));
            socket.Listen(MaxClients);
            return socket;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            socket.Dispose();
            return null;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The times of one message, in milliseconds, none ahead of <paramref name="now"/> by more than a second, or null for
    /// anything else. Times out of order are kept, as two threads may present at once, and the tally sorts them.
    /// </summary>
    public static double[]? Read(ReadOnlySpan<byte> message, double now)
    {
        if (message.Length < Header || message.Length > MaxMessage
            || BinaryPrimitives.ReadUInt32LittleEndian(message) != Magic || BinaryPrimitives.ReadUInt16LittleEndian(message[4..]) != Version)
        {
            return null;
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(message[6..]);
        if (count == 0 || message.Length != Header + (count * sizeof(ulong)))
        {
            return null;
        }

        var times = new double[count];
        for (var i = 0; i < count; i++)
        {
            var at = BinaryPrimitives.ReadUInt64LittleEndian(message[(Header + (i * sizeof(ulong)))..]) / 1e6;
            if (at > now + Ahead)
            {
                return null;
            }

            times[i] = at;
        }

        return times;
    }

    /// <summary>The service's clock in milliseconds, which on Linux is <c>CLOCK_MONOTONIC</c>, the layer's.</summary>
    public static double Now(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return time.GetTimestamp() * 1000.0 / time.TimestampFrequency;
    }

    /// <summary>Takes in connections until <paramref name="stop"/>, each served on its own until it ends or misbehaves.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        List<Task> serving = [];
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var client = await listener.AcceptAsync(stop);
                serving.RemoveAll(task => task.IsCompleted);
                // A client whose user the kernel does not tell shares one owner with all such.
                var owner = PeerCredentials.UserOf(client) ?? uint.MaxValue;
                if (!Seat(owner))
                {
                    client.Dispose();
                    continue;
                }

                // A kernel before 6.5 gives no pidfd, so its frames would count for whoever takes the process's id next.
#pragma warning disable CA2000 // The connection's serving owns it, and disposes it as the connection ends.
                if (PeerProcess.Of(client) is not { } process)
                {
                    client.Dispose();
                    Leave(owner);
                    continue;
                }

                serving.Add(ServeAsync(client, process, owner, stop));
#pragma warning restore CA2000
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Stopping is the way out.
        }
        finally
        {
            await Task.WhenAll(serving);
        }
    }

    private bool Seat(uint owner)
    {
        lock (_gate)
        {
            var now = time.GetTimestamp();
            if (time.GetElapsedTime(_secondFrom, now) >= TimeSpan.FromSeconds(1))
            {
                (_secondFrom, _newInSecond) = (now, 0);
            }

            var held = _owners.GetValueOrDefault(owner);
            if (_clients >= MaxClients || held >= PerOwner || _newInSecond >= NewPerSecond)
            {
                return false;
            }

            _newInSecond++;

            _owners[owner] = held + 1;
            _clients++;
            return true;
        }
    }

    private void Leave(uint owner)
    {
        lock (_gate)
        {
            _clients--;
            if (--_owners[owner] == 0)
            {
                _owners.Remove(owner);
            }
        }
    }

    // One byte past the largest message: a longer one arrives cut to it, and is refused for its length.
    private async Task ServeAsync(Socket client, PeerProcess process, uint owner, CancellationToken stop)
    {
        var buffer = new byte[MaxMessage + 1];
        try
        {
            while (await ReceiveAsync(client, buffer, stop) is > 0 and var length
                && process.Alive && Read(buffer.AsSpan(0, length), Now(time)) is { } times)
            {
                foreach (var at in times)
                {
                    add(new Present(process.Id, 0, at, PresentSource.Layer));
                }

                await Task.Delay(Pace, time, stop);
            }
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            // A connection that broke or went silent, or the service stopping, ends this one alone.
        }
        finally
        {
            process.Dispose();
            client.Dispose();
            Leave(owner);
        }
    }

    private async Task<int> ReceiveAsync(Socket client, byte[] buffer, CancellationToken stop)
    {
        using var silent = new CancellationTokenSource(Silence, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, silent.Token);
        return await client.ReceiveAsync(buffer, SocketFlags.None, either.Token);
    }
}
