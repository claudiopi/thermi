using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Thermi.Sensors.Linux.Frames;

/// <summary>
/// The process at the other end of a frames' connection, held by its pidfd, which the kernel gives the socket's peer
/// (<c>SO_PEERPIDFD</c>, Linux 6.5 on): its id is the kernel's word, and once it ends the pidfd says so, so a connection
/// passed to another process, or a process id reused, counts for no one else.
/// </summary>
internal sealed class PeerProcess : IDisposable
{
    private const int SolSocket = 1;
    private const int SoPeerPidfd = 77;

    private readonly SafeFileHandle _pidfd;
    private readonly string _info;

    private PeerProcess(SafeFileHandle pidfd, string info, int id)
    {
        _pidfd = pidfd;
        _info = info;
        Id = id;
    }

    public int Id { get; }

    /// <summary>The peer of <paramref name="socket"/>, or null where the kernel gives no pidfd, or its process has ended.</summary>
    public static PeerProcess? Of(Socket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        Span<byte> handle = stackalloc byte[sizeof(int)];
        try
        {
            if (socket.GetRawSocketOption(SolSocket, SoPeerPidfd, handle) != handle.Length)
            {
                return null;
            }
        }
        catch (SocketException)
        {
            return null;
        }

        var descriptor = MemoryMarshal.Read<int>(handle);
        var pidfd = new SafeFileHandle(descriptor, ownsHandle: true);
        var info = $"/proc/self/fdinfo/{descriptor.ToString(CultureInfo.InvariantCulture)}";
        if (Running(info) is not { } id)
        {
            pidfd.Dispose();
            return null;
        }

        return new PeerProcess(pidfd, info, id);
    }

    /// <summary>Whether the process still runs, as its pidfd's information tells, with -1 once it ended.</summary>
    public bool Alive => Running(_info) is not null;

    public void Dispose() => _pidfd.Dispose();

    private static int? Running(string info)
    {
        try
        {
            return File.ReadLines(info).FirstOrDefault(line => line.StartsWith("Pid:", StringComparison.Ordinal)) is { } line
                && int.TryParse(line.AsSpan(4).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id) && id > 0
                ? id
                : null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
