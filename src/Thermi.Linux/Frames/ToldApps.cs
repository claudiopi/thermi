using Thermi.App.Sensors;
using Thermi.Core.Frames;

namespace Thermi.Linux.Frames;

/// <summary>An app's window as a Wayland desktop tells it: its process, its monitor, whether it fills it, has the keys and shows.</summary>
internal sealed record ToldWindow(int Process, int Monitor, bool Fills, bool Focused, bool Shown);

/// <summary>
/// The apps' windows of a desktop that tells them, top first, as GNOME's extension and KWin's script do, where no program
/// may ask Wayland itself. The window in front is the one with the keys, or the highest shown where thermi's has them, as
/// on Windows; the main loop reads the last list told, and the game follows a second late.
/// </summary>
internal abstract class ToldApps(AppProcesses processes) : IFrontApps
{
    private volatile IReadOnlyList<ToldWindow> _windows = [];

    /// <summary>The last windows told, which a desktop that stops telling leaves empty.</summary>
    protected IReadOnlyList<ToldWindow> Told
    {
        get => _windows;
        set => _windows = value;
    }

    public FrontWindow? Front()
    {
        Ask();
        var windows = _windows;
        var front = windows.FirstOrDefault(window => window.Focused);
        if (front is not null && processes.IsThermi(front.Process))
        {
            front = windows.FirstOrDefault(window => window.Shown && !processes.IsThermi(window.Process));
        }

        return front is null ? null : new FrontWindow(front.Process, front.Monitor, front.Fills);
    }

    public IReadOnlyList<AppWindow> Windows(FrameRate rate) =>
    [
        .. _windows.Where(window => window.Shown && (window.Process == rate.Process || window.Process == rate.Parent)
                && !processes.IsThermi(window.Process))
            .Select(window => new AppWindow(window.Monitor, window.Fills, window.Process == rate.Process)),
    ];

    public AppName NameOf(FrameRate rate) => processes.NameOf(rate, process => _windows.Any(window => window.Process == process));

    /// <summary>Asks the desktop again, for the next second, where it tells only when asked.</summary>
    protected abstract void Ask();
}
