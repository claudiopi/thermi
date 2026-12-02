namespace Thermi.Core.Frames;

/// <summary>
/// The folders game launchers install their games in, on Windows and on Linux alike: a program in a game's own folder under
/// one is a game. Each is a run of folder names, matched without case anywhere in the program's path, and some hold the
/// launcher's own folder beside the games, which is none.
/// </summary>
public static class GameLibraries
{
    private static readonly (string[] Run, string[] Launcher)[] Folders =
    [
        (["steamapps", "common"], []),
        (["Epic Games"], ["Launcher", "DirectXRedist"]),
        (["GOG Galaxy", "Games"], []),
        (["GOG Games"], []),
        (["XboxGames"], []),
        (["EA Games"], []),
        (["Ubisoft Game Launcher", "games"], []),
        (["Riot Games"], ["Riot Client"]),
        (["Games", "Heroic"], []),
    ];

    /// <summary>Whether the program at <paramref name="path"/>, a full path with either OS's separators, lies in a game library.</summary>
    public static bool Holds(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var folders = parts.Length > 0 ? parts[..^1] : [];
        return Folders.Any(library => Enumerable.Range(0, Math.Max(0, folders.Length - library.Run.Length))
            .Any(at => Starts(folders, at, library.Run)
                && !library.Launcher.Contains(folders[at + library.Run.Length], StringComparer.OrdinalIgnoreCase)));
    }

    private static bool Starts(string[] folders, int at, string[] run) =>
        run.Select((name, index) => string.Equals(folders[at + index], name, StringComparison.OrdinalIgnoreCase)).All(same => same);
}
