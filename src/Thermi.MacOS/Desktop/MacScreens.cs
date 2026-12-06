using System.Globalization;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.MacOS.Painting;

namespace Thermi.MacOS.Desktop;

/// <summary>A Mac's monitor: as Core places overlays on it, its pixels to a point, its color space and its display's id.</summary>
internal sealed record MacMonitor(Screen Screen, double Backing, CGColorSpace Space, uint Display, CGRect Frame);

/// <summary>
/// The monitors as Core places overlays on them, from AppKit's screens: thermi's pixels on a Mac are points, from the main
/// monitor's top left, as the window server lists windows, so Core's margins are a Mac's points as they are Windows'
/// pixels at 100 %, and each monitor's backing scale is the painter's alone. The visible frame is the work area; the menu
/// bar is the monitor's taskbar, with no room for an overlay, as the front app's menus fill it from the left and the
/// status items from the right. A menu bar that hides keeps its band, which the
/// visible frame then holds, so Core keeps it free.
/// </summary>
internal sealed class MacScreens
{
    // Each display's menu bar as tall as it last showed, which AppKit tells of no hidden one: NSStatusBar's thickness is
    // the menu bar of macOS before 26, shorter than its own.
    private static readonly Dictionary<uint, int> Bands = [];

    // Held, so no wrapper is made anew each second; a screen's display, which its description tells in a new dictionary, only as it moves.
    private static readonly Dictionary<NSScreen, (uint Display, NSColorSpace? Space, CGRect Frame)> Held = new(ReferenceEqualityComparer.Instance);
    private static readonly NSStatusBar StatusBar = NSStatusBar.SystemStatusBar;

    // For a menu bar hidden since thermi started, the tallest macOS 26 showed on a monitor with no notch: 30 on the Mac mini
    // M4, 31 on CI's runner.
    private const int MenuBar = 31;

    private MacScreens(IReadOnlyList<MacMonitor> monitors)
    {
        Monitors = monitors;
    }

    public static MacScreens None { get; } = new([]);

    public IReadOnlyList<MacMonitor> Monitors { get; }

    public IReadOnlyList<Screen> Screens => [.. Monitors.Select(monitor => monitor.Screen)];

    /// <summary>The main monitor's height in points, from which AppKit's bottom-left frames turn into thermi's top-left ones.</summary>
    public double Top => Monitors.Count > 0 ? Monitors[0].Frame.Height : 0;

    /// <summary>The monitors as AppKit tells them now, the main one first.</summary>
    public static MacScreens Read()
    {
        var screens = NSScreen.Screens;
        foreach (var gone in Held.Keys.Where(held => !screens.Contains(held)).ToList())
        {
            Held.Remove(gone);
        }

        if (screens.Length == 0)
        {
            return None;
        }

        var top = screens[0].Frame.Height;
        // The main monitor's menu bar says whether it hides; each other one has a menu bar of its own only with "Displays have
        // separate Spaces" on, or where it showed one. The window server says it, as AppKit, which tells an app that is never
        // active of the menu bar's hiding late or never, keeps a visible frame of before.
        var hides = !WindowServer.MenuBarShown(Thermi(screens[0].Frame, top));
        var separate = NSScreen.ScreensHaveSeparateSpaces();
        // A place among the monitors, by where each sits, names one without a serial the same after a restart.
        var places = screens.OrderBy(screen => screen.Frame.X).ThenBy(screen => screen.Frame.Y).ToList();
        var ids = MonitorIds.Unique([.. screens.Select(screen =>
        {
            var place = places.IndexOf(screen).ToString(CultureInfo.InvariantCulture);
            var (vendor, model, serial) = WindowServer.Numbers(Display(screen));
            return (MonitorIds.OfMac(vendor, model, serial, place), place);
        })]);
        return new MacScreens([.. screens.Select((screen, at) => Monitor(screen, at == 0, ids[at], top, at == 0 || separate ? hides : null))]);
    }

