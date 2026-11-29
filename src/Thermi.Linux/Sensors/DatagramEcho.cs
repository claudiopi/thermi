using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Thermi.App.Ping;
using Thermi.Core.Ping;

namespace Thermi.Linux.Sensors;

/// <summary>
/// The ping on Linux: an ICMP echo over a datagram socket, which the kernel opens with no rights for a user whose group
/// <c>net.ipv4.ping_group_range</c> admits, and writes the echo's identifier and checksum of. .NET's own ping would start
/// the setuid ping program each second instead, which thermi never runs (<c>docs/adr/0020-ping.md</c>), so a socket the
/// kernel refuses is a ping this user may not send. The kernel hands the socket the replies to its identifier from any
/// host, so a reply counts only from the host the echo went to, with its sequence number; and with IP_RECVERR its receive
/// fails when a router or the host says the host or its network cannot be reached, which reads as Windows' ping tells it.
/// </summary>
/// <param name="time">The clock of the echo's round trip.</param>
internal sealed class DatagramEcho(TimeProvider time) : IEcho
{
    // The request's 8 bytes of header, then as many of payload as Windows' ping sends.
    private const int Size = 8 + 32;

    // IP_RECVERR at SOL_IP, and IPV6_RECVERR at SOL_IPV6, as Linux's headers number them.
    private const int SolIp = 0;
    private const int IpRecvErr = 11;
    private const int SolIpv6 = 41;
    private const int Ipv6RecvErr = 25;

    private ushort _sequence;

    public bool NetworkUp() => NetworkInterface.GetIsNetworkAvailable();

    // The reader's stop already holds its second, which bounds the name's lookup, the send and the wait alike.
    public async Task<(IPStatus Status, long RoundTrip)> SendAsync(string host, TimeSpan timeout, CancellationToken stop)
    {
        try
        {
            var address = await AddressOf(host, stop);
            using var socket = Open(address.AddressFamily);
            TellErrors(socket);
            await socket.ConnectAsync(new IPEndPoint(address, 0), stop);
            var request = Request(address.AddressFamily, ++_sequence);
            var sent = time.GetTimestamp();
            _ = await socket.SendAsync(request, stop);
            return await ReplyAsync(socket, address, request, sent, stop);
        }
        catch (SocketException error)
        {
            // Here only what failed on this PC, as a network unreachable from it, or a name no resolver knows.
            throw new PingException("The echo could not go out.", error);
        }
    }

    // What the receive fails with is a router's word, or the host's, which Windows' ping tells as a status of the echo.
    private async Task<(IPStatus Status, long RoundTrip)> ReplyAsync(Socket socket, IPAddress host, byte[] request, long sent, CancellationToken stop)
    {
        var reply = new byte[1500];
        var any = new IPEndPoint(host.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
        try
        {
            while (true)
            {
                var got = await socket.ReceiveFromAsync(reply, any, stop);
                if (got.RemoteEndPoint is IPEndPoint { Address: var from } && from.Equals(host) && IsReply(reply.AsSpan(0, got.ReceivedBytes), request))
                {
                    return (IPStatus.Success, (long)time.GetElapsedTime(sent).TotalMilliseconds);
                }
            }
        }
        catch (SocketException error) when (error.SocketErrorCode is SocketError.NetworkUnreachable or SocketError.HostUnreachable)
        {
            return (error.SocketErrorCode == SocketError.NetworkUnreachable ? IPStatus.DestinationNetworkUnreachable : IPStatus.DestinationHostUnreachable, 0);
        }
    }

    // The kernel refuses the socket to a user its ping range leaves out, and a sandbox may refuse it to any; anything else
    // the socket fails with reads as any other failure to send.
    private static Socket Open(AddressFamily family)
    {
        try
        {
            return new Socket(family, SocketType.Dgram, family == AddressFamily.InterNetworkV6 ? ProtocolType.IcmpV6 : ProtocolType.Icmp);
        }
        catch (SocketException error) when (error.SocketErrorCode == SocketError.AccessDenied)
        {
            throw new UnauthorizedAccessException("The system lets this user open no ping socket, and thermi never starts the ping program.", error);
        }
    }

    // Without IP_RECVERR, or IPV6_RECVERR, the kernel drops what a router says of the host, and the echo only times out.
    private static void TellErrors(Socket socket)
    {
        var v6 = socket.AddressFamily == AddressFamily.InterNetworkV6;
        socket.SetRawSocketOption(v6 ? SolIpv6 : SolIp, v6 ? Ipv6RecvErr : IpRecvErr, BitConverter.GetBytes(1));
    }

    // An address as it is, or a name's first that is one host's, an IPv4 one before any other.
    private static async Task<IPAddress> AddressOf(string host, CancellationToken stop)
    {
        if (IPAddress.TryParse(host, out var address))
        {
            return address;
        }

        var found = (await Dns.GetHostAddressesAsync(host, stop)).Where(each => !PingSensors.IsMulticast(each)).ToList();
        return found.FirstOrDefault(each => each.AddressFamily == AddressFamily.InterNetwork) ?? found.FirstOrDefault()
            ?? throw new SocketException((int)SocketError.HostNotFound);
    }

    // An echo request's type and sequence number; the rest of its header is the kernel's to write.
    private static byte[] Request(AddressFamily family, ushort sequence)
    {
        var request = new byte[Size];
        (request[0], request[6], request[7]) = (family == AddressFamily.InterNetworkV6 ? (byte)128 : (byte)8, (byte)(sequence >> 8), (byte)sequence);
        return request;
    }

    // The reply to the request: an echo reply, ICMPv6's 129 or ICMP's 0, with its sequence number.
    private static bool IsReply(ReadOnlySpan<byte> got, byte[] request) =>
        got.Length >= 8 && got[0] == (request[0] == 128 ? 129 : 0) && got[6] == request[6] && got[7] == request[7];
}
