namespace Thermi.Core.Frames;

/// <summary>An app running with a window; <paramref name="KnownGame"/> is whether the OS knows it as a game.</summary>
public sealed record RunningApp(string Name, bool KnownGame)
{
    /// <summary>Each program once, by its name without case, a game if any of its processes is known as one, in the order of their names.</summary>
    public static IReadOnlyList<RunningApp> Of(IEnumerable<AppName> running)
    {
        ArgumentNullException.ThrowIfNull(running);
        return
        [
            .. running.Where(app => app.Program is { Length: > 0 })
                .GroupBy(app => app.Program!, StringComparer.OrdinalIgnoreCase)
                .Select(same => new RunningApp(same.Key, same.Any(app => app.KnownGame)))
                .OrderBy(app => app.Name, StringComparer.OrdinalIgnoreCase),
        ];
    }
}
