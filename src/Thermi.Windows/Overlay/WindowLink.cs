using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.App.Link;
using Thermi.App.SettingsFile;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Processes;
using Thermi.Core.Settings;
using Thermi.Windows.Logging;
using Thermi.Windows.Painting;
using Thermi.Windows.Updates;
using Thermi.Windows.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Thermi.Windows.Overlay;

/// <summary>What the link reaches in the host: the settings, the overlays, what lies outside the process, and a paint.</summary>
internal sealed record LinkParts(
    Settings Settings, Core.Look.ItemHistory History, HostEnvironment Environment, TimeProvider Time, ILogger Log, Action RequestPaint);

/// <summary>
/// The overlay's side of the messages with the window on Windows (docs/adr/0009-overlay-and-window-messages.md): App's
/// <see cref="OverlayEnd"/> decides what is told, and this carries it through the hidden windows and starts the window; and a
/// start of thermi's ask, which the host does unless it leaves the window to that start.
/// </summary>
internal sealed class WindowLink : IWindowChannel
{
    /// <summary>The host's own message that sends the history from its loop, so neither side sends inside the other's handler.</summary>
    public const uint HistoryWanted = PInvoke.WM_APP + 4;

    // A start of thermi's ask, in wParam, from any process: what it asks needs no more trust than the desktop's own.
    private static readonly uint LaunchMessage = PInvoke.RegisterWindowMessage("thermi-launch");

    private readonly LinkParts _parts;
    private readonly OverlayEnd _end;
    private bool _strangerHeard;

    public WindowLink(LinkParts parts)
    {
        _parts = parts;
        _end = new OverlayEnd(this, parts.Settings, parts.History, parts.RequestPaint);
    }

    public bool WindowOpen => _end.WindowOpen;

    /// <summary>Each message from the window, decoded, on the host's thread, after the host has acted on it.</summary>
    public Action<WindowMessage>? Received { get; set; }

    /// <summary>Does what a start of thermi asks, on the host's thread: false when the window is the start's to open.</summary>
    public Func<LaunchAsk, bool> Launched { get; init; } = _ => false;

