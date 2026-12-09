using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace Thermi.Sensors.Linux.Serving;

/// <summary>
/// What systemd hands its service: the sockets its socket unit listens on, which <see cref="SocketServer"/> and the fans'
/// door serve, and the socket it hears the service's notices on, as its watchdog's.
/// </summary>
internal static class Systemd
{
    // The first socket systemd hands a service, after standard input, output and error.
    private const int FirstHanded = 3;

    /// <summary>The fans' socket's name, beside the sensors' in the folder the socket unit makes.</summary>
    public const string FansSocket = "fans.sock";

    /// <summary>Whether a socket systemd handed is the fans' door, by the path it listens on.</summary>
    public static bool IsFans(Socket socket) =>
        socket.LocalEndPoint is UnixDomainSocketEndPoint endPoint && endPoint.ToString().EndsWith("/" + FansSocket, StringComparison.Ordinal);

    /// <summary>The sockets systemd listens on and handed this process, the sensors' and the fans'; none when it handed none.</summary>
    public static IReadOnlyList<Socket> Sockets() =>
        Environment.GetEnvironmentVariable("LISTEN_PID") == Environment.ProcessId.ToString(CultureInfo.InvariantCulture)
            && int.TryParse(Environment.GetEnvironmentVariable("LISTEN_FDS"), NumberStyles.None, CultureInfo.InvariantCulture, out var handed)
            && handed is >= 1 and <= 2
#pragma warning disable CA2000 // Each socket owns its handle, and disposes it with itself.
            ? [.. Enumerable.Range(FirstHanded, handed).Select(handle => new Socket(new SafeSocketHandle(handle, ownsHandle: true)))]
#pragma warning restore CA2000
            : [];

    /// <summary>
    /// Tells systemd a state, as <c>WATCHDOG=1</c>, on the socket its environment names; nothing where it names none, as
    /// outside a unit that asks for a watchdog.
    /// </summary>
    public static void Notify(string state)
    {
        if (Environment.GetEnvironmentVariable("NOTIFY_SOCKET") is not { Length: > 1 } path)
        {
            return;
        }

        // An abstract socket's name starts with @, which its address holds as a zero.
        var endPoint = new UnixDomainSocketEndPoint(path[0] == '@' ? "\0" + path[1..] : path);
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Dgram, ProtocolType.Unspecified);
            socket.SendTo(Encoding.ASCII.GetBytes(state), endPoint);
        }
        catch (SocketException)
        {
            // A notice lost is the watchdog's to judge: it restarts a service that stays silent.
        }
    }
}
