using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;
using Serilog.Extensions.Logging;
using Thermi.Core.Install;

namespace Thermi.App.Logging;

/// <summary>
/// The logs of the overlay, the window and the agents' commands in the user's own folder, <c>%LOCALAPPDATA%\thermi</c> on
/// Windows, <c>~/.local/state/thermi</c> on Linux and <c>~/Library/Logs/thermi</c> on a Mac, where Console finds them:
/// <c>thermi.log</c>, <c>thermi-window.log</c> and <c>thermi-agents.log</c>,
/// which the agents' many short processes share. A process an administrator runs writes none there; Windows' services
/// write theirs through here too, in a folder only administrators change, and Linux's to the journal
/// (docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md). The Mac's service writes there only its updater's
/// <c>thermi-sensors.log</c>, a file of its own. Each written here rolls at 1 MB into numbered files, the three newest kept,
/// so a burst of errors never wipes what came before, and each but the agents' starts with what runs it. Information and
/// up always; with <c>--trace</c>, the debug events too.
/// Writing never throws: Serilog keeps a sink's failure to itself, and the overlay matters more than its log.
/// </summary>
internal static class ThermiLog
{
    public const long FileBytes = 1024 * 1024;

    public const int Files = 3;

    // Time from the injected clock, then its counter in seconds to the microsecond: the OS's performance counter, or on a
    // Mac the one that counts its sleep too, the same in every process that logs here, so the time from an input in the
    // window to the overlay's paint reads from their lines.
    private const string Line =
        "{Time:yyyy-MM-dd HH:mm:ss.fff zzz} {Counter:l} {ProcessId} {Level:u3} {SourceContext:l}: {Message:lj}{NewLine}{Exception}";

    public static string Folder { get; } = Path.Combine(
        OperatingSystem.IsLinux() ? UserFolders.State : OperatingSystem.IsMacOS() ? UserFolders.MacLogs : UserFolders.Local, "thermi");

    // A file per process: two processes rolling one shared file by its size race to rename it, and lose lines or files.
    public static string OverlayPath { get; } = Path.Combine(Folder, "thermi.log");

    public static string WindowPath { get; } = Path.Combine(Folder, "thermi-window.log");

    // The agents' commands are many short processes at once: they share one file, of what went wrong and what they changed.
    public static string AgentsPath { get; } = Path.Combine(Folder, "thermi-agents.log");

    /// <summary>
    /// The log at <paramref name="path"/>; what goes wrong, warnings and up, also to <paramref name="errors"/> where given.
    /// <paramref name="unshared"/> for a file one process kind writes, as SYSTEM's are: a shared file takes a named mutex,
    /// which from session 0 sits where any user can make it first and stall each write.
    /// </summary>
    public static ILoggerFactory Create(string path, TimeProvider time, bool trace, TextWriter? errors = null, bool unshared = false)
    {
        var configuration = new LoggerConfiguration()
            .MinimumLevel.Is(trace ? LogEventLevel.Debug : LogEventLevel.Information)
            .Enrich.With(new Stamp(time))
            .WriteTo.File(
                path,
                outputTemplate: Line,
                formatProvider: CultureInfo.InvariantCulture,
                fileSizeLimitBytes: FileBytes,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: Files,
                // The overlay's and the window's stay shared: a second thermi that only brings the open window to the front
                // writes a line or two.
                shared: !unshared);
        if (errors is not null)
        {
            configuration = configuration.WriteTo.Sink(new Echo(errors), LogEventLevel.Warning);
        }

        var logs = new SerilogLoggerFactory(configuration.CreateLogger(), dispose: true);
        if (Path.GetFileName(path) != Path.GetFileName(AgentsPath))
        {
            Started(logs.CreateLogger("thermi"));
        }

        return logs;
    }

    /// <summary>
    /// The line a process's log starts with: what a report needs to tell one PC's failure from another's, and nothing that
    /// names the PC, its user or its network. The agents' shared file has none, as its many short processes would bury
    /// their lines under it.
    /// </summary>
    private static void Started(Microsoft.Extensions.Logging.ILogger log)
    {
        var architecture = RuntimeInformation.ProcessArchitecture.ToString();
        log.Started(Version, RuntimeInformation.OSDescription, architecture, Environment.IsPrivilegedProcess ? "raised" : "not raised");
    }

    private static string Version => BuildVersion.Of(typeof(ThermiLog).Assembly);

    /// <summary>
    /// Runs a process's work and logs what escapes it, which then ends the process as it would have: otherwise a failure
    /// of the overlay or the window outside its message loop would leave nothing in the log. A failure on a thread of its
    /// own, as a timer's callback, ends the process without passing through here, so it is logged as .NET hands it
    /// over; that hook is gone before the work's own failure leaves, which is logged here, so nothing is logged twice.
    /// </summary>
    public static async Task<int> RunLoggedAsync(Microsoft.Extensions.Logging.ILogger log, Func<Task<int>> work)
    {
        void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
        {
            Unhandled(log, e);
        }

        AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
        try
        {
            return await work();
        }
        catch (Exception ex)
        {
            log.Ended(Version, ex);
            throw;
        }
        finally
        {
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
        }
    }

    /// <summary>What ends the process from another thread, logged before it does.</summary>
    internal static void Unhandled(Microsoft.Extensions.Logging.ILogger log, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            log.Ended(Version, ex);
        }
    }

    /// <summary>
    /// The counter's seconds to the microsecond, in whole numbers: a double loses the microseconds of a counter that has
    /// run for long.
    /// </summary>
    internal static string Counter(TimeProvider time)
    {
        var (ticks, frequency) = (time.GetTimestamp(), time.TimestampFrequency);
        return string.Create(CultureInfo.InvariantCulture, $"{ticks / frequency}.{ticks % frequency * 1_000_000 / frequency:D6}");
    }

    // A line a writer takes as the file does, among the trace's own lines where it is the standard error: formatted
    // whole, then written at once under the trace's lock, as the formatter writes in pieces a trace line could split.
    private sealed class Echo(TextWriter writer) : ILogEventSink
    {
        private readonly MessageTemplateTextFormatter _format = new(Line, CultureInfo.InvariantCulture);

        public void Emit(LogEvent logEvent)
        {
            using var line = new StringWriter(CultureInfo.InvariantCulture);
            _format.Format(logEvent, line);
            lock (TraceEvents.WholeLines)
            {
                writer.Write(line.ToString());
                writer.Flush();
            }
        }
    }

    // Serilog stamps each event from the system clock; the line takes its time from the injected one instead.
    private sealed class Stamp(TimeProvider time) : ILogEventEnricher
    {
        private readonly LogEventProperty _process = new("ProcessId", new ScalarValue(Environment.ProcessId));

        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("Time", time.GetLocalNow()));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("Counter", Counter(time)));
            logEvent.AddPropertyIfAbsent(_process);
        }
    }
}
