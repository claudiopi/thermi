using Thermi.App.Sensors;
using Thermi.Core.Frames;

namespace Thermi.Linux.Frames;

internal sealed record ToldWindow(int Process, int Monitor, bool Fills, bool Focused, bool Shown);

/// <summary>
/// The apps' windows of a desktop that tells them, where no program may ask Wayland itself: top first, as GNOME's extension
/// and KWin's script tell them, or the one with the keys first, as Sway's tree, which has no stacking order. The window in
/// front is the one with the keys, or the first shown where thermi's has them, as on Windows; the main loop reads the last
/// list told, and the game follows a second late.
/// </summary>
internal abstract class ToldApps(AppProcesses processes) : IFrontApps
{
    /// <summary>The most windows kept of a list told, which any program of the session may make as long as it likes.</summary>
    protected const int MostWindows = 256;

    private volatile IReadOnlyList<ToldWindow> _windows = [];

    /// <summary>The last windows told, which a desktop that stops telling, or answers no longer, leaves empty.</summary>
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

    public virtual FrameBlock? Blocked => null;

    protected abstract void Ask();
}

/// <summary>
/// A desktop asked again at each front, one ask at a time, as the main loop never waits on it; an ask that fails tells no
/// windows.
/// </summary>
internal abstract class AskedApps(AppProcesses processes) : ToldApps(processes)
{
    private volatile bool _asking;

    protected sealed override void Ask()
    {
        if (!_asking)
        {
            _asking = true;
            _ = AskedAsync();
        }
    }

    // Internal too, so a test asks once and reads what the desktop told.
    protected internal abstract Task<IReadOnlyList<ToldWindow>> AskAsync();

    private async Task AskedAsync()
    {
        try
        {
            Told = await AskAsync();
        }
        finally
        {
            _asking = false;
        }
    }
}
