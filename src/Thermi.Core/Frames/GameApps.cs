namespace Thermi.Core.Frames;

/// <summary>
/// The names of the programs the person marks to read as games: a program's file name, as <c>mpv.exe</c>, matched without
/// case and with or without <c>.exe</c>, so one name marks the same program on Windows and, under Proton, on Linux.
/// </summary>
public static class GameApps
{
    public const int MaxName = 64;

    public const int MaxApps = 32;

    private const string Exe = ".exe";

    public static bool Same(string first, string second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return string.Equals(Bare(first), Bare(second), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a name may be marked: up to <see cref="MaxName"/> characters, not blank, and no folder in it.</summary>
    public static bool IsName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Trim() is { Length: > 0 and <= MaxName } trimmed && trimmed == name
            && trimmed.IndexOfAny(['\\', '/', ':']) < 0 && Bare(trimmed).Length > 0;
    }

    /// <summary>The names as marked: each trimmed, the blank ones dropped, a name marked twice kept once, in the order first given.</summary>
    public static IReadOnlyList<string> Marked(IEnumerable<string?> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var marked = new List<string>();
        foreach (var name in names.Select(each => each?.Trim()).OfType<string>().Where(each => each.Length > 0))
        {
            if (!marked.Any(each => Same(each, name)))
            {
                marked.Add(name);
            }
        }

        return marked;
    }

    private static string Bare(string name) =>
        name.EndsWith(Exe, StringComparison.OrdinalIgnoreCase) ? name[..^Exe.Length] : name;
}
