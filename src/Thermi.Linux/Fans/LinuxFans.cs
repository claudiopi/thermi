using System.Net.Sockets;
using Thermi.App.Fans;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Pipe;
using Thermi.Linux.Agents;

namespace Thermi.Linux.Fans;

/// <summary>
/// The fans on Linux: the sensor service's socket of the fans, and <c>thermi-sensors fans</c> behind polkit's prompt,
/// which only an administrator passes (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md).
/// </summary>
internal sealed class LinuxFans(TimeProvider time) : IFans
{
    private const string Pkexec = "/usr/bin/pkexec";
    private const string Sensors = "/usr/lib/thermi/thermi-sensors";

    // pkexec's exits when the person dismissed its prompt, or was not authorized.
    private const int Dismissed = 126;
    private const int NotAuthorized = 127;

    private readonly FansClient _client = new(ConnectAsync, time);

    public FansBlocked? Blocked => null;

    public Task<FanView?> AskAsync(FanMessage message) => _client.AskAsync(message);

    // Unbounded: polkit's prompt waits on the person, as long as they take.
    public async Task<FanSwitchAnswer> SwitchAsync(FanSwitchAsk ask) =>
        await SystemProgram.RunAsync(Pkexec, [Sensors, "fans", Verb(ask)], CancellationToken.None) switch
        {
            0 => FanSwitchAnswer.Done,
            Dismissed or NotAuthorized => FanSwitchAnswer.Refused,
            _ => FanSwitchAnswer.Failed,
        };

    private static string Verb(FanSwitchAsk ask) => ask switch
    {
        FanSwitchAsk.On => "on",
        FanSwitchAsk.Off => "off",
        FanSwitchAsk.Calibrate => "calibrate",
        _ => throw new ArgumentOutOfRangeException(nameof(ask), ask, "No such change of the fans' switch."),
    };

    private static async Task<Stream> ConnectAsync(CancellationToken cancel)
    {
#pragma warning disable CA2000 // The stream owns the socket once it connects, and a socket that fails is disposed below.
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
#pragma warning restore CA2000
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(FanDoor.SocketPath), cancel);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
