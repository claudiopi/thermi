using System.Globalization;

namespace Thermi.Linux.Tests.Desktops.X11;

/// <summary>
/// The work area the window manager writes on the root window, its first workspace's, as <c>x y width height</c> a line,
/// or <c>none</c> while it wrote none: first the one it holds once the spy listens, then each it writes after. xprop's spy
/// reads every property before it listens, so what changes between the two it never tells, as a panel that comes then.
/// </summary>
internal static class WorkAreaSpy
{
    // Xlib from Python: the root's property changes are asked for before the first read, so no write after it goes untold.
    private const string Code = """
        import ctypes
        from ctypes import POINTER, byref, c_char_p, c_int, c_long, c_ulong, c_void_p

        x = ctypes.CDLL('libX11.so.6')
        x.XOpenDisplay.restype, x.XOpenDisplay.argtypes = c_void_p, [c_char_p]
        x.XDefaultRootWindow.restype, x.XDefaultRootWindow.argtypes = c_ulong, [c_void_p]
        x.XInternAtom.restype, x.XInternAtom.argtypes = c_ulong, [c_void_p, c_char_p, c_int]
        x.XSelectInput.argtypes = [c_void_p, c_ulong, c_long]
        x.XSync.argtypes = [c_void_p, c_int]
        x.XGetWindowProperty.argtypes = [c_void_p, c_ulong, c_ulong, c_long, c_long, c_int, c_ulong, POINTER(c_ulong),
                                         POINTER(c_int), POINTER(c_ulong), POINTER(c_ulong), POINTER(c_void_p)]
        x.XNextEvent.argtypes = [c_void_p, c_void_p]
        x.XFree.argtypes = [c_void_p]

        display = x.XOpenDisplay(None)
        root = x.XDefaultRootWindow(display)
        area = x.XInternAtom(display, b'_NET_WORKAREA', 0)
        # PropertyChangeMask.
        x.XSelectInput(display, root, 1 << 22)
        x.XSync(display, 0)

        def say():
            kind, size, count, left, data = c_ulong(), c_int(), c_ulong(), c_ulong(), c_void_p()
            x.XGetWindowProperty(display, root, area, 0, 4, 0, 0, byref(kind), byref(size), byref(count), byref(left), byref(data))
            values = ctypes.cast(data, POINTER(c_long))[:4] if size.value == 32 and count.value >= 4 else []
            if data:
                x.XFree(data)
            print(' '.join(map(str, values)) or 'none', flush=True)

        say()
        # An XEvent is 24 longs: a PropertyNotify, 28, names its atom in the sixth.
        event = (c_long * 24)()
        while True:
            x.XNextEvent(display, event)
            if event[0] & 0xffffffff == 28 and event[5] == area:
                say()
        """;

    /// <summary>Starts the spy, whose first line is the work area once it listens.</summary>
    public static async Task<SessionProcess> StartAsync(OwnSession session, CancellationToken cancel)
    {
        var script = Path.Combine(session.Home, "workarea.py");
        await File.WriteAllTextAsync(script, Code, cancel).ConfigureAwait(false);
        return await session.StartAsync("python3", [script], cancel: cancel).ConfigureAwait(false);
    }

    /// <summary>The area a line of the spy says, or null for none.</summary>
    public static (int X, int Y, int Width, int Height)? Of(string line) =>
        line != "none" && line.Split(' ').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray() is [var x, var y, var width, var height]
            ? (x, y, width, height)
            : null;
}
