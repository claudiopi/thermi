using Thermi.Core.Frames;
using Windows.Win32;

namespace Thermi.Windows.Win32.Games;

/// <summary>
/// The programs that show a window on the desktop, minimized or on another virtual desktop too, as the person picks one to
/// mark: neither thermi's nor a process a thermi started, nor the shell's, each named by its file and told a game as
/// <see cref="KnownGames"/> knows one.
/// </summary>
internal static class RunningApps
{
    public static IReadOnlyList<AppName> List(KnownGames games)
    {
        var processes = new HashSet<uint>();
        PInvoke.EnumWindows(
            (window, _) =>
            {
                if (FrontApp.AnApps(window) && PInvoke.GetWindowThreadProcessId(window, out var process) != 0)
                {
                    processes.Add(process);
                }

                return true;
            },
            0);
        return
        [
            .. processes.Where(process => !FrontApp.Thermis(process) && !FrontApp.IsShell(process))
                .Select(HiddenWindow.PathOf).OfType<string>()
                .Select(path => new AppName(Path.GetFileName(path), games.IsGame(path))),
        ];
    }
}
