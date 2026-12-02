using System.Runtime.InteropServices;
using Thermi.Core.Frames;
using Thermi.Windows.Win32.Games;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.Diagnostics.ProcessSnapshotting;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Thermi.Windows.Win32;

/// <summary>
/// The process of the app in front, the monitor its window is on and whether it fills it, from which <c>FrontGame</c> tells the game:
/// the foreground window's, or while a window of thermi's or of a process it started is in front, the first window under
/// it that is shown. The desktop, the taskbar and any of Explorer's windows give none: Explorer starts nearly every app,
/// so frames matched by their parent would name any game behind it. Each app that presents is named by its own program
/// when it has a window, else by its parent's, and Windows says whether it knows it as a game (<see cref="KnownGames"/>).
/// </summary>
internal sealed class FrontApp(TimeProvider time)
{
    // Far more windows than any desktop stacks between thermi's and the app under them.
    private const int Deepest = 64;

    private static readonly string[] Shell = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "CabinetWClass"];

    private static readonly TimeSpan NameKept = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan ParentKept = TimeSpan.FromSeconds(5);

    private readonly KnownGames _games = new(time);
    private readonly Dictionary<(int Process, int Parent), (AppName Name, DateTimeOffset At, bool Own)> _names = [];

    // The last process asked of, which is the same one nearly every second, and whether it is a thermi.
    private uint _asked;
    private bool _ours;

    public FrontWindow? Front()
    {
        var window = PInvoke.GetForegroundWindow();
        for (var depth = 0; !window.IsNull && depth < Deepest; depth++, window = PInvoke.GetWindow(window, GET_WINDOW_CMD.GW_HWNDNEXT))
        {
            if (PInvoke.GetWindowThreadProcessId(window, out var process) == 0)
            {
                return null;
            }

            if ((depth == 0 || Shown(window)) && !Ours(process))
            {
                return Shell.Contains(HiddenWindow.ClassOf(window)) || IsShell(process) || Placed(window) is not { } placed
                    ? null
                    : new FrontWindow((int)process, placed.Monitor, placed.Fills);
            }
        }

        return null;
    }

    /// <summary>
    /// The program that shows the app's window, and whether Windows knows it as a game: the process that presents, when it
    /// has a window, though minimized or behind another, or else, as a browser's child, the one that started it. A name is
    /// kept a minute when it is the process's own, and a few seconds when it is the parent's, as one that shows no window
    /// yet may show one in a moment, while asking each second costs a walk of every window.
    /// </summary>
    public AppName NameOf(FrameRate rate)
    {
        var now = time.GetUtcNow();
        if (_names.TryGetValue((rate.Process, rate.Parent), out var known) && now - known.At < (known.Own ? NameKept : ParentKept))
        {
            return known.Name;
        }

        foreach (var stale in _names.Where(pair => now - pair.Value.At >= NameKept).Select(pair => pair.Key).ToList())
        {
            _names.Remove(stale);
        }

        var own = rate.Parent == 0 || HasWindow((uint)rate.Process);
        var name = Named((uint)(own ? rate.Process : rate.Parent), _games);
        _names[(rate.Process, rate.Parent)] = (name, now, own);
        return name;
    }

    /// <summary>
    /// The windows the process that presents, or the one that started it, as a browser, shows on screen, never thermi's
    /// nor the shell's, which started nearly every app and whose desktop fills every monitor.
    /// </summary>
    public IReadOnlyList<AppWindow> Windows(FrameRate rate)
    {
        var windows = new List<AppWindow>();
        PInvoke.EnumWindows(
            (window, _) =>
            {
                if (PInvoke.GetWindowThreadProcessId(window, out var process) != 0
                    && (process == (uint)rate.Process || process == (uint)rate.Parent)
                    && Shown(window) && !Ours(process) && !IsShell(process) && !Shell.Contains(HiddenWindow.ClassOf(window))
                    && Placed(window) is { } placed)
                {
                    windows.Add(placed with { Own = process == (uint)rate.Process });
                }

                return true;
            },
            0);
        return windows;
    }

    // Visible to Windows, minimized windows included, which a game's frames come from even while it hides.
    private static bool HasWindow(uint process)
    {
        var has = false;
        PInvoke.EnumWindows(
            (window, _) =>
            {
                has = PInvoke.GetWindowThreadProcessId(window, out var owner) != 0 && owner == process && PInvoke.IsWindowVisible(window);
                return !has;
            },
            0);
        return has;
    }

    // A program's file name, as the person marks it, and whether Windows knows it as a game.
    internal static AppName Named(uint process, KnownGames games)
    {
        var path = HiddenWindow.PathOf(process);
        return new AppName(path is null ? null : Path.GetFileName(path), games.IsGame(path));
    }

    // The monitor a window is on, and whether it fills it: maximized, or as large as the monitor's work area, as a game
    // full screen, borderless or in a window of the monitor's size is, wherever that window sits.
    private static unsafe AppWindow? Placed(HWND window)
    {
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        var monitor = PInvoke.MonitorFromWindow(window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        return monitor.IsNull
            ? null
            : new AppWindow(
                (nint)monitor.Value,
                PInvoke.IsZoomed(window)
                    || (PInvoke.GetMonitorInfo(monitor, ref info) && PInvoke.GetWindowRect(window, out var rect)
                        && rect.right - rect.left >= info.rcWork.right - info.rcWork.left
                        && rect.bottom - rect.top >= info.rcWork.bottom - info.rcWork.top),
                Own: false);
    }

    // Explorer's own process, whose dialogs, flyouts and folder windows are the shell's too, whatever their class.
    internal static bool IsShell(uint process) =>
        PInvoke.GetShellWindow() is { IsNull: false } shell && PInvoke.GetWindowThreadProcessId(shell, out var explorer) != 0 && explorer == process;

    // Shown on screen as an app: a window may be visible to Windows yet minimized, or cloaked, as a suspended Store app's;
    // a click-through or tool window over a game is another program's overlay, as a chat's or a launcher's, not the app.
    internal static unsafe bool Shown(HWND window)
    {
        var cloaked = stackalloc uint[1];
        return AnApps(window)
            && !PInvoke.IsIconic(window)
            && (PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, cloaked, sizeof(uint)).Failed || cloaked[0] == 0);
    }

    // An app's own window, though minimized or on another virtual desktop.
    internal static bool AnApps(HWND window)
    {
        var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLongPtr(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        return PInvoke.IsWindowVisible(window)
            && !style.HasFlag(WINDOW_EX_STYLE.WS_EX_TRANSPARENT)
            && !style.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW)
            && !style.HasFlag(WINDOW_EX_STYLE.WS_EX_NOACTIVATE);
    }

    // A thermi's, or of a process a thermi started, as the settings window's WebView2, whose windows and frames are its own.
    internal static bool Thermis(uint process) =>
        HiddenWindow.SameProgram(process) || (ParentOf(process) is { } parent && HiddenWindow.SameProgram(parent));

    private bool Ours(uint process)
    {
        if (process != _asked)
        {
            (_asked, _ours) = (process, Thermis(process));
        }

        return _ours;
    }

    // Asked of the one process: Windows' list of every process costs some 12 ms of CPU on a busy PC.
    internal static unsafe uint? ParentOf(uint process)
    {
        using var handle = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, process);
        if (handle.IsInvalid || PInvoke.PssCaptureSnapshot(handle, PSS_CAPTURE_FLAGS.PSS_CAPTURE_NONE, 0, out var snapshot) != (uint)WIN32_ERROR.NO_ERROR)
        {
            return null;
        }

        try
        {
            var info = default(PSS_PROCESS_INFORMATION);
            return PInvoke.PssQuerySnapshot(snapshot, PSS_QUERY_INFORMATION_CLASS.PSS_QUERY_PROCESS_INFORMATION, &info, (uint)sizeof(PSS_PROCESS_INFORMATION))
                == (uint)WIN32_ERROR.NO_ERROR ? info.ParentProcessId : null;
        }
        finally
        {
            _ = PInvoke.PssFreeSnapshot(PInvoke.GetCurrentProcess(), snapshot);
        }
    }
}
