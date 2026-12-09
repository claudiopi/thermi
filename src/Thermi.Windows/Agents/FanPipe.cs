using System.IO.Pipes;
using System.Security.Principal;
using Thermi.Core.Fans;
using Thermi.Core.Pipe;
using Thermi.Windows.Overlay;

namespace Thermi.Windows.Agents;

/// <summary>
/// A client of the service's fans door, its pipe (<see cref="FanDoor"/>), read only where SYSTEM or an administrator made
/// it, as the sensors' pipe is: any local user could make a pipe of its name while the service restarts.
/// </summary>
internal static class FanPipe
{
    // As long as the sensors' pipe gets to answer.
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    /// <summary>The door's answer to <paramref name="message"/>, or null where no trusted door answered in time.</summary>
    public static async Task<FanDoorAnswer?> AskAsync(FanMessage message, TimeProvider time, CancellationToken stop)
    {
        // Identification: the service learns who asks, as it judges a network logon by its token, but never acts as this user.
        await using var pipe = new NamedPipeClientStream(
            ".", FanDoor.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        using var timeout = new CancellationTokenSource(Wait, time);
        using var asking = CancellationTokenSource.CreateLinkedTokenSource(stop, timeout.Token);
        try
        {
            await pipe.ConnectAsync(Timeout.Infinite, asking.Token);
            return SensorClient.IsTrustedOwner(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier)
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
