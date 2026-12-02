using Thermi.Core.Placement.Mirror;

namespace Thermi.App.Overlay;

/// <summary>
/// A host's windows or surfaces, one per overlay or copy <see cref="MirrorView"/> shows. Each shows one for good: one whose
/// place now holds another makes way for a new one, as monitors come and go.
/// </summary>
internal static class MirrorWindows
{
    public static void Keep<T>(List<T> windows, MirrorView view, Func<T, ShownOverlay> shows, Func<int, ShownOverlay, T> make, Action<T> drop)
    {
        for (var at = 0; at < Math.Min(windows.Count, view.Shown.Count); at++)
        {
            if (shows(windows[at]) != view.Shown[at])
            {
                drop(windows[at]);
                windows[at] = make(at, view.Shown[at]);
            }
        }

        while (windows.Count < view.Shown.Count)
        {
            windows.Add(make(windows.Count, view.Shown[windows.Count]));
        }

        while (windows.Count > view.Shown.Count)
        {
            drop(windows[^1]);
            windows.RemoveAt(windows.Count - 1);
        }
    }
}
