namespace Thermi.Linux.Tests.Desktops.X11;

/// <summary>
/// A pixel of the tests' own in the screen's last corner, which tells when the screen of an X11 desktop shows what its
/// clients did before (<see cref="TestPanel.FramedAsync"/>). Xfwm4 draws the screen from its windows a while after they
/// change, and tells no client when, not even GTK's frame clock: the pixel changes, and is seen to change on the screen,
/// which xfwm4 draws as the X server told it of each change, in order. That holds where the X server draws what a client
/// sends as it comes, as Xvfb and Xorg's dummy driver do, with no Present holding a frame for a vblank. It comes back as it
/// was, so every screenshot holds it alike.
/// </summary>
internal static class ScreenPixel
{
    // Xlib from Python, as GTK 4 makes no window the window manager leaves alone: one that goes over every window, takes no
    // place among them, and only the screen's last pixel. It looks at the screen once a frame until it sees the change there.
    private const string Code = """
        import ctypes, select, sys, time
        from ctypes import POINTER, byref, c_char_p, c_int, c_long, c_uint, c_ulong, c_void_p

        class Attributes(ctypes.Structure):
            _fields_ = [('background_pixmap', c_ulong), ('background_pixel', c_ulong), ('border_pixmap', c_ulong),
                        ('border_pixel', c_ulong), ('bit_gravity', c_int), ('win_gravity', c_int), ('backing_store', c_int),
                        ('backing_planes', c_ulong), ('backing_pixel', c_ulong), ('save_under', c_int), ('event_mask', c_long),
                        ('do_not_propagate_mask', c_long), ('override_redirect', c_int), ('colormap', c_ulong), ('cursor', c_ulong)]

        x = ctypes.CDLL('libX11.so.6')
        x.XOpenDisplay.restype, x.XOpenDisplay.argtypes = c_void_p, [c_char_p]
        x.XDefaultRootWindow.restype, x.XDefaultRootWindow.argtypes = c_ulong, [c_void_p]
        x.XCreateWindow.restype = c_ulong
        x.XCreateWindow.argtypes = [c_void_p, c_ulong, c_int, c_int, c_uint, c_uint, c_uint, c_int, c_uint, c_void_p, c_ulong, POINTER(Attributes)]
        x.XGetGeometry.argtypes = [c_void_p, c_ulong] + [POINTER(c_ulong)] + [POINTER(c_int)] * 2 + [POINTER(c_uint)] * 4
        for name in ('XMapWindow', 'XRaiseWindow', 'XClearWindow'):
            getattr(x, name).argtypes = [c_void_p, c_ulong]
        x.XMoveWindow.argtypes = [c_void_p, c_ulong, c_int, c_int]
        x.XSetWindowBackground.argtypes = [c_void_p, c_ulong, c_ulong]
        x.XSync.argtypes = [c_void_p, c_int]
        x.XConnectionNumber.argtypes = [c_void_p]
        x.XGetImage.restype = c_void_p
        x.XGetImage.argtypes = [c_void_p, c_ulong, c_int, c_int, c_uint, c_uint, c_ulong, c_int]
        x.XGetPixel.restype, x.XGetPixel.argtypes = c_ulong, [c_void_p, c_int, c_int]
        x.XDestroyImage.argtypes = [c_void_p]

        display = x.XOpenDisplay(None)
        root = x.XDefaultRootWindow(display)
        black, white = 0x000000, 0xffffff

        # The screen's last corner, again each time, as the monitors may have moved.
        def corner():
            parent, left, top = c_ulong(), c_int(), c_int()
            width, height, border, depth = c_uint(), c_uint(), c_uint(), c_uint()
            x.XGetGeometry(display, root, byref(parent), byref(left), byref(top), byref(width), byref(height), byref(border), byref(depth))
            return width.value - 1, height.value - 1

        attributes = Attributes(background_pixel=black, override_redirect=1)
        # CWBackPixel and CWOverrideRedirect; depth, class InputOutput and visual as the root's.
        pixel = x.XCreateWindow(display, root, *corner(), 1, 1, 0, 0, 1, None, (1 << 1) | (1 << 9), byref(attributes))
        x.XMapWindow(display, pixel)
        x.XSync(display, 0)
        print('ready', flush=True)

        def shown(at, color, until):
            x.XSetWindowBackground(display, pixel, color)
            x.XClearWindow(display, pixel)
            x.XSync(display, 0)
            seen = None
            while time.monotonic() < until:
                image = x.XGetImage(display, root, at[0], at[1], 1, 1, 0xffffffff, 2)
                seen = x.XGetPixel(image, 0, 0) & 0xffffff
                x.XDestroyImage(image)
                if seen == color:
                    return True
                select.select([x.XConnectionNumber(display)], [], [], 1 / 60)
            last = 'nothing' if seen is None else f'{seen:06x}'
            print(f'the screen at {at} never showed {color:06x} in {sys.argv[1]} s: it showed {last}', file=sys.stderr, flush=True)
            return False

        for line in sys.stdin:
            at = corner()
            x.XMoveWindow(display, pixel, *at)
            x.XRaiseWindow(display, pixel)
            until = time.monotonic() + float(sys.argv[1])
            print('framed' if shown(at, white, until) and shown(at, black, until) else 'unframed', flush=True)
        """;

    /// <summary>Shows the pixel, and returns once the X server mapped it; the first frames it asks for wait until it shows.</summary>
    public static async Task<SessionProcess> ShowAsync(OwnSession session, CancellationToken cancel)
    {
        var script = Path.Combine(session.Home, "pixel.py");
        await File.WriteAllTextAsync(script, Code, cancel).ConfigureAwait(false);
        var shown = await session.StartAsync("python3", [script, Bound.LineSeconds], cancel: cancel).ConfigureAwait(false);
        return await shown.ReadyAsync(cancel).ConfigureAwait(false) == "ready"
            ? shown
            : throw new InvalidOperationException($"The screen's pixel never showed: {shown.Error.Text}");
    }
}
