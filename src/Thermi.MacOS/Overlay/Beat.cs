namespace Thermi.MacOS.Overlay;

/// <summary>
/// thermi's second on a Mac, which nothing macOS does to save energy holds back: App
/// Nap naps an agent app whose windows are all hidden, and timer coalescing fires a timer late to batch it with others.
/// The tick's, the press watch's and the look's timers run on .NET's thread pool, so one activity of the whole process
/// keeps them all on time, every overlay hidden too, and still lets the Mac sleep when idle. It also says when the Mac
/// woke, as the readings are then read again at once.
/// </summary>
internal sealed class Beat(Action woke) : IDisposable
{
    // AppKit's user-initiated activity that still lets the Mac sleep when idle, which .NET's bindings lack.
    private const NSActivityOptions UserInitiatedAllowingIdleSystemSleep = NSActivityOptions.UserInitiated & ~NSActivityOptions.IdleSystemSleepDisabled;

    private readonly NSObject _activity = NSProcessInfo.ProcessInfo.BeginActivity(
        UserInitiatedAllowingIdleSystemSleep, "thermi shows its readings each second");

    private readonly NSObject _woke = NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(NSWorkspace.DidWakeNotification, _ => woke());

    public void Dispose()
    {
        _woke.Dispose();
        NSProcessInfo.ProcessInfo.EndActivity(_activity);
        _activity.Dispose();
    }
}
