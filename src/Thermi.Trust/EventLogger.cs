using System.ComponentModel;
using System.Diagnostics;
using System.Security;
using Microsoft.Extensions.Logging;

namespace Thermi.Trust;

/// <summary>
/// The Application event log, under the sensor service's source, which thermi's install registers and its uninstall
/// removes: where the processes that run as SYSTEM or raised log beside their file, and alone where they have none
/// (docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md). A file in the user's folder would be written as
/// administrator where the user can put a link, which sends the writes, and a roll's deletes, anywhere.
/// </summary>
public sealed class EventLogger(string source) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        var type = logLevel == LogLevel.Information ? EventLogEntryType.Information
            : logLevel == LogLevel.Warning ? EventLogEntryType.Warning
            : EventLogEntryType.Error;
        var message = exception is null ? formatter(state, exception) : $"{formatter(state, exception)}{Environment.NewLine}{exception}";
        try
        {
            // WriteEntry registers a missing source itself for an administrator, which would leave one behind a remove.
            if (EventLog.SourceExists(source))
            {
                EventLog.WriteEntry(source, message, type);
            }
        }
        // A source a standard user cannot look up, or a full log: the fix matters more than its log.
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or SecurityException)
        {
            return;
        }
    }
}
