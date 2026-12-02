using Thermi.App.Sensors;
using Thermi.Core.Frames;
using Thermi.Linux.Frames;

namespace Thermi.Linux.Gnome;

/// <summary>
/// The apps' windows on GNOME, which only the extension can tell (<c>Shell.Windows</c>). Each front asks again and reads
/// the last answer, as the main loop never waits on the Shell: the game follows a second late. An extension of an
/// earlier protocol, which the Shell keeps until the next sign-in, answers none, and so tells no game.
/// </summary>
internal sealed class ShellApps(Gio.DBusConnection bus, AppProcesses processes) : IFrontApps
{
    private volatile IReadOnlyList<ShellWindow> _windows = [];
    private bool _asking;

    public FrontWindow? Front()
    {
        if (!_asking)
        {
            _asking = true;
            _ = AskAsync();
        }

        var windows = _windows;
        var front = windows.FirstOrDefault(window => window.Focused);
        if (front is not null && AppProcesses.IsThermi(front.Process))
        {
            front = windows.FirstOrDefault(window => window.Shown && !AppProcesses.IsThermi(window.Process));
        }

        return front is null ? null : new FrontWindow(front.Process, front.Monitor, front.Fills);
    }

    public IReadOnlyList<AppWindow> Windows(FrameRate rate) =>
    [
        .. _windows.Where(window => window.Shown && (window.Process == rate.Process || window.Process == rate.Parent)
                && !AppProcesses.IsThermi(window.Process))
            .Select(window => new AppWindow(window.Monitor, window.Fills, window.Process == rate.Process)),
    ];

    public AppName NameOf(FrameRate rate) => processes.NameOf(rate, process => _windows.Any(window => window.Process == process));

    // A call that fails, as to an extension of an earlier protocol or none, leaves no windows.
    private async Task AskAsync()
    {
        try
        {
            var answer = await bus.CallAsync(ShellLink.Shell, ShellLink.ObjectPath, ShellLink.Interface, "Windows", GLib.Variant.NewTuple([]));
            var windows = answer.GetChildValue(0);
            _windows = [.. Enumerable.Range(0, (int)windows.NChildren()).Select(at => windows.GetChildValue((nuint)at)).Select(each => new ShellWindow(
                each.GetChildValue(0).GetInt32(),
                each.GetChildValue(1).GetInt32(),
                each.GetChildValue(2).GetBoolean(),
                each.GetChildValue(3).GetBoolean(),
                each.GetChildValue(4).GetBoolean()))];
        }
        catch (GLib.GException)
        {
            _windows = [];
        }
        finally
        {
            _asking = false;
        }
    }

    private sealed record ShellWindow(int Process, int Monitor, bool Fills, bool Focused, bool Shown);
}
