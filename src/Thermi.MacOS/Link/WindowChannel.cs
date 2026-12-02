using System.Collections.Concurrent;
using System.CommandLine;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.App.Link;
using Thermi.App.Logging;
using Thermi.Cli.Commands;
using Thermi.Core.Messages;

namespace Thermi.MacOS.Link;

/// <summary>
/// The overlay's side of its link with the settings window on a Mac: App's <see cref="OverlayEnd"/> decides what is told,
/// and this carries it. The window runs while its connection to the overlay's socket is open; a second start of
/// <c>thermi settings</c> asks here for the window, which opens as a process of its own, its standard error passed on as the
/// overlay's, so one reader hears both under <c>--trace</c>. A start of <c>thermi show</c> or <c>thermi hide</c>, or the app
/// opened again, asks what <see cref="Asked"/> does.
/// </summary>
internal sealed partial class WindowChannel : IWindowChannel, IDisposable
{
    // The window's last lines of its standard error its log keeps when it dies, and how long thermi waits for them past its end.
    private const int SaidLines = 40;
    private static readonly TimeSpan Drained = TimeSpan.FromSeconds(1);

    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly bool _traced;
    private readonly Action<Action> _post;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _told = new();
    private Socket? _listener;
    private LinkConnection? _window;
    private long _hotkeys = Core.Hotkeys.Status(null, Core.HotkeyFailures.None);

    public WindowChannel(ILogger log, TimeProvider time, bool traced, Action<Action> post)
    {
        (_log, _time, _traced, _post) = (log, time, traced, post);
    }

    /// <summary>The window connected or left, on AppKit's thread.</summary>
    public Action Changed { get; set; } = () => { };

    /// <summary>A message of the window's, on AppKit's thread.</summary>
    public Action<WindowMessage> Heard { get; set; } = _ => { };

    /// <summary>A start's ask that thermi's menu answers, on AppKit's thread.</summary>
    public Action<LaunchAsk> Asked { get; set; } = _ => { };

    /// <summary>The window's "Exit thermi", on AppKit's thread.</summary>
    public Action Quit { get; set; } = () => { };

    /// <summary>The window could not start, or ended with an error, on AppKit's thread.</summary>
    public Action Failed { get; set; } = () => { };

    /// <summary>
    /// The window's ask that the hotkeys rest while a hotkey's row records, so its keys reach the window, or are taken
    /// again, on AppKit's thread; a window that leaves takes them again, as one that dies while recording never asks.
    /// </summary>
    public Action<bool> Rest { get; set; } = _ => { };

    /// <summary>Listens for the window and for starts that ask for it.</summary>
    public void Listen()
    {
        try
        {
            _listener = LinkSockets.Listen(LinkSockets.OverlayPath);
        }
        catch (Exception ex) when (ex is SocketException or IOException or UnauthorizedAccessException)
        {
            NotListening(_log, LinkSockets.OverlayPath, ex);
            return;
        }

        _ = LinkSockets.AcceptAsync(_listener, ServeAsync, () => Refused(_log), _stop.Token);
    }

    public bool WindowOpen() => Volatile.Read(ref _window) is not null;

    public bool Send(WindowMessage message, bool front) =>
        Volatile.Read(ref _window) is { } window && window.Write(new LinkFrame(LinkKind.Message, front, WindowMessages.Encode(message)));

    /// <summary>
    /// Which hotkeys the overlay could not take, as <see cref="Core.Hotkeys.Status"/> says it, told to the open window and to
    /// each that connects, which reads the overlay as running once told.
    /// </summary>
    public void TellHotkeys(long status)
    {
        lock (_told)
        {
            _hotkeys = status;
            Volatile.Read(ref _window)?.Write(LinkFrame.Hotkeys(status));
        }
    }

    public void Open(int overlay, string? item, bool sizeRow, bool welcome)
    {
        List<string> args = ["settings", ThermiCommandLine.OverlayOption, $"{overlay + 1}"];
        args.AddRange(item is null ? [] : [ThermiCommandLine.ItemOption, item]);
        args.AddRange(sizeRow ? [ThermiCommandLine.SizeOption] : []);
        args.AddRange(welcome ? [ThermiCommandLine.WelcomeOption] : []);
        Start(args);
    }

    /// <summary>
    /// The app opened again from the Finder, the Dock, Launchpad or Spotlight while the overlay runs: Launch Services hands it
    /// to the running app, which does what a plain start of thermi does while it runs.
    /// </summary>
    public void Reopened() => _post(() => Asked(LaunchAsk.Open));

    public void Dispose()
    {
        _stop.Cancel();
        _listener?.Dispose();
        Volatile.Read(ref _window)?.Dispose();
        _stop.Dispose();
    }

