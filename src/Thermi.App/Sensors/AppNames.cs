using Thermi.Core.Frames;

namespace Thermi.App.Sensors;

/// <summary>
/// The program that shows an app's window, and whether the OS knows it as a game: the process that presents, when it has
/// a window, though minimized or behind another, or else, as a browser's child, the one that started it. A name is kept a
/// minute when it is the process's own, and a few seconds when it is the parent's, as one that shows no window yet may
/// show one in a moment, while asking costs a walk of every window. <paramref name="named"/> names a process, or says
/// null while its name is still being read, which is asked again the next second while the last name stands.
/// </summary>
internal sealed class AppNames(TimeProvider time, Func<int, AppName?> named)
{
    private static readonly TimeSpan NameKept = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan ParentKept = TimeSpan.FromSeconds(5);

    private readonly Dictionary<(int Process, int Parent), (AppName Name, DateTimeOffset At, bool Own)> _names = [];

    public AppName NameOf(FrameRate rate, Func<int, bool> hasWindow)
    {
        var now = time.GetUtcNow();
        var key = (rate.Process, rate.Parent);
        var kept = _names.TryGetValue(key, out var known);
        if (kept && now - known.At < (known.Own ? NameKept : ParentKept))
        {
            return known.Name;
        }

        foreach (var stale in _names.Where(pair => now - pair.Value.At >= 2 * NameKept).Select(pair => pair.Key).ToList())
        {
            _names.Remove(stale);
        }

        // A name being read again keeps the last one meanwhile, so the game is not lost for that second.
        var own = rate.Parent == 0 || hasWindow(rate.Process);
        if (named(own ? rate.Process : rate.Parent) is not { } name)
        {
            return kept ? known.Name : new AppName(null, false);
        }

        _names[(rate.Process, rate.Parent)] = (name, now, own);
        return name;
    }
}
