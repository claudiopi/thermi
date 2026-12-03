using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace Thermi.MacOS.Link;

/// <summary>What one end of the link writes to the other, framed as <see cref="LinkConnection"/> reads it.</summary>
internal enum LinkKind : byte
{
    /// <summary>The window's own connection to the overlay, which it keeps while it runs.</summary>
    Hello,

    /// <summary>A message of Core's, as <c>WindowMessages</c> encodes it.</summary>
    Message,

    /// <summary>A start of <c>thermi settings</c>, handed to the process already running, with its arguments.</summary>
    Launch,

    /// <summary>The window's "Exit thermi".</summary>
    Quit,

    /// <summary>Which hotkeys the overlay could not take, as <c>Hotkeys.Status</c> says it in eight bytes, little-endian.</summary>
    Hotkeys,

    /// <summary>The window's ask that the hotkeys rest while a hotkey's row records, in one byte, 1, or are taken again, 0.</summary>
    Rest,
}

/// <summary>One frame of the link: what it is, whether the window may come in front for it, and what it carries.</summary>
internal sealed record LinkFrame(LinkKind Kind, bool Front, byte[] Payload)
{
    public static LinkFrame Launch(IReadOnlyList<string> args) => new(LinkKind.Launch, true, Encoding.UTF8.GetBytes(string.Join('\0', args)));

    public IReadOnlyList<string> Args => Payload.Length == 0 ? [] : Encoding.UTF8.GetString(Payload).Split('\0');

    /// <summary>The hotkeys' status a <see cref="LinkKind.Hotkeys"/> frame carries, or null for another frame.</summary>
    public long? Status => Kind == LinkKind.Hotkeys && Payload.Length == sizeof(long) ? BinaryPrimitives.ReadInt64LittleEndian(Payload) : null;

    public static LinkFrame Hotkeys(long status)
    {
        var payload = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(payload, status);
        return new(LinkKind.Hotkeys, false, payload);
    }
}

/// <summary>
/// One connection of the link, read on the thread pool and written in order from any thread without waiting: a peer that
/// stops reading never holds AppKit's thread, which writes.
/// </summary>
internal sealed class LinkConnection(Socket socket) : IDisposable
{
    private const int Header = 6;

    // Far above Core's largest message, the ten minutes of every item; a longer frame ends the connection unread.
    private const int MostPayload = 16 * 1024 * 1024;

    private readonly NetworkStream _stream = new(socket, ownsSocket: true);
    private readonly Channel<byte[]> _out = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Lock _writes = new();
    private int _pumping;

    /// <summary>Queues <paramref name="frame"/> behind what was written before; false once the connection ended.</summary>
    public bool Write(LinkFrame frame)
    {
        if (!_out.Writer.TryWrite(Framed(frame)))
        {
            return false;
        }

        Pump();
        return true;
    }

    /// <summary>
    /// Says it writes no more, and waits for the other end to hang up, for two seconds at most: that end checks who
    /// connected by their process, which a start that ended at once would no longer have.
    /// </summary>
    public void Hangs()
    {
        const int Most = 2000;
        try
        {
            var link = _stream.Socket;
            link.Shutdown(SocketShutdown.Send);
            link.ReceiveTimeout = Most;
            Span<byte> rest = stackalloc byte[Header];
            int read;
            do
            {
                read = link.Receive(rest);
            }
            while (read > 0);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Hung up, or still not after the wait: what was written is the other end's.
        }
    }

    /// <summary>
    /// Writes what waits, then <paramref name="frame"/>, before this returns, as an end that ends next tells its last.
    /// </summary>
    public bool WriteNow(LinkFrame frame)
    {
        lock (_writes)
        {
            try
            {
                WriteWaiting();
                _stream.Write(Framed(frame));
                return true;
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// The next frame of a kind this thermi knows, or null once the other end closed or wrote what is no frame. One of a kind
    /// it does not know, as a newer thermi's across an update's swap, is passed by its length.
    /// </summary>
    public async Task<LinkFrame?> ReadAsync(CancellationToken stop)
    {
        var header = new byte[Header];
        try
        {
            while (true)
            {
                await _stream.ReadExactlyAsync(header, stop).ConfigureAwait(false);
                var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(2));
                if (length is < 0 or > MostPayload)
                {
                    return null;
                }

                var payload = new byte[length];
                await _stream.ReadExactlyAsync(payload, stop).ConfigureAwait(false);
                if (header[0] <= (byte)LinkKind.Rest)
                {
                    return new LinkFrame((LinkKind)header[0], header[1] != 0, payload);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException or OperationCanceledException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _out.Writer.TryComplete();
        _stream.Dispose();
    }

    private static byte[] Framed(LinkFrame frame)
    {
        var bytes = new byte[Header + frame.Payload.Length];
        bytes[0] = (byte)frame.Kind;
        bytes[1] = frame.Front ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2), frame.Payload.Length);
        frame.Payload.CopyTo(bytes, Header);
        return bytes;
    }

    // On the thread pool, one pump at a time: what waits is written, and a frame queued after the last read and before the
    // flag went down starts a pump of its own. A failed write ends the connection, which its reader sees.
    private void Pump()
    {
        if (Interlocked.Exchange(ref _pumping, 1) == 0)
        {
            ThreadPool.QueueUserWorkItem(state =>
            {
                try
                {
                    lock (_writes)
                    {
                        WriteWaiting();
                    }
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    Dispose();
                }
                finally
                {
                    Volatile.Write(ref _pumping, 0);
                }

                if (_out.Reader.TryPeek(out _))
                {
                    Pump();
                }
            });
        }
    }

    private void WriteWaiting()
    {
        while (_out.Reader.TryRead(out var bytes))
        {
            _stream.Write(bytes);
        }
    }
}