    // A start's request: the open window picks its overlay and item, or comes in front; with none, it opens on them.
    private void Launched(IReadOnlyList<string> args)
    {
        var request = ThermiCommandLine.Parse(args, new Dictionary<Command, Func<ParseResult, IThermiRequest>>(), _ => [], door: false, out _);
        if (request is OverlayRequest start)
        {
            Asked(start.Ask);
        }

        if (request is not SettingsRequest asked)
        {
            return;
        }

        WindowMessage ask = asked.Overlay > 0
            ? new Select(asked.Overlay, asked.Item, asked.SizeRow ? SelectHow.Size : SelectHow.DoubleClick)
            : new Raise(0, null);
        if (asked.Welcome || !Send(ask, front: true))
        {
            Start(args);
        }
    }

    private async Task ServeAsync(LinkConnection connection)
    {
        using (connection)
        {
            var stop = _stop.Token;
            var isWindow = false;
            while (await connection.ReadAsync(stop).ConfigureAwait(false) is { } frame)
            {
                isWindow = Serve(connection, frame, isWindow);
            }

            if (isWindow && Interlocked.CompareExchange(ref _window, null, connection) == connection)
            {
                _post(() => Rest(false));
                _post(Changed);
            }
        }
    }

    // One frame of a connection, which is the window's once it said hello: whether it is now.
    private bool Serve(LinkConnection connection, LinkFrame frame, bool isWindow)
    {
        switch (frame.Kind)
        {
            case LinkKind.Hello:
                Hello(connection);
                return true;
            case LinkKind.Message when isWindow && WindowMessages.Decode(frame.Payload) is { } message:
                _post(() => Heard(message));
                break;
            case LinkKind.Launch:
                var args = frame.Args;
                _post(() => Launched(args));
                break;
            case LinkKind.Quit when isWindow:
                _post(Quit);
                break;
            case LinkKind.Rest when isWindow:
                var rest = frame.Payload is [1];
                _post(() => Rest(rest));
                break;
            case LinkKind.Message:
            case LinkKind.Quit:
            case LinkKind.Rest:
            case LinkKind.Hotkeys:
                break;
            default:
                break;
        }

        return isWindow;
    }

    // The window's own connection, which hears at once which hotkeys the overlay could not take.
    private void Hello(LinkConnection window)
    {
        lock (_told)
        {
            Interlocked.Exchange(ref _window, window)?.Dispose();
            window.Write(LinkFrame.Hotkeys(_hotkeys));
        }

        _post(Changed);
    }

    // The window under --trace too when the overlay runs under it, as the window's events are what the tests wait for.
    private void Start(IReadOnlyList<string> args)
    {
        List<string> asked = [.. args];
        if (_traced && !asked.Contains(ThermiCommandLine.TraceOption))
        {
            asked.Add(ThermiCommandLine.TraceOption);
        }

        _ = WindowAsync(asked);
    }

    // A window that dies, as it opens or later, logs what it last wrote on its standard error into its own log.
    private async Task WindowAsync(IReadOnlyList<string> args)
    {
        var program = Environment.ProcessPath ?? "thermi";
        Process? started;
        try
        {
            var start = new ProcessStartInfo(program, args) { UseShellExecute = false, RedirectStandardError = true };
            start.Environment[LinkSockets.Started] = "1";
            started = Process.Start(start);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            StartFailed(_log, program, ex);
            _post(Failed);
            return;
        }

        if (started is null)
        {
            return;
        }

        using var window = started;
        var said = new ConcurrentQueue<string>();
        var reading = PassOnAsync(window.StandardError, said);
        await window.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await reading.WaitAsync(Drained, _time, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            // What it said by then is enough to say why.
        }

        if (window.ExitCode != 0)
        {
            WindowEnded(_log, window.ExitCode, string.Join('\n', said));
            _post(Failed);
        }
    }

    private static async Task PassOnAsync(StreamReader errors, ConcurrentQueue<string> said)
    {
        while (await errors.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            PassOn(line);
            said.Enqueue(line);
            while (said.Count > SaidLines && said.TryDequeue(out _))
            {
                // Only the last lines say why it ended.
            }
        }
    }

    // Whole, as the overlay's own trace writes its lines.
    private static void PassOn(string line)
    {
        lock (TraceEvents.WholeLines)
        {
            Console.Error.WriteLine(line);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The overlay does not listen for its window on {Path}")]
    private static partial void NotListening(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A program not thermi's connected to the overlay's link: it is not heard")]
    private static partial void Refused(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Program} did not start the settings window")]
    private static partial void StartFailed(ILogger logger, string program, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The settings window ended with {Code}, after it wrote: {Said}")]
    private static partial void WindowEnded(ILogger logger, int code, string said);
}
