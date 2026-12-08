using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Thermi.Core.Pipe;
using Thermi.Linux.Sensors;

namespace Thermi.Linux.Frames;

/// <summary>
/// The apps' windows of a compositor that tells them over an IPC socket of its own, as Sway and Hyprland do, which only the
/// person's own compositor may serve. Each ask has a second, and what fails or answers late leaves no windows, logged as it
/// starts to.
/// </summary>
internal abstract partial class SocketApps(UnixDomainSocketEndPoint socket, AppProcesses processes, TimeProvider time, ILogger log)
    : AskedApps(processes)
{
    /// <summary>The longest answer read, past which a compositor's answer is taken for none.</summary>
    protected const int LongestAnswer = 1024 * 1024;

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(1);

    private readonly uint? _user = SocketFeed.OwnUserId();
    private bool _failed;

    protected abstract string Desktop { get; }

    /// <summary>A path longer than a Unix socket's address holds, which no compositor could have made, is none.</summary>
    protected static UnixDomainSocketEndPoint? EndPoint(string path)
    {
        try
        {
            return new UnixDomainSocketEndPoint(path);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // Off the main loop, as each answer is read and parsed.
    protected internal sealed override Task<IReadOnlyList<ToldWindow>> AskAsync() => Task.Run(ToldAsync);

    /// <summary>The windows the compositor tells, asked on sockets <paramref name="connect"/> opens to it.</summary>
    protected abstract Task<ToldWindow[]> TellAsync(Func<Task<Socket>> connect, CancellationToken late);

    private async Task<IReadOnlyList<ToldWindow>> ToldAsync()
    {
        try
        {
            using var late = new CancellationTokenSource(Wait, time);
            var windows = await TellAsync(() => ConnectAsync(late.Token), late.Token);
            _failed = false;
            return windows;
        }
        catch (Exception ex) when (ex is SocketException or IOException or System.Text.Json.JsonException or InvalidOperationException
            or KeyNotFoundException or FormatException or OperationCanceledException)
        {
            if (!_failed)
            {
                _failed = true;
                LogNoWindows(log, Desktop, ex.Message);
            }

            return [];
        }
    }

    private async Task<Socket> ConnectAsync(CancellationToken late)
    {
        var connected = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await connected.ConnectAsync(socket, late);
            return PeerCredentials.UserOf(connected) is { } user && user == _user ? connected : throw new IOException("Another user serves the socket.");
        }
        catch
        {
            connected.Dispose();
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Desktop} tells no windows, so no game shows in front: {Reason}")]
    private static partial void LogNoWindows(ILogger log, string desktop, string reason);
}
