namespace Thermi.MacOS.Desktop;

/// <summary>
/// The monitors an app is full screen on: those a window of another app covers whole at the windows' own level, as an app
/// full screen in its Space does and a zoomed window, below the menu bar, never does. The window server lists every
/// window's bounds with no permission asked.
/// </summary>
internal static class FullScreen
{
    // kCGNormalWindowLevel, where apps' windows are.
    private const int AppLevel = 0;

    public static IReadOnlySet<string> Monitors(MacScreens screens)
    {
        var windows = WindowServer.Windows().Where(window => window.Level == AppLevel && window.Owner != Environment.ProcessId).ToList();
        return screens.Monitors
            .Where(monitor => windows.Exists(window => window.Bounds == monitor.Screen.Bounds))
            .Select(monitor => monitor.Screen.Id)
            .ToHashSet(StringComparer.Ordinal);
    }
}
