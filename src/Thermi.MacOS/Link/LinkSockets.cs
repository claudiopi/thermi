using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Thermi.Core.Pipe;
using Thermi.MacOS.Cli.Native;

namespace Thermi.MacOS.Link;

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
