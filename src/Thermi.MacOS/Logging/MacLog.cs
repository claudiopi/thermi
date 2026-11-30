using Microsoft.Extensions.Logging;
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

    [LoggerMessage(Level = LogLevel.Debug, Message = "While a press holds, the windows above the overlay at the pointer are {Windows}")]
    public static partial void WindowsAbove(this ILogger logger, string windows);

    [LoggerMessage(Level = LogLevel.Warning, Message = "What the overlay tells agents could not be written to {Path}")]
    public static partial void StateNotWritten(this ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "The app opened from {Program} registered its agents, which launchd answered with {Exit}: {Said}")]
    public static partial void Registered(this ILogger logger, string program, int exit, string said);

    [LoggerMessage(Level = LogLevel.Warning, Message = "launchd starts no overlay's agent ({Said}): the overlay runs as a program of its own")]
    public static partial void RunsAlone(this ILogger logger, string said);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The app runs from {Program}, which will not stay: it registers no agents there")]
    public static partial void NotInstalled(this ILogger logger, string program);
}
