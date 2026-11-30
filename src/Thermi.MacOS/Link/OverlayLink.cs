using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Thermi.Core.Messages;

namespace Thermi.MacOS.Link;

/// <summary>
/// The window's side of its link with the overlay on a Mac: a connection to the overlay's socket, kept while the window
/// runs, over which it tells what it edits and hears what the overlay picks; tried again every two seconds while no overlay
/// answers, as one may start later. A second start of <c>thermi settings</c> while no overlay runs reaches the window on a
/// socket of its own.
/// </summary>
internal sealed partial class OverlayLink : IDisposable
{
    private static readonly TimeSpan Again = TimeSpan.FromSeconds(2);

    private readonly ILogger _log;
    private readonly Action<Action> _post;
    private readonly CancellationTokenSource _stop = new();
    private readonly ITimer _connect;
    private Socket? _listener;
    private LinkConnection? _overlay;
    private int _connecting;

    public OverlayLink(TimeProvider time, Action<Action> post, ILogger log)
    {
        (_post, _log) = (post, log);
        _connect = time.CreateTimer(_ => Connect(), null, Timeout.InfiniteTimeSpan, Again);
    }

    /// <summary>The overlay connected or ended, on AppKit's thread.</summary>
    public Action Changed { get; set; } = () => { };

    /// <summary>A message of the overlay's, and whether the window may come in front for it, on AppKit's thread.</summary>
    public Action<WindowMessage, bool> Received { get; set; } = (_, _) => { };

    /// <summary>A second start's arguments, on AppKit's thread.</summary>
    public Action<IReadOnlyList<string>> Launched { get; set; } = _ => { };

    public bool Running => Volatile.Read(ref _overlay) is not null;

    public void Start()
    {
        try
        {
            _listener = LinkSockets.Listen(LinkSockets.WindowPath);
            _ = LinkSockets.AcceptAsync(_listener, ServeAsync, () => Refused(_log), _stop.Token);
        }
        catch (Exception ex) when (ex is SocketException or IOException or UnauthorizedAccessException)
        {
            NotListening(_log, LinkSockets.WindowPath, ex);
        }

        _connect.Change(TimeSpan.Zero, Again);
    }

    /// <summary>Tells the running overlay <paramref name="message"/>, after what was told before; none runs, none hears it.</summary>
    public void Send(WindowMessage message) => Volatile.Read(ref _overlay)?.Write(new LinkFrame(LinkKind.Message, false, WindowMessages.Encode(message)));

    /// <summary>The window's "Exit thermi", written before this returns, as the window closes next.</summary>
    public void Quit() => Volatile.Read(ref _overlay)?.WriteNow(new LinkFrame(LinkKind.Quit, false, []));

    public void Dispose()
    {
        _connect.Dispose();
        _stop.Cancel();
        _listener?.Dispose();
        Volatile.Read(ref _overlay)?.Dispose();
        _stop.Dispose();
    }

    // On the timer's thread, one at a time: the window says it is the window, then asks for the ten minutes of history.
    private void Connect()
    {
        if (Running || Interlocked.Exchange(ref _connecting, 1) == 1)
        {
            return;
        }

        try
        {
#pragma warning disable CA2000 // Kept as the link's connection, which its reader disposes once the overlay leaves.
            if (LinkSockets.Connect(LinkSockets.OverlayPath) is not { } overlay)
#pragma warning restore CA2000
            {
                return;
            }

            overlay.Write(new LinkFrame(LinkKind.Hello, false, []));
            overlay.Write(new LinkFrame(LinkKind.Message, false, WindowMessages.Encode(new HistoryAsked())));
            Volatile.Write(ref _overlay, overlay);
            _post(Changed);
            _ = ReadAsync(overlay);
        }
        finally
        {
            Volatile.Write(ref _connecting, 0);
        }
    }

    private async Task ReadAsync(LinkConnection overlay)
    {
        var stop = _stop.Token;
        while (await overlay.ReadAsync(stop).ConfigureAwait(false) is { } frame)
        {
            if (frame.Kind == LinkKind.Message && WindowMessages.Decode(frame.Payload) is { } message)
            {
                _post(() => Received(message, frame.Front));
            }
        }

        Interlocked.CompareExchange(ref _overlay, null, overlay);
        overlay.Dispose();
        _post(Changed);
    }

    private async Task ServeAsync(LinkConnection second)
    {
        using (second)
        {
            if (await second.ReadAsync(_stop.Token).ConfigureAwait(false) is { Kind: LinkKind.Launch } frame)
            {
                var args = frame.Args;
                _post(() => Launched(args));
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The settings window does not listen for a second start on {Path}")]
    private static partial void NotListening(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A program not thermi's connected to the window's link: it is not heard")]
    private static partial void Refused(ILogger logger);
}
