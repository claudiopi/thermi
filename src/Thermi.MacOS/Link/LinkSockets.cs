using System.Buffers.Binary;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;
using Thermi.Core.Pipe;
using Thermi.MacOS.Cli.Native;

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
/// The link between the overlay and its settings window on a Mac (docs/adr/0009-overlay-and-window-messages.md): each
/// listens on a socket in the person's own scratch folder, and each end takes only a peer that the kernel says is the
/// person's and runs thermi's own program, by its path. What another program of the person's writes is never read.
/// </summary>
internal static partial class LinkSockets
{
    private const string Library = "/usr/lib/libSystem.B.dylib";

    // sys/un.h's SOL_LOCAL and LOCAL_PEERTOKEN, the size of an audit_token_t, and libproc's PROC_PIDPATHINFO_MAXSIZE.
    private const int SolLocal = 0;
    private const int LocalPeerToken = 6;
    private const int AuditToken = 8 * sizeof(uint);
    private const int PathMax = 4 * 1024;

    // This process's program as the kernel names it, as it names the peer's: .NET's own path of it may be written otherwise.
    private static readonly string? Own = Paths.ProgramOf(Environment.ProcessId);

    /// <summary>
    /// Set on the window the overlay starts, which then hands its request to no one: it would come back to the overlay,
    /// which would start another.
    /// </summary>
    public const string Started = "THERMI_STARTED_BY_OVERLAY";

    /// <summary>Where the overlay listens: for the window, and for a second start that asks for one.</summary>
    public static string OverlayPath => Path.Combine(Folder, "thermi-overlay.sock");

    /// <summary>Where the window listens, for a second start while no overlay runs.</summary>
    public static string WindowPath => Path.Combine(Folder, "thermi-window.sock");

    // Foundation's folder of the person's own scratch files, which only they may open, the same for launchd's agents, which
    // have no TMPDIR, as for a shell: macOS takes a socket's path of at most 104 bytes, which a settings folder in a test
    // session's home would pass.
    private static string Folder => NSFileManager.TemporaryDirectory ?? throw new IOException("macOS gives this person no folder of their own.");

    /// <summary>
    /// Listens on <paramref name="path"/>, which only the person may open. A file there is a socket of an end that died, as
    /// each end holds a lock before it listens.
    /// </summary>
    public static Socket Listen(string path)
    {
        File.Delete(path);
#pragma warning disable CA2000 // Answered to its caller, who owns it, and disposed on the way out that answers none.
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
#pragma warning restore CA2000
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint(path));
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            socket.Listen(8);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>The end that listens on <paramref name="path"/>, once trusted, or null where none is or it is not thermi's.</summary>
    public static LinkConnection? Connect(string path)
    {
#pragma warning disable CA2000 // The connection it answers owns it, and each way out that answers none disposes it.
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
#pragma warning restore CA2000
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(path));
            if (Trusted(socket))
            {
                return new LinkConnection(socket);
            }
        }
        catch (SocketException)
        {
            // None listens there.
        }

        socket.Dispose();
        return null;
    }

    /// <summary>Hands a start's arguments to the end listening on <paramref name="path"/>: false where none took them.</summary>
    public static bool Hand(string path, IReadOnlyList<string> args)
    {
        using var end = Connect(path);
        if (end is null || !end.WriteNow(LinkFrame.Launch(args)))
        {
            return false;
        }

        end.Hangs();
        return true;
    }

    /// <summary>
    /// Takes each connection of a trusted peer until the listener closes, each served on the thread pool; one of another
    /// program is closed unread, and told to <paramref name="refused"/>.
    /// </summary>
    public static async Task AcceptAsync(Socket listener, Func<LinkConnection, Task> serve, Action refused, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            Socket accepted;
            try
            {
                accepted = await listener.AcceptAsync(stop).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or OperationCanceledException)
            {
                return;
            }

            if (!Trusted(accepted))
            {
                accepted.Dispose();
                refused();
                continue;
            }

#pragma warning disable CA2000 // The connection's server disposes it once its peer leaves.
            _ = serve(new LinkConnection(accepted));
#pragma warning restore CA2000
        }
    }

    // The peer is the person, as for the sensors' socket, and runs this very program, as the kernel tells its process by
    // the audit token it connected with: a pid could name another program once the peer's process ran another.
    private static bool Trusted(Socket socket)
    {
        if (PeerCredentials.UserOf(socket) != User.Id)
        {
            return false;
        }

        Span<byte> token = stackalloc byte[AuditToken];
        try
        {
            return socket.GetRawSocketOption(SolLocal, LocalPeerToken, token) == token.Length && Own is not null && ProgramOf(token) == Own;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    // The program the process of an audit token runs, every link followed, or null for one gone.
    private static unsafe string? ProgramOf(ReadOnlySpan<byte> token)
    {
        byte* buffer = stackalloc byte[PathMax];
        int length;
        fixed (byte* audit = token)
        {
            length = TokenPath(audit, buffer, PathMax);
        }

        return length > 0 ? Paths.Real(Encoding.UTF8.GetString(buffer, length)) : null;
    }

    [LibraryImport(Library, EntryPoint = "proc_pidpath_audittoken")]
    private static unsafe partial int TokenPath(byte* token, byte* buffer, uint size);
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

    /// <summary>The next frame, or null once the other end closed or wrote what is no frame.</summary>
    public async Task<LinkFrame?> ReadAsync(CancellationToken stop)
    {
        var header = new byte[Header];
        try
        {
            await _stream.ReadExactlyAsync(header, stop).ConfigureAwait(false);
            var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(2));
            if (length is < 0 or > MostPayload || header[0] > (byte)LinkKind.Rest)
            {
                return null;
            }

            var payload = new byte[length];
            await _stream.ReadExactlyAsync(payload, stop).ConfigureAwait(false);
            return new LinkFrame((LinkKind)header[0], header[1] != 0, payload);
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
