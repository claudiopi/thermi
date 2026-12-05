using CoreFoundation;
using Microsoft.Extensions.Logging;

namespace Thermi.MacOS.Overlay;

/// <summary>
/// The watchdog of AppKit's main loop, as Windows restarts a hung overlay and systemd's watchdog does on Linux: each second
/// a thread of the pool asks the main loop to answer, and once it left <see cref="Patience"/> of them unanswered, painting
/// nothing and taking no click, the overlay ends as a crash does, which launchd's agent starts again. It counts the
/// seconds it asked, not a clock's, so the time the Mac slept, when nothing runs, never reads as a hang.
/// </summary>
internal sealed partial class MainLoopWatch : IDisposable
{
    public const int Patience = 30;

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    private readonly ILogger _log;
    private readonly ITimer _timer;
    private int _unanswered;

    public MainLoopWatch(TimeProvider time, ILogger log)
    {
        _log = log;
        _timer = time.CreateTimer(_ => Ask(), null, Every, Every);
    }

    public void Dispose() => _timer.Dispose();

    private void Ask()
    {
        if (Interlocked.Increment(ref _unanswered) > Patience)
        {
            Hung(_log, Patience);
#pragma warning disable RS0030 // Only a crash's end has launchd start the overlay again; a hung loop returns from nothing.
            Environment.FailFast($"AppKit's main loop answered nothing for {Patience} s.");
#pragma warning restore RS0030
        }

        // Through the main queue, which AppKit's loop drains: NSRunLoop's would make an object of Objective-C's each second.
        DispatchQueue.MainQueue.DispatchAsync(() => Volatile.Write(ref _unanswered, 0));
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "AppKit's main loop answered nothing for {Seconds} s: the overlay ends, and launchd starts it again")]
    private static partial void Hung(ILogger logger, int seconds);
}
