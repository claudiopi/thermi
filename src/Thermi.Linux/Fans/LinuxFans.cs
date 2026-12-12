using Thermi.App.Fans;
using Thermi.App.Sensors;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Pipe;
using Thermi.Linux.Agents;
using Thermi.Linux.Sensors;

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

    private readonly FansClient _client = new(cancel => ConnectAsync(time, cancel), time);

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
        FanSwitchAsk.Take => "take",
        FanSwitchAsk.GiveBack => "give-back",
        _ => throw new ArgumentOutOfRangeException(nameof(ask), ask, "No such change of the fans' switch."),
    };

    // Trusted as the sensors' socket is: anyone may listen at a path they can write while the service is stopped.
    private static async Task<Stream> ConnectAsync(TimeProvider time, CancellationToken cancel)
    {
        var (connection, ours) = await SensorReader.ConnectAsync(FanDoor.SocketPath, SocketFeed.IsService, time, cancel);
        if (!ours)
        {
            await connection.DisposeAsync();
            throw new UnauthorizedAccessException("The fans' socket belongs to another program, not to thermi's sensor service.");
        }

        return connection;
    }
}
