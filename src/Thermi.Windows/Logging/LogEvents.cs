using Microsoft.Extensions.Logging;
using Thermi.Core.Updates;

namespace Thermi.Windows.Logging;

/// <summary>
/// Every event the overlay and the window log, declared once with its level and text, so the log says only what is
/// here. Errors come with what failed; the debug events are what <c>--trace</c> follows from one process to the other.
/// </summary>
internal static partial class LogEvents
{
    [LoggerMessage(Level = LogLevel.Error, Message = "A window message failed")]
    public static partial void MessageFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "WebView2's runtime is missing: the settings window cannot open")]
    public static partial void WebViewMissing(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "WebView2's library did not load: the settings window cannot open")]
    public static partial void WebViewRefused(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Windows did not take the tray icon of {Item}; it is tried again every {Seconds} s")]
    public static partial void TrayIconRefused(this ILogger logger, string item, int seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "Start with Windows could not be read or changed")]
    public static partial void StartupFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Windows would not hand over what was pasted or dropped")]
    public static partial void PasteFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The overlay could not be started")]
    public static partial void OverlayStartFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "The taskbar settings could not be opened")]
    public static partial void TaskbarSettingsFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Target} could not be opened")]
    public static partial void OpenFailed(this ILogger logger, string target, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A message {Kind} from this thermi's own window could not be read, and was dropped")]
    public static partial void MessageUnread(this ILogger logger, string kind);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A message {Kind} from a window not of this thermi.exe was dropped; any more show only in a trace")]
    public static partial void MessageFromStranger(this ILogger logger, string kind);

    [LoggerMessage(Level = LogLevel.Debug, Message = "A message {Kind} from a window not of this thermi.exe was dropped")]
    public static partial void MessageFromStrangerAgain(this ILogger logger, string kind);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Windows refused to restart the overlay should it crash or hang: HRESULT {Result}")]
    public static partial void RestartRefused(this ILogger logger, int result);

    [LoggerMessage(Level = LogLevel.Error, Message = "The sensors could not be started")]
    public static partial void StartSensorsFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The jump list of thermi's icon could not be written: it keeps the last one")]
    public static partial void JumpListFailed(this ILogger logger, Exception error);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The sensors did not start: exit code {Code}, 1 when the service did not run in time or Windows refused, "
            + "3 when it is not installed, which reinstalling thermi fixes")]
    public static partial void StartSensorsEnded(this ILogger logger, int code);

    [LoggerMessage(Level = LogLevel.Error, Message = "thermi elevated {Verb} could not be started")]
    public static partial void ElevatedFailed(this ILogger logger, string verb, Exception error);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "thermi elevated {Verb} ended with exit code {Code}: 1 when the sensor service did not run in time, "
            + "3 when it is not installed, which reinstalling thermi fixes, 4 when the driver's installer could not be downloaded, "
            + "5 when it was not the pinned file, 6 when it failed or did not end in time, 7 when its folder was not safe, "
            + "8 when it installed and Windows must restart for it to load")]
    public static partial void ElevatedEnded(this ILogger logger, string verb, int code);

    [LoggerMessage(Level = LogLevel.Error, Message = "The window's page failed: {Kind}")]
    public static partial void PageFailed(this ILogger logger, string kind);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The window's size and place could not be read or kept")]
    public static partial void WindowPlaceFailed(this ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "As administrator, {Verb} ended with exit code {Code}")]
    public static partial void ElevatedModeEnded(this ILogger logger, string verb, int code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The driver's download was answered with HTTP {Status}")]
    public static partial void DriverDownloadRefused(this ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The driver's download failed: {Reason}")]
    public static partial void DriverDownloadFailed(this ILogger logger, string reason, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The driver's download ran past the pinned {Bytes} bytes")]
    public static partial void DriverDownloadTooLong(this ILogger logger, long bytes);

    [LoggerMessage(Level = LogLevel.Debug, Message = "paint")]
    public static partial void Painted(this ILogger logger);

    /// <summary>An overlay drew a new picture, which a paint that would show the same leaves out.</summary>
    [LoggerMessage(Level = LogLevel.Debug, Message = "draw")]
    public static partial void Drew(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "open settings")]
    public static partial void OpeningSettings(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "first frame {Milliseconds} ms")]
    public static partial void FirstFrame(this ILogger logger, long milliseconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi {From} hands over to {To}, which the service installed")]
    public static partial void HandingOver(this ILogger logger, ReleaseVersion from, ReleaseVersion to);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi {To} came up, so this overlay exits")]
    public static partial void HandedOver(this ILogger logger, ReleaseVersion to);

    [LoggerMessage(Level = LogLevel.Warning, Message = "thermi {To} could not take over, so this overlay stays and leaves it alone: {Why}")]
    public static partial void HandoverFailed(this ILogger logger, ReleaseVersion to, string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The service could not be sent code {Code}: {Why}")]
    public static partial void ServiceNotTold(this ILogger logger, int code, string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Restart to update reached no overlay, and none could be started")]
    public static partial void OverlayNotAsked(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The overlay did not come back on {Version} after Restart to update, so the window opens again")]
    public static partial void OverlayNotBack(this ILogger logger, string version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The window could not open again from {Program} after Restart to update: {Why}")]
    public static partial void WindowNotReopened(this ILogger logger, string program, string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The choice of updates {Verb} was not written: {Why}")]
    public static partial void UpdatesNotChanged(this ILogger logger, string verb, string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The user's sensor host {Path} did not start: {Why}")]
    public static partial void UserHostNotStarted(this ILogger logger, string path, string why);

    [LoggerMessage(Level = LogLevel.Information, Message = "thermi is installed for everyone now, so this per-user overlay hands over to {Launcher}")]
    public static partial void MovingToMachine(this ILogger logger, string launcher);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removing this user's per-user thermi, {Product}, now that thermi is installed for everyone")]
    public static partial void RemovingPerUser(this ILogger logger, string product);

    [LoggerMessage(Level = LogLevel.Warning, Message = "thermi could not move to the install for everyone: {Why}")]
    public static partial void MoveFailed(this ILogger logger, string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The taskbar's buttons could not be read, so the first overlay goes to the top right corner")]
    public static partial void TaskbarUnread(this ILogger logger, Exception error);
}
