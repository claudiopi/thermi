using System.Text;
using Thermi.Core.Fans;

namespace Thermi.App.Fans;

/// <summary>
/// The window's side of the fans' door, Windows' pipe or Linux's socket: each message on a connection of its own, answered
/// with a line, so nothing is held between the page's asks. A service that does not answer within <see cref="Wait"/> gave none.
/// </summary>
public sealed class FansClient(Func<CancellationToken, Task<Stream>> connect, TimeProvider time)
{
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    /// <summary>The service's answer to <paramref name="message"/>, or null where it gave none.</summary>
    public async Task<FanView?> AskAsync(FanMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var waited = new CancellationTokenSource(Wait, time);
        try
        {
            await using var stream = await connect(waited.Token);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(message.Write() + "\n"), waited.Token);
            await stream.FlushAsync(waited.Token);
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 4096, leaveOpen: true);
            return await reader.ReadLineAsync(waited.Token) is { } line ? FanView.Read(line) : null;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException or UnauthorizedAccessException
            or System.Net.Sockets.SocketException)
        {
            return null;
        }
    }
}
