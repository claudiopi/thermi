using System.Globalization;
using System.Text;
using Thermi.Core.Frames;

namespace Thermi.Linux.Frames;

/// <summary>
/// What a process that presents is, from its files under <c>/proc</c>, the person's own: the program it runs, and whether
/// the PC knows it as a game, as it lies in a launcher's library (<see cref="GameLibraries"/>) or Steam started it, which
/// names its app in the process's environment. A game under Wine or Proton runs Wine's loader, so its program is the
/// Windows path Wine was given, which lies in the library as on Windows.
/// </summary>
internal sealed class AppProcesses(TimeProvider time)
{
    private static readonly TimeSpan NameKept = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan ParentKept = TimeSpan.FromSeconds(5);

    private static readonly string? Ours = Environment.ProcessPath;

    private readonly Dictionary<(int Process, int Parent), (AppName Name, DateTimeOffset At, bool Own)> _names = [];

    /// <summary>
    /// The program that shows the app's window, and whether the PC knows it as a game: the process that presents, when
    /// <paramref name="hasWindow"/> says it shows one, or else, as a browser's child, the one that started it. A name is
    /// kept a minute when it is the process's own, and a few seconds when it is the parent's, as one that shows no window
    /// yet may show one in a moment.
    /// </summary>
    public AppName NameOf(FrameRate rate, Func<int, bool> hasWindow)
    {
        var now = time.GetUtcNow();
        if (_names.TryGetValue((rate.Process, rate.Parent), out var known) && now - known.At < (known.Own ? NameKept : ParentKept))
        {
            return known.Name;
        }

        foreach (var stale in _names.Where(pair => now - pair.Value.At >= NameKept).Select(pair => pair.Key).ToList())
        {
            _names.Remove(stale);
        }

        var own = rate.Parent == 0 || hasWindow(rate.Process);
        var name = Named(own ? rate.Process : rate.Parent);
        _names[(rate.Process, rate.Parent)] = (name, now, own);
        return name;
    }

    /// <summary>Whether the process runs thermi's own program, as its overlay and its settings window do.</summary>
    public static bool IsThermi(int process) =>
        process == Environment.ProcessId || (Ours is not null && Program(process) is { } path && path == Ours);

    private static AppName Named(int process)
    {
        var program = Program(process);
        var windows = Entries(process, "cmdline").FirstOrDefault() is { } first && first.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? first : null;
        var shown = windows ?? program;
        return new AppName(
            shown?[(shown.LastIndexOfAny(['/', '\\']) + 1)..],
            GameLibraries.Holds(program) || GameLibraries.Holds(windows) || SteamApp(process));
    }

    private static string? Program(int process)
    {
        try
        {
            return File.ResolveLinkTarget(Proc(process, "exe"), returnFinalTarget: false)?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Steam names the app it starts in its environment, which every process the game starts inherits; 0 is Steam's own.
    private static bool SteamApp(int process) =>
        Entries(process, "environ").Any(entry => entry.StartsWith("SteamAppId=", StringComparison.Ordinal)
            && long.TryParse(entry.AsSpan("SteamAppId=".Length), out var app) && app > 0);

    // A file of /proc of strings each ended by a zero, none where the process is gone or another person's.
    private static string[] Entries(int process, string file)
    {
        try
        {
            return Encoding.UTF8.GetString(File.ReadAllBytes(Proc(process, file))).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string Proc(int process, string file) => $"/proc/{process.ToString(CultureInfo.InvariantCulture)}/{file}";
}
