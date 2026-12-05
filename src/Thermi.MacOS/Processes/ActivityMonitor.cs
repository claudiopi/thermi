namespace Thermi.MacOS.Processes;

/// <summary>A Mac's Activity Monitor.</summary>
internal static class ActivityMonitor
{
    private const string App = "/System/Applications/Utilities/Activity Monitor.app";

    /// <summary>Opens it through Launch Services, which AppKit only does on its main thread.</summary>
    public static void Open()
    {
        using var monitor = NSUrl.FromFilename(App);
        _ = NSWorkspace.SharedWorkspace.OpenUrl(monitor);
    }
}
