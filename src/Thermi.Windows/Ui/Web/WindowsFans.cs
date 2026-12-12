using System.IO.Pipes;
using System.Security.Principal;
using Thermi.App.Fans;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Pipe;
using Thermi.Windows.Commands;
using Thermi.Windows.Install;
using Thermi.Windows.Overlay;

namespace Thermi.Windows.Ui.Web;

/// <summary>
/// The fans on Windows: the sensor service's pipe, which a per-user install's host never serves, and the elevated mode's
/// verbs behind UAC, which write the switch under the install's key and tell the service.
/// </summary>
internal sealed class WindowsFans(Func<string, Task<int?>> elevate, TimeProvider time) : IFans
{
    private readonly FansClient _client = new(cancel => ConnectAsync(FanDoor.PipeName, SensorClient.IsTrustedOwner, cancel), time);

    public FansBlocked? Blocked => SensorPipes.PerUser ? FansBlocked.PerUserInstall : null;

    public bool OffersDriver => true;

    public Task<FanView?> AskAsync(FanMessage message) => _client.AskAsync(message);

    public async Task<FanSwitchAnswer> SwitchAsync(FanSwitchAsk ask)
    {
        var verb = ask switch
        {
            FanSwitchAsk.On => FanVerbs.On,
            FanSwitchAsk.Off => FanVerbs.Off,
            FanSwitchAsk.Calibrate => FanVerbs.Calibrate,
            FanSwitchAsk.Take => FanVerbs.Take,
            FanSwitchAsk.GiveBack => FanVerbs.GiveBack,
            _ => throw new ArgumentOutOfRangeException(nameof(ask), ask, "No such change of the fans' switch."),
        };

        // Starting a process behind UAC blocks its caller until the prompt closes, so it runs off the window's thread.
        return await Task.Run(() => elevate(verb)) switch
        {
            null => FanSwitchAnswer.Refused,
            0 => FanSwitchAnswer.Done,
            _ => FanSwitchAnswer.Failed,
        };
    }

    /// <summary>
    /// The service's fans door, made and trusted as the sensors' pipe is (<see cref="SensorClient.IsTrustedOwner"/>): any
    /// local user could make a pipe of its name while the service restarts, so one owned by anyone else is refused.
    /// </summary>
    private static async Task<Stream> ConnectAsync(string name, Func<SecurityIdentifier?, bool> trusted, CancellationToken cancel)
    {
        // Identification: the service learns who asks, as it judges a network logon by its token, but never acts as this user.
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(cancel);
            return trusted(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier)
                ? pipe
                : throw new UnauthorizedAccessException("The fans' pipe belongs to another program, not to thermi's sensor service.");
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }
}