    /// <summary>How long a start waits for an overlay of another version's program to hand over to this one's.</summary>
    public static readonly TimeSpan HandoverWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Asks the overlay that runs to do what this start of thermi asks: false when it leaves the window to this start, which
    /// the click that started it lets take the front, or when none answers. While one of another version's program is
    /// <paramref name="due"/> to hand over to this one at once, as the one an install's start finds still running, a plain
    /// start asks again until its window is gone or this version's answers, for up to <see cref="HandoverWait"/>: a window
    /// opened beside it would hold that handover back until the window closed. One that never hands over, after a failed
    /// handover or beside a developer's build, leaves the window to this start after all.
    /// </summary>
    public static async Task<bool> AskLaunchedAsync(LaunchAsk ask, TimeProvider time, Func<bool> due)
    {
        var started = time.GetTimestamp();
        var (done, ours) = Ask(ask);
        var waits = ask == LaunchAsk.Open && !done && !ours && due();
        while (waits && !done && !ours && time.GetElapsedTime(started) < HandoverWait)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), time);
            (done, ours) = Ask(ask);
        }

        return done;
    }

    // Whether the overlay did what was asked, and whether it is this version's program, as one none answers counts.
    private static (bool Done, bool Ours) Ask(LaunchAsk ask)
    {
        var program = ThermiPaths.Own;
        var answer = HiddenWindow.Ask(HiddenWindow.HostClass, LaunchMessage, (nuint)ask, host => program = HiddenWindow.ProgramOf(host));
        return (answer == 1, string.Equals(program, ThermiPaths.Own, StringComparison.OrdinalIgnoreCase));
    }

    public void Start(bool firstStart) => _end.Start(firstStart, sensorsOnly: firstStart && _parts.Environment.SensorsOnly());

    /// <summary>Looks again whether the window is open: one that closed or crashed leaves no ghost and no mark.</summary>
    public void LookForWindow() => _end.LookForWindow();

    /// <summary>
    /// A message of the window's to <paramref name="host"/>, acted on and then handed to <see cref="Received"/>, or a start's
    /// ask, which it answers; null for any other.
    /// </summary>
    public LRESULT? FromWindow(HWND host, uint message, nuint wParam, nint lParam)
    {
        if (message == LaunchMessage)
        {
            return new LRESULT(Enum.IsDefined((LaunchAsk)wParam) && Launched((LaunchAsk)wParam) ? 1 : 0);
        }

        var received = HiddenWindow.Receive(message, wParam, lParam, HiddenWindow.WindowClass, out var dropped);
        if (dropped is { } lost)
        {
            Dropped(lost);
            return new LRESULT(0);
        }

        if (received is null)
        {
            return null;
        }

        if (_end.Heard(received))
        {
            PInvoke.PostMessage(host, HistoryWanted, 0, 0);
        }

        Received?.Invoke(received);
        return new LRESULT(1);
    }

    // A settings window of another build, as a developer's, finds this overlay by its class and sends to it all the while
    // it is open, so only its first message says so where the log keeps warnings; one of this thermi's own that fails to
    // read is a fault, and each warns.
    private void Dropped(DroppedMessage dropped)
    {
        if (!dropped.Stranger)
        {
            _parts.Log.MessageUnread(dropped.Kind);
        }
        else if (_strangerHeard)
        {
            _parts.Log.MessageFromStrangerAgain(dropped.Kind);
        }
        else
        {
            _parts.Log.MessageFromStranger(dropped.Kind);
            _strangerHeard = true;
        }
    }

    /// <summary>Answers the window's question for the history, and tells an open window of a reset.</summary>
    public void SendHistory() => _end.SendHistory();

    /// <summary>A value or an edge clicked on the desktop, which only an open window takes.</summary>
    public void Selected(Select select) => _end.Selected(select);

    /// <summary>The pointer on a value of an overlay, or off its values, which an open window marks on its row.</summary>
    public void Point(int overlay, string? item) => _end.Point(overlay, item);

    /// <summary>A desktop gesture written, which an open window takes as a step of its own history.</summary>
    public void Gestured(Gesture gesture) => _end.Gestured(gesture);

    /// <summary>A double-click on a value or an edge: the open window selects it, or the window opens on it.</summary>
    public void OpenWindow(int overlay, string? item)
    {
        _parts.Log.OpeningSettings();
        _end.OpenWindow(overlay, item);
    }

    /// <summary>"Custom…" of an overlay's Size menu: the open window goes to its Size row, or the window opens there.</summary>
    public void OpenSize(int overlay)
    {
        _parts.Log.OpeningSettings();
        _end.OpenSize(overlay);
    }

    /// <summary>"Fan speed…": the window opens on the Fans page, with a fan's row opened.</summary>
    public void OpenFans(int overlay, string? fan)
    {
        _parts.Log.OpeningSettings();
        _end.OpenFans(overlay, fan);
    }

    /// <summary>A click on the CPU's or the memory's pill, or "Processes…": the window opens on the busiest by that measure.</summary>
    public void OpenProcesses(int overlay, ProgramSort by)
    {
        _parts.Log.OpeningSettings();
        _end.OpenProcesses(overlay, by);
    }

    /// <summary>Restart to update from a menu: the open window's, or else <paramref name="handsOver"/>.</summary>
    public void Restart(Action handsOver) => _end.Restart(handsOver);

    /// <summary>The place of the overlay the open window edits, or null while it is closed or edits none.</summary>
    public int? Editing(int count) => _end.Editing(count);

    /// <summary>How the open window marks an overlay, as <see cref="OverlayEnd.Marks"/> says, in the accent color.</summary>
    public EditMarks Marks(int overlay, int? editing, OverlayConfig config, bool lightTaskbar, Rgb accent) =>
        _end.Marks(overlay, editing, config, lightTaskbar) is var marks && marks == WindowMarks.None
            ? EditMarks.None
            : new EditMarks(marks.Fade, marks.Selected, marks.Pointed, accent, marks.Edited);

    bool IWindowChannel.WindowOpen() => _parts.Environment.WindowOpen();

    // A click lets the window take the front.
    bool IWindowChannel.Send(WindowMessage message, bool front) =>
        HiddenWindow.Send(HiddenWindow.WindowClass, message, front ? HiddenWindow.LetTakeTheFront : null);

    void IWindowChannel.Open(int overlay, string? item, SelectHow how, bool welcome)
    {
        if (_parts.Environment.OpenSettings is { } open)
        {
            open(overlay);
        }
        else
        {
            // A traced overlay starts the window traced, so one trace follows a click to the first frame.
            _parts.Environment.StartWindow(overlay, item, _parts.Log.IsEnabled(LogLevel.Debug), how, welcome);
        }
    }
}
