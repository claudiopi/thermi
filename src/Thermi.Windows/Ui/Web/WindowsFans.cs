using System.IO.Pipes;
using Thermi.App.Fans;
using Thermi.Core.Fans;
using Thermi.Core.Fans.Page;
using Thermi.Core.Pipe;
using Thermi.Windows.Commands;
using Thermi.Windows.Install;

namespace Thermi.Windows.Ui.Web;

/// <summary>
/// The fans on Windows: the sensor service's pipe, which a per-user install's host never serves, and the elevated mode's
/// verbs behind UAC, which write the switch under the install's key and tell the service.
/// </summary>
internal sealed class WindowsFans(Func<string, Task<int?>> elevate, TimeProvider time) : IFans
{
    private readonly FansClient _client = new(ConnectAsync, time);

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

    private static async Task<Stream> ConnectAsync(CancellationToken cancel)
    {
        var pipe = new NamedPipeClientStream(".", FanDoor.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(cancel);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }
}
