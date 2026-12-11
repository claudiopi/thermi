using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Thermi.App.Sensors;
using Thermi.Core.Frames;

namespace Thermi.Linux.Frames;

/// <summary>
/// What a process that presents is, from its files under <c>/proc</c>, the person's own: the program it runs, and whether
/// the PC knows it as a game, as it lies in a launcher's library (<see cref="GameLibraries"/>) or Steam started it, which
/// names its app in the process's environment. A game under Wine or Proton runs Wine's loader, so its program is the
/// Windows path Wine was given, which lies in the library as on Windows, while Proton's own loader lies there too. The
/// service tells no parent on Linux, so a process is named by its own program. Reading another's command line or environment
/// waits on its memory, which a hung or hostile process can hold, so they are read on a thread of their own and the name
/// comes a second later; only so much of each is read.
/// </summary>
internal sealed class AppProcesses
{
    private const int MostArguments = 4096;
    private const int MostEnvironment = 256 * 1024;
    private const int LongestName = 255;

    private static readonly byte[] SteamAppId = "SteamAppId="u8.ToArray();

    private static readonly char[] Separators = ['/', '\\'];

    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(1);

    private static readonly string? Ours = Environment.ProcessPath;

    private readonly TimeProvider _time;
    private readonly AppNames _names;
    private readonly ConcurrentDictionary<int, AppName> _read = new();
    private readonly ConcurrentDictionary<int, bool> _reading = new();
    private readonly Dictionary<int, (bool Thermi, DateTimeOffset At)> _known = [];

    public AppProcesses(TimeProvider time)
    {
        _time = time;
        _names = new AppNames(time, Named);
    }

    public AppName NameOf(FrameRate rate, Func<int, bool> hasWindow) => _names.NameOf(rate, hasWindow);

    public bool IsThermi(int process) => process == Environment.ProcessId || Known(process).Thermi;

    /// <summary>The name the kernel gives the process's program, as a desktop's own is told by; null where it is gone or another's.</summary>
    public static string? Command(int process)
    {
        try
        {
            return File.ReadAllText(Proc(process, "comm")).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Whether it is thermi, kept a minute, as it is asked of every window each second.
    private (bool Thermi, DateTimeOffset At) Known(int process)
    {
        var now = _time.GetUtcNow();
        if (_known.TryGetValue(process, out var known) && now - known.At < Kept)
        {
            return known;
        }

        foreach (var stale in _known.Where(pair => now - pair.Value.At >= Kept).Select(pair => pair.Key).ToList())
        {
            _known.Remove(stale);
        }

        known = (Ours is not null && Program(process) == Ours, now);
        _known[process] = known;
        return known;
    }

    private AppName? Named(int process)
    {
        if (_read.TryRemove(process, out var name))
        {
            return name;
        }

        if (_reading.TryAdd(process, true))
        {
            _ = Task.Run(() =>
            {
                try
                {
                    _read[process] = Read(process);
                }
                finally
                {
                    _reading.TryRemove(process, out _);
                }
            });
        }

        return null;
    }

    private static AppName Read(int process)
    {
        var program = Program(process);
        var first = Entries(process, "cmdline", MostArguments).FirstOrDefault();
        var windows = first is not null && first.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? first : null;
        var shown = (windows ?? program)?.Split(Separators)[^1];
        var folder = GameLibraries.FolderOf(windows ?? program);
        return new AppName(
            shown?[..Math.Min(shown.Length, LongestName)],
            folder is not null || SteamApp(process),
            folder?[..Math.Min(folder.Length, LongestName)]);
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
    // Only that entry is decoded, so no other value of the environment is kept.
    private static bool SteamApp(int process)
    {
        var environment = Bytes(process, "environ", MostEnvironment);
        foreach (var entry in environment.AsSpan().Split((byte)0))
        {
            var each = environment.AsSpan(entry);
            if (each.StartsWith(SteamAppId) && long.TryParse(each[SteamAppId.Length..], CultureInfo.InvariantCulture, out var app))
            {
                return app > 0;
            }
        }

        return false;
    }

    // A file of /proc of strings each ended by a zero, none where the process is gone or another person's.
    private static string[] Entries(int process, string file, int most) =>
        Encoding.UTF8.GetString(Bytes(process, file, most)).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private static byte[] Bytes(int process, string file, int most)
    {
        try
        {
            using var stream = File.OpenRead(Proc(process, file));
            var bytes = new byte[most];
            var read = stream.ReadAtLeast(bytes, most, throwOnEndOfStream: false);
            return bytes[..read];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string Proc(int process, string file) => $"/proc/{process.ToString(CultureInfo.InvariantCulture)}/{file}";
}
