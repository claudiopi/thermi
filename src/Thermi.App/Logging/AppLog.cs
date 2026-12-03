using Microsoft.Extensions.Logging;
using Thermi.Core.Bridge;

namespace Thermi.App.Logging;

/// <summary>The events of what any OS's host shares, declared once with their level and text, as the hosts' own are.</summary>
internal static partial class AppLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "The settings file cannot be watched")]
    public static partial void WatchFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The settings could not be read or written")]
    public static partial void SettingsFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Find it ended: {Outcome}, {Seconds} s after the last reading, the service {State}")]
    public static partial void FanFinderEnded(this ILogger logger, Core.Sensors.FanFinderOutcome outcome, double seconds, Core.Tray.ServiceState state);

    [LoggerMessage(Level = LogLevel.Error, Message = "Reading the sensors failed")]
    public static partial void SensorsFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "A package changed thermi's files: the overlay hands over to them at this quiet moment")]
    public static partial void HandingOver(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The sensors' connection was lost after {Seconds} s without readings: {Reason}")]
    public static partial void SensorsLost(this ILogger logger, double seconds, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "The sensors' connection came back {Seconds} s after it was lost")]
    public static partial void SensorsBack(this ILogger logger, double seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No readings came for {Seconds} s, then they came again")]
    public static partial void ReadingsPaused(this ILogger logger, double seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "The window could not read the sensors' snapshot; it shows the last it read until one reads")]
    public static partial void SnapshotUnread(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ping {Host}: {Outcome}")]
    public static partial void PingChanged(this ILogger logger, string host, string outcome);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ping {Host} failed")]
    public static partial void PingFailed(this ILogger logger, string host, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "input {Input}")]
    public static partial void Input(this ILogger logger, string input);

    [LoggerMessage(Level = LogLevel.Critical, Message = "thermi {Version} ended on an error")]
    public static partial void Ended(this ILogger logger, string version, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi {Version} on {Os}, {Architecture}, {Rights}")]
    public static partial void Started(this ILogger logger, string version, string os, string architecture, string rights);

    /// <summary>A call of the window's page that failed: a refusal as a warning, and what the host did not expect as an error.</summary>
    public static void PageCallFailed(this ILogger logger, FailedCall failed)
    {
        ArgumentNullException.ThrowIfNull(failed);
        if (failed.Refused)
        {
            PageCallRefused(logger, failed.Method, failed.Id, failed.Error);
        }
        else
        {
            PageCallBroke(logger, failed.Method, failed.Id, failed.Error);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The window's page called {Method}, call {Id}, which was refused")]
    private static partial void PageCallRefused(ILogger logger, string? method, string? id, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The window's page called {Method}, call {Id}, which failed")]
    private static partial void PageCallBroke(ILogger logger, string? method, string? id, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The window's page threw: {Error}")]
    public static partial void PageThrew(this ILogger logger, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi's first start placed the first overlay at {Spot}, offset {Offset}")]
    public static partial void FirstPlaced(this ILogger logger, Core.Settings.SnapSpot spot, int? offset);
}
