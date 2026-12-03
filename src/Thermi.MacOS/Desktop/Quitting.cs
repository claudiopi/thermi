using CoreFoundation;
using Microsoft.Extensions.Logging;

namespace Thermi.MacOS.Desktop;

/// <summary>
/// macOS's Quit, by an Apple Event, as Activity Monitor's Quit and the Dock's send it, and loginwindow's at logout, restart
/// and shutdown, answered once what waits is written: AppKit lets an app answer later, running its loop meanwhile. The
/// answer is always yes, whatever the end met, as a refusal would cancel the person's logout.
/// </summary>
internal static partial class Quitting
{
    public static NSApplicationTerminateReply Later(NSApplication app, Func<Task> end, ILogger log)
    {
        _ = AnswerAsync(app, end, log);
        return NSApplicationTerminateReply.Later;
    }

    // Off AppKit's thread, whose loop runs only what macOS lets through while it waits for the answer, and the answer goes
    // back to it.
    private static async Task AnswerAsync(NSApplication app, Func<Task> end, ILogger log)
    {
        try
        {
            await Task.Run(end).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whatever the end met, macOS still gets its answer, after the log says what was lost.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            EndFailed(log, ex);
        }

        DispatchQueue.MainQueue.DispatchAsync(() => app.ReplyToApplicationShouldTerminate(true));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "thermi quit as macOS asked, with what waited to be written not all written")]
    private static partial void EndFailed(ILogger logger, Exception exception);
}
