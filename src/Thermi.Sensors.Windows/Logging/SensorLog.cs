using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Thermi.Sensors.Windows.Logging;

/// <summary>
/// The lines <c>thermi-sensors</c> writes, each made where it happens and said at the level of the event log's entry it
/// always was, so its file and the event log get the same words (docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md).
/// </summary>
internal static partial class SensorLog
{
    [LoggerMessage(Message = "{Said}")]
    public static partial void Said(this ILogger logger, LogLevel level, string said);

    /// <summary>A line at the level of its event log's entry, as the service's parts say one.</summary>
    public static void Say(this ILogger logger, string said, EventLogEntryType type)
    {
        var level = type switch
        {
            EventLogEntryType.Error or EventLogEntryType.FailureAudit => LogLevel.Error,
            EventLogEntryType.Warning => LogLevel.Warning,
            EventLogEntryType.Information or EventLogEntryType.SuccessAudit => LogLevel.Information,
            _ => LogLevel.Information,
        };
        logger.Said(level, said);
    }

    /// <summary>What they are handed to say a warning.</summary>
    public static Action<string> Warns(this ILogger logger) => said => logger.Said(LogLevel.Warning, said);
}
