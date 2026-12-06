using System.Runtime.InteropServices;
using Thermi.Core.Messages;
using Thermi.Windows.Updates;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.DataExchange;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Thermi.Windows.Win32;

/// <summary>
/// thermi's window classes and the windows made from them, all of its own module: the hidden top-level windows that
/// another process of thermi finds by their class and sends a registered message to, as the overlay's host and the
/// window's beacon are, and the overlays. Not message-only, since those never receive <c>TaskbarCreated</c>.
/// </summary>
internal static class HiddenWindow
{
    /// <summary>The overlay process's hidden window, which the window and a second thermi find.</summary>
    public const string HostClass = "thermi-host";

    /// <summary>The window process's hidden window, which the overlay and a second <c>thermi settings</c> find.</summary>
    public const string WindowClass = "thermi-settings";

    // Registered once: a window procedure asks for them on every message it gets.
    private static readonly Dictionary<string, uint> IdOf =
        WindowMessages.Names.ToDictionary(name => name, name => PInvoke.RegisterWindowMessage(name), StringComparer.Ordinal);
    private static readonly Dictionary<uint, string> KindOf = IdOf.ToDictionary(each => each.Value, each => each.Key);
    private static readonly uint HistoryAskedId = Id(new HistoryAsked());

    // The window answers at once, or it is hung.
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromMilliseconds(500);

    public static HINSTANCE Instance { get; } = PInvoke.GetModuleHandle(default(PCWSTR));

    public static unsafe void Register(string name, Func<PCWSTR, WNDCLASSEXW> windowClass)
    {
        fixed (char* className = name)
        {
            PInvoke.RegisterClassEx(windowClass(className));
        }
    }

    public static unsafe void Unregister(string name)
    {
        fixed (char* className = name)
        {
            PInvoke.UnregisterClass(className, Instance);
        }
    }

    /// <summary>A window class with nothing but its procedure, for a window that is never shown.</summary>
    public static WNDCLASSEXW Plain(WNDPROC procedure, PCWSTR className) => new()
    {
        cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
        lpfnWndProc = procedure,
        hInstance = Instance,
        lpszClassName = className,
    };

    /// <summary>
    /// Makes a hidden tool window of a registered class, which never shows, on the taskbar or anywhere, titled with its
    /// version's program, which <see cref="ProgramOf"/> reads.
    /// </summary>
    public static HWND Create(string className) =>
        TopLevelWindow.Create(className, WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, WINDOW_STYLE.WS_POPUP, ThermiPaths.Own);

    /// <summary>The version's program the hidden window of that class names, or null when none runs.</summary>
    public static string? RunningProgram(string className) =>
        PInvoke.FindWindowEx(HWND.Null, HWND.Null, className, null) is { IsNull: false } window ? ProgramOf(window) : null;

    /// <summary>
    /// The version's program a hidden window of thermi's names: both versions' processes started from the fixed launcher
    /// have its path, so only this tells one from the other.
    /// </summary>
    internal static string ProgramOf(HWND window)
    {
        Span<char> title = stackalloc char[1024];
        var length = PInvoke.GetWindowText(window, title);
        return new string(title[..Math.Max(0, length)]);
    }

    /// <summary>
    /// Sends <paramref name="message"/> to the window of that class and waits up to 500 ms for its answer: null when there
    /// is no such window, or it does not answer. <paramref name="found"/> gets the window first.
    /// </summary>
    public static nint? Ask(string className, uint message, nuint wParam = 0, Action<HWND>? found = null)
    {
        var window = PInvoke.FindWindowEx(HWND.Null, HWND.Null, className, null);
        if (window.IsNull)
        {
            return null;
        }

        found?.Invoke(window);
        var answered = PInvoke.SendMessageTimeout(
            window,
            message,
            wParam,
            0,
            SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG,
            (uint)AnswerTimeout.TotalMilliseconds,
            out var answer);
        return answered != 0 ? (nint)answer : null;
    }

    /// <summary>
    /// Sends a message to the window of that class and waits up to 500 ms: one that carries nothing as its registered
    /// message, any other as <c>WM_COPYDATA</c> whose <c>dwData</c> is the kind's registered id, from this process's own
    /// hidden window of the other class, which the receiver checks. False when there is no such window, the payload is
    /// past the cap, or the window does not answer or answers without taking it, as one closing or still starting does.
    /// </summary>
    public static unsafe bool Send(string className, WindowMessage message, Action<HWND>? found = null)
    {
        var window = PInvoke.FindWindowEx(HWND.Null, HWND.Null, className, null);
        if (window.IsNull)
        {
            return false;
        }

        found?.Invoke(window);
        var id = Id(message);
        if (message is HistoryAsked)
        {
            return PInvoke.SendMessageTimeout(
                window,
                id,
                0,
                0,
                SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG,
                (uint)AnswerTimeout.TotalMilliseconds,
                out var asked) != 0 && asked != 0;
        }

        var payload = WindowMessages.Encode(message);
        if (payload.Length > WindowMessages.MaxLength)
        {
            return false;
        }

        var sender = OwnWindow(className == HostClass ? WindowClass : HostClass);
        fixed (byte* data = payload)
        {
            var copy = new COPYDATASTRUCT { dwData = id, cbData = (uint)payload.Length, lpData = data };
            return PInvoke.SendMessageTimeout(
                window,
                PInvoke.WM_COPYDATA,
                (nuint)(nint)sender,
                (nint)(&copy),
                SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG,
                (uint)AnswerTimeout.TotalMilliseconds,
                out var taken) != 0 && taken != 0;
        }
    }

