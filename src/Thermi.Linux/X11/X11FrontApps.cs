using Thermi.App.Sensors;
using Thermi.Core.Frames;
using Thermi.Linux.Desktop;
using Thermi.Linux.Frames;

namespace Thermi.Linux.X11;

/// <summary>
/// The apps on an X11 desktop, as EWMH's window manager lists them, from which <see cref="FrontGame"/> tells the game: the
/// active window, or while one of thermi's is, the highest client under it that is shown; none for the desktop's or a
/// dock. A window's monitor is GDK's that holds its middle, and it fills it full screen, maximized or as large. The clients
/// are read once a second, as the front is asked, and the presenting apps' windows found among them.
/// </summary>
internal sealed class X11FrontApps(Gdk.Display display, Func<IReadOnlyCollection<uint>> ours, AppProcesses processes) : IFrontApps
{
    private IReadOnlyList<XClient> _clients = [];

    public FrontWindow? Front()
    {
        var (active, stacked) = XWindows.Clients(display);
        _clients = stacked;
        var shown = ours();
        var front = stacked.FirstOrDefault(client => client.Window == active);
        if (front.Window == 0 || Thermi(front, shown))
        {
            front = stacked.FirstOrDefault(client => !Thermi(client, shown) && !client.Shell && !client.Hidden);
        }

        return front.Window == 0 || front.Shell || front.Process == 0 || Placed(front) is not { } placed
            ? null
            : new FrontWindow(front.Process, placed.Monitor, placed.Fills);
    }

    public IReadOnlyList<AppWindow> Windows(FrameRate rate) =>
    [
        .. _clients.Where(client => client.Process != 0 && (client.Process == rate.Process || client.Process == rate.Parent)
                && !client.Shell && !client.Hidden && !AppProcesses.IsThermi(client.Process))
            .Select(client => Placed(client) is { } placed ? placed with { Own = client.Process == rate.Process } : (AppWindow?)null)
            .OfType<AppWindow>(),
    ];

    public AppName NameOf(FrameRate rate) => processes.NameOf(rate, process => _clients.Any(client => client.Process == process));

    private static bool Thermi(XClient client, IReadOnlyCollection<uint> shown) => shown.Contains(client.Window) || AppProcesses.IsThermi(client.Process);

    private AppWindow? Placed(XClient client)
    {
        if (XWindows.Placed(display, client.Window) is not var (x, y, width, height))
        {
            return null;
        }

        var scale = XWindows.Scale(display);
        var (middleX, middleY) = ((x + (width / 2)) / scale, (y + (height / 2)) / scale);
        var monitors = GdkMonitors.All();
        var at = monitors.ToList().FindIndex(monitor => monitor.Geometry.ContainsPoint(middleX, middleY));
        if (at < 0)
        {
            return null;
        }

        var room = monitors[at].Geometry;
        return new AppWindow(at + 1, client.Fills || (width >= room.Width * scale && height >= room.Height * scale), Own: false);
    }
}
