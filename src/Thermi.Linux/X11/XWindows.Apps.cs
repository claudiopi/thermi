namespace Thermi.Linux.X11;

/// <summary>
/// The apps' windows as the window manager lists them on the root window, for the game in front:
/// each client's process, as <c>_NET_WM_PID</c> says, and its state.
/// </summary>
internal static partial class XWindows
{
    private const nint FewAtoms = 32;

    /// <summary>The active window, 0 for none, and the clients the window manager lists, the top of the stack first.</summary>
    public static (uint Active, IReadOnlyList<XClient> Stacked) Clients(Gdk.Display display)
    {
        // A window's state and types are a few atoms each: a client that set thousands gets no more read each second.
        var x = DisplayPointer(display);
        long[] shell = [(long)InternAtom(x, "_NET_WM_WINDOW_TYPE_DOCK", 0), (long)InternAtom(x, "_NET_WM_WINDOW_TYPE_DESKTOP", 0)];
        var (hidden, full) = ((long)InternAtom(x, "_NET_WM_STATE_HIDDEN", 0), (long)InternAtom(x, "_NET_WM_STATE_FULLSCREEN", 0));
        var (wide, tall) = ((long)InternAtom(x, "_NET_WM_STATE_MAXIMIZED_HORZ", 0), (long)InternAtom(x, "_NET_WM_STATE_MAXIMIZED_VERT", 0));
        return Trapped<(uint, IReadOnlyList<XClient>)>(display, () =>
        {
            var root = DefaultRootWindow(x);
            var active = Longs(x, root, "_NET_ACTIVE_WINDOW") is [var first, ..] ? (uint)first : 0;
            var stacked = Longs(x, root, "_NET_CLIENT_LIST_STACKING").Reverse().Select(window =>
            {
                var state = Longs(x, (nuint)window, "_NET_WM_STATE", FewAtoms);
                return new XClient(
                    (uint)window,
                    Longs(x, (nuint)window, "_NET_WM_PID", 1) is [var process, ..] ? (int)process : 0,
                    Longs(x, (nuint)window, "_NET_WM_WINDOW_TYPE", FewAtoms).Any(shell.Contains),
                    state.Contains(hidden),
                    state.Contains(full) || (state.Contains(wide) && state.Contains(tall)));
            });
            return (active, [.. stacked]);
        });
    }

    /// <summary>Where a client's window is, in the root window's pixels; null where it is gone.</summary>
    public static (int X, int Y, int Width, int Height)? Placed(Gdk.Display display, uint window)
    {
        var x = DisplayPointer(display);
        return Trapped<(int, int, int, int)?>(display, () =>
            GetGeometry(x, window, out var root, out _, out _, out var width, out var height, out _, out _) == 0
                || TranslateCoordinates(x, window, root, 0, 0, out var left, out var top, out _) == 0
                ? null
                : (left, top, (int)width, (int)height));
    }
}

/// <summary>
/// A client's window: its process as it says it, 0 where it says none; whether it is the desktop's or a dock;
/// minimized; and full screen or maximized, which fills its monitor.
/// </summary>
internal readonly record struct XClient(uint Window, int Process, bool Shell, bool Hidden, bool Fills);