    /// <summary>
    /// The message a hidden window got, decoded: a <c>WM_COPYDATA</c> of a kind thermi sends, from this process's peer of
    /// class <paramref name="from"/>, or the registered message of a kind that carries nothing. A "raise" may come from
    /// any process, since a second thermi has no hidden window. Null for any other message; <paramref name="dropped"/>
    /// tells one of thermi's kinds that came from a window not of this <c>thermi.exe</c>, or whose payload failed.
    /// </summary>
    public static unsafe WindowMessage? Receive(uint message, nuint wParam, nint lParam, string from, out DroppedMessage? dropped)
    {
        dropped = null;
        if (message == HistoryAskedId)
        {
            return new HistoryAsked();
        }

        if (message != PInvoke.WM_COPYDATA || lParam == 0)
        {
            return null;
        }

        var copy = (COPYDATASTRUCT*)lParam;
        if (!KindOf.TryGetValue((uint)copy->dwData, out var kind))
        {
            return null;
        }

        var decoded = copy->cbData <= WindowMessages.MaxLength
            ? WindowMessages.Decode(new ReadOnlySpan<byte>(copy->lpData, (int)copy->cbData))
            : null;
        var read = decoded is not null && Id(decoded) == copy->dwData;
        var peer = (read && decoded is Raise) || Peer((HWND)(nint)wParam, from);
        dropped = read && peer ? null : new DroppedMessage(kind, Stranger: !peer);
        return dropped is null ? decoded : null;
    }

    /// <summary>
    /// Lets the process of <paramref name="window"/> take the front, which this one may give away while a click or a
    /// terminal gave it the right.
    /// </summary>
    public static void LetTakeTheFront(HWND window)
    {
        PInvoke.GetWindowThreadProcessId(window, out var process);
        PInvoke.AllowSetForegroundWindow(process);
    }

    private static uint Id(WindowMessage message) => IdOf[WindowMessages.NameOf(message)];

    // This process's hidden window of that class, which names the sender of a message; none in a second thermi.
    private static HWND OwnWindow(string className)
    {
        for (
            var window = PInvoke.FindWindowEx(HWND.Null, HWND.Null, className, null);
            !window.IsNull;
            window = PInvoke.FindWindowEx(HWND.Null, window, className, null))
        {
            PInvoke.GetWindowThreadProcessId(window, out var process);
            if (process == (uint)Environment.ProcessId)
            {
                return window;
            }
        }

        return HWND.Null;
    }

    // Windows cannot say who sent a message, so the sender names its hidden window. This filters stray messages, as one
    // from another build of thermi or a program that made a window of the same class; it proves nothing, since any
    // sender can name a real thermi window, so nothing a message asks may need more trust than the desktop's own.
    private static bool Peer(HWND claimed, string from) => ClassOf(claimed) == from && SameProgram(claimed);

    /// <summary>Whether <paramref name="window"/> is of a thermi like this one: this process, or another of the same program.</summary>
    internal static bool SameProgram(HWND window) => PInvoke.GetWindowThreadProcessId(window, out var id) != 0 && SameProgram(id);

    /// <summary>
    /// Whether the process is a thermi like this one: this process, or another of the same program. Two versions behind the
    /// one launcher both pass, as their messages are still thermi's own; only <see cref="ProgramOf"/> tells them apart.
    /// </summary>
    internal static bool SameProgram(uint id) => id == (uint)Environment.ProcessId || (PathOf(id) is { } path && ThermiPaths.IsThermi(path));

    /// <summary>The full path of the process's executable, or null when it is gone or Windows will not say.</summary>
    internal static string? PathOf(uint id)
    {
        using var process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        Span<char> path = stackalloc char[1024];
        var length = (uint)path.Length;
        return !process.IsInvalid && PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, path, ref length)
            ? new string(path[..(int)length])
            : null;
    }

    internal static string ClassOf(HWND window)
    {
        Span<char> name = stackalloc char[64];
        var length = window.IsNull ? 0 : PInvoke.GetClassName(window, name);
        return new string(name[..Math.Max(0, length)]);
    }
}

/// <summary>
/// A message of one of thermi's kinds that was dropped: from a window not of this <c>thermi.exe</c>, as another build's
/// or another program's, or from its own peer but unread.
/// </summary>
internal readonly record struct DroppedMessage(string Kind, bool Stranger);
