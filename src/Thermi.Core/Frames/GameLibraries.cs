namespace Thermi.Core.Frames;

/// <summary>
/// The folders game launchers install their games in, on Windows and on Linux alike: a program under one is a game. Each is
/// a run of folder names, matched without case anywhere in the program's path.
/// </summary>
public static class GameLibraries
{
    private static readonly string[][] Folders =
    [
        ["steamapps", "common"],
        ["Epic Games"],
        ["GOG Galaxy", "Games"],
        ["GOG Games"],
        ["XboxGames"],
        ["EA Games"],
        ["Ubisoft Game Launcher", "games"],
        ["Battle.net"],
        ["Riot Games"],
        ["Heroic"],
        ["Lutris"],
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
        return Folders.Any(run => Enumerable.Range(0, Math.Max(0, folders.Length - run.Length + 1))
            .Any(at => run.Select((name, index) => string.Equals(folders[at + index], name, StringComparison.OrdinalIgnoreCase)).All(same => same)));
    }
}
