using Microsoft.Win32;
using Thermi.Core.Frames;

namespace Thermi.Windows.Win32.Games;

/// <summary>
/// Whether Windows knows a program as a game: Xbox Game Bar's store of games holds an entry of a game for its file, as it
/// does for every game it has seen played, or the program lies in a game library's folder (<see cref="GameLibraries"/>).
/// The store is read again a minute after the last read at most, as each read lists all of its entries.
/// </summary>
internal sealed class KnownGames(TimeProvider time, string store = KnownGames.Store)
{
    /// <summary>Game Bar's store under the user's own hive, one key for each program it matched.</summary>
    public const string Store = @"System\GameConfigStore\Children";

    // The store's kind of an entry for a game; another kind marks a program the person told Game Bar is none.
    private const int GameEntry = 1;

    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private HashSet<string>? _games;
    private DateTimeOffset _read;

    public bool IsGame(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        if (GameLibraries.Holds(path))
        {
            return true;
        }

        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (_games is null || now - _read >= Kept)
            {
                (_games, _read) = (Read(store), now);
            }

            return _games.Contains(path);
        }
    }

    // A program the store matched carries its full path; the rest of its entries are titles not seen on this PC.
    private static HashSet<string> Read(string store)
    {
        var games = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var children = Registry.CurrentUser.OpenSubKey(store);
        foreach (var name in children?.GetSubKeyNames() ?? [])
        {
            using var child = children!.OpenSubKey(name);
            if (child?.GetValue("Type") is int kind && kind == GameEntry && child.GetValue("MatchedExeFullPath") is string { Length: > 0 } path)
            {
                games.Add(path);
            }
        }

        return games;
    }
}
