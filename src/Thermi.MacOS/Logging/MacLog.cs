using Microsoft.Extensions.Logging;
using Thermi.Core.Settings;
using Thermi.Core.Tray;

namespace Thermi.MacOS.Logging;

/// <summary>The events of thermi's overlay on macOS, declared once with their level and text.</summary>
internal static partial class MacLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "A paint, or what was posted to the main thread, failed")]
    public static partial void PaintFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The pointer on an overlay could not be handled")]
    public static partial void PointerFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The overlay's menu could not do {Entry}")]
    public static partial void MenuFailed(this ILogger logger, MenuEntry entry, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Another overlay runs for this person: this one ends")]
    public static partial void AlreadyRunning(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Carbon gave no hot key for Esc ({Status}): Esc puts no drag back")]
    public static partial void EscapeRefused(this ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The window server keeps the pointer's shape to the active app: over the overlays it stays the arrow")]
    public static partial void CursorRefused(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "The system took the pointer from a press, as {Why}: the drag goes back")]
    public static partial void PointerTaken(this ILogger logger, string why);

    // Information, as a person's log is the one place a press on a real pointer tells how it went.
    [LoggerMessage(Level = LogLevel.Information, Message = "A press began on overlay {Overlay} at {Cursor}, its corner at {Corner}, holding {Held}")]
    public static partial void PressBegan(this ILogger logger, int overlay, Position cursor, Position corner, string held);

    [LoggerMessage(Level = LogLevel.Information, Message = "A press of overlay {Overlay} ended, {How}, after {Drags} drag events, the pointer at {Cursor}")]
    public static partial void PressEnded(this ILogger logger, int overlay, string how, int drags, Position cursor);

    [LoggerMessage(Level = LogLevel.Information, Message = "The menu of overlay {Overlay} closed {Milliseconds} ms after it opened, an entry chosen: {Chosen}")]
    public static partial void MenuClosed(this ILogger logger, int overlay, long milliseconds, bool chosen);

    [LoggerMessage(Level = LogLevel.Information, Message = "AppKit cancelled a press of overlay {Overlay}: the drag goes back")]
    public static partial void PressCancelled(this ILogger logger, int overlay);

    [LoggerMessage(Level = LogLevel.Information, Message = "Esc put every press back")]
    public static partial void Escaped(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "While a press holds, the windows above the overlay at the pointer are {Windows}")]
    public static partial void WindowsAbove(this ILogger logger, string windows);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi left the front while its menu was open, for {App}, which then has its keys")]
    public static partial void MenuLostFront(this ILogger logger, string app);

    [LoggerMessage(
        Level = LogLevel.Debug,
        Message = "A press over overlay {Overlay} went to another app, the overlay letting it through: {Through}; at the pointer, front to back: {Windows}")]
    public static partial void PressedElsewhere(this ILogger logger, int overlay, bool through, string windows);

    [LoggerMessage(Level = LogLevel.Debug, Message = "The menu bar's item {Name} drew again, made now: {Fresh}")]
    public static partial void MenuBarItemDrawn(this ILogger logger, string name, bool fresh);

    [LoggerMessage(Level = LogLevel.Warning, Message = "What the overlay tells agents could not be written to {Path}")]
    public static partial void StateNotWritten(this ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "The app opened from {Program} registered its agents, which launchd answered with {Exit}: {Said}")]
    public static partial void Registered(this ILogger logger, string program, int exit, string said);

    [LoggerMessage(Level = LogLevel.Warning, Message = "launchd starts no overlay's agent ({Said}): the overlay runs as a program of its own")]
    public static partial void RunsAlone(this ILogger logger, string said);

    [LoggerMessage(Level = LogLevel.Information, Message = "The app opened while the overlay's agent was starting: its open went to it once it listened")]
    public static partial void HandedToStarting(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The app runs from {Program}, which will not stay: it registers no agents there")]
    public static partial void NotInstalled(this ILogger logger, string program);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The main thread ran {What} {Waited:0} ms after it was posted, for {Took:0} ms, the garbage collector pausing {Paused:0} ms meanwhile")]
    public static partial void MainThreadHeld(this ILogger logger, string what, double waited, double took, double paused);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A reading reached thermi {Gap:0} ms after the last")]
    public static partial void ReadingLate(this ILogger logger, double gap);
}
