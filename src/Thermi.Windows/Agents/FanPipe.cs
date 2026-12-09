using System.IO.Pipes;
using System.Security.Principal;
using Thermi.Core.Fans;
using Thermi.Core.Pipe;
using Thermi.Windows.Overlay;

namespace Thermi.Windows.Agents;

/// <summary>
/// A client of the service's fans door, the pipe <paramref name="name"/> (<see cref="FanDoor"/>), read only where its owner
/// is <paramref name="trusted"/>, SYSTEM or an administrator unless told otherwise, as the sensors' pipe is: any local user
/// could make a pipe of its name while the service restarts.
/// </summary>
internal sealed class FanPipe(string name = FanDoor.PipeName, Func<SecurityIdentifier?, bool>? trusted = null)
{
    // As long as the sensors' pipe gets to answer.
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private readonly Func<SecurityIdentifier?, bool> _trusted = trusted ?? SensorClient.IsTrustedOwner;

    /// <summary>The door's answer to <paramref name="message"/>, or null where no trusted door answered in time.</summary>
    public async Task<FanDoorAnswer?> AskAsync(FanMessage message, TimeProvider time, CancellationToken stop)
    {
        // Identification: the service learns who asks, as it judges a network logon by its token, but never acts as this user.
        await using var pipe = new NamedPipeClientStream(
            ".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        using var timeout = new CancellationTokenSource(Wait, time);
        using var asking = CancellationTokenSource.CreateLinkedTokenSource(stop, timeout.Token);
        try
        {
            await pipe.ConnectAsync(Timeout.Infinite, asking.Token);
            return _trusted(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier)
                ? await FanDoor.AskAsync(pipe, message, asking.Token)
                : null;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !stop.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
