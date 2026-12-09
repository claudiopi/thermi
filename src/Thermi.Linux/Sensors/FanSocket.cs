using System.Net.Sockets;
using Thermi.Core.Fans;
using Thermi.Core.Pipe;

namespace Thermi.Linux.Sensors;

/// <summary>
/// A client of the service's fans door, its socket at <paramref name="path"/> (<see cref="FanDoor"/>), read only where the
/// kernel says, by <c>SO_PEERCRED</c>, that root or the service's user listens on it, as the sensors' socket is.
/// </summary>
internal sealed class FanSocket(string path = FanDoor.SocketPath)
{
    // As long as the sensors' socket gets to answer.
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    /// <summary>The door's answer to <paramref name="message"/>, or null where no trusted door answered in time.</summary>
    public async Task<FanDoorAnswer?> AskAsync(FanMessage message, TimeProvider time, CancellationToken stop)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        using var timeout = new CancellationTokenSource(Wait, time);
        using var asking = CancellationTokenSource.CreateLinkedTokenSource(stop, timeout.Token);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), asking.Token);
            if (!SocketFeed.ServesAsService(PeerCredentials.UserOf(socket)))
            {
                return null;
            }

            await using var connection = new NetworkStream(socket, ownsSocket: false);
            return await FanDoor.AskAsync(connection, message, asking.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !stop.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return null;
        }
    }
}
