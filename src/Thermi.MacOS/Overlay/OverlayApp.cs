using Microsoft.Extensions.Logging;
using Thermi.MacOS.Desktop;

namespace Thermi.MacOS.Overlay;

/// <summary>
/// What macOS asks of the overlay's app as a whole, as AppKit's delegate: opened again from the Finder, which asks for the
/// window; and to quit, as at logout. thermi then ends as Exit thermi does, writing what waits, and AppKit ends it with 0,
/// so launchd starts it again only at the next login.
/// </summary>
internal sealed class OverlayApp(Action reopened, Func<Task> quit, ILogger log) : NSApplicationDelegate
{
    /// <summary>The app's delegate until disposed, which AppKit holds only weakly.</summary>
    public static OverlayApp Serve(Action reopened, Func<Task> quit, ILogger log)
    {
        var app = new OverlayApp(reopened, quit, log);
        NSApplication.SharedApplication.Delegate = app;
        return app;
    }

    public override bool ApplicationShouldHandleReopen(NSApplication sender, bool hasVisibleWindows)
    {
        reopened();
        return false;
    }

    public override NSApplicationTerminateReply ApplicationShouldTerminate(NSApplication sender) => Quitting.Later(sender, quit, log);

    protected override void Dispose(bool disposing)
    {
        if (disposing && ReferenceEquals(NSApplication.SharedApplication.Delegate, this))
        {
            NSApplication.SharedApplication.Delegate = null!;
        }

        base.Dispose(disposing);
    }
}