    /// <summary>A rectangle of AppKit's, from the main monitor's bottom left, in thermi's pixels.</summary>
    public static PixelRect Thermi(CGRect frame, double top) => new(
        (int)Math.Round(frame.X), (int)Math.Round(top - frame.GetMaxY()), (int)Math.Round(frame.GetMaxX()), (int)Math.Round(top - frame.Y));

    /// <summary>A point of AppKit's, from the main monitor's bottom left, in thermi's pixels.</summary>
    public Position Thermi(CGPoint point) => new((int)Math.Floor(point.X), (int)Math.Floor(Top - point.Y));

    /// <summary>A box of thermi's pixels as AppKit frames a window there.</summary>
    public CGRect Cocoa(double x, double y, double width, double height) => new(x, Top - y - height, width, height);

    /// <summary>The monitor a box of thermi's pixels lies most on, or the main one; null with none.</summary>
    public MacMonitor? At(PixelRect box) =>
        Snaps.ScreenOf(box, Screens) is { } screen ? Monitors.First(monitor => monitor.Screen.Id == screen.Id) : null;

    /// <summary>The monitor a screen of Core's is.</summary>
    public MacMonitor? Of(Screen? screen) => screen is null ? null : Monitors.FirstOrDefault(monitor => monitor.Screen.Id == screen.Id);

    /// <summary>The monitors as an agent reads them, each at its backing scale, as <c>thermi-cli monitors</c> tells it.</summary>
    public IReadOnlyList<Screen> Told => [.. Monitors.Select(monitor => monitor.Screen with { Scale = monitor.Backing })];

    // hides is null for a monitor with no menu bar of its own.
    private static MacMonitor Monitor(NSScreen screen, bool main, string id, double top, bool? hides)
    {
        var bounds = Thermi(screen.Frame, top);
        var work = Thermi(screen.VisibleFrame, top);
        var bar = bounds with { Bottom = work.Top };
        var display = Display(screen);
        if (hides is false && bar.Height > 0)
        {
            Bands[display] = bar.Height;
        }

        if (hides is not null || Bands.ContainsKey(display))
        {
            // Hidden, the menu bar slides down over the visible frame as tall as it shows, below a notch where there is one.
            var notch = (int)Math.Ceiling(screen.SafeAreaInsets.Top);
            var band = Bands.GetValueOrDefault(display, (int)Math.Ceiling(Math.Max(Math.Max(StatusBar.Thickness, notch), MenuBar)));
            bar = bounds with { Bottom = bounds.Top + band };
            work = hides switch
            {
                true => work with { Top = Math.Min(work.Top, bounds.Top + notch) },
                false => work with { Top = bar.Bottom },
                null => work,
            };
        }

        Screen placed = new(id, main, bounds, work, 1)
        {
            Taskbar = bar.Height > 0 ? bar : null,
            Start = bar.Height > 0 ? bar : null,
            MenuBar = true,
        };
        var space = SpaceOf(screen)?.ColorSpace ?? Picture.Srgb;
        return new MacMonitor(placed, screen.BackingScaleFactor, space, display, screen.Frame);
    }

    // CoreGraphics' id of the screen's display, as AppKit tells it on every macOS thermi runs on: read again where the screen
    // moved or changed its size, in case AppKit kept its object across the change.
    private static uint Display(NSScreen screen)
    {
        var frame = screen.Frame;
        if (!Held.TryGetValue(screen, out var held) || held.Frame != frame)
        {
            held = ((screen.DeviceDescription["NSScreenNumber"] as NSNumber)?.UInt32Value ?? 0, screen.ColorSpace, frame);
            Held[screen] = held;
        }

        return held.Display;
    }

    // The screen's color space now, which the person may change in System Settings while the screen stays.
    private static NSColorSpace? SpaceOf(NSScreen screen)
    {
        var space = screen.ColorSpace;
        Held[screen] = (Display(screen), space, screen.Frame);
        return space;
    }
}
