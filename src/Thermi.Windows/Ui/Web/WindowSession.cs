using Thermi.App.Link;
using Thermi.App.Window;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Translations;
using Thermi.Windows.Overlay;
using Thermi.Windows.Logging;
using Thermi.Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Thermi.Windows.Ui.Web;

/// <summary>
/// The window for as long as it is open, on its own thread: the editor, the bridge, the page and the window, the beacon
/// that the overlay and a second <c>thermi settings</c> find, and the link to the overlay.
/// </summary>
internal static class WindowSession
{
    /// <summary>Shows the window and returns once it has closed; a failure on its thread is thrown here.</summary>
    public static void Run(WindowStart start)
    {
        var turn = new WindowTurn();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(turn);
        try
        {
            var editor = new WindowEditor(start.Settings, turn.Post, start.Environment.Log, start.Time);
            var chart = new ChartHistory(start.Time);
            using var bridge = new WindowBridge(start, editor, chart, turn.Post);
            using var page = new WebPage(bridge, start.Environment.Log, start.Time);
            using var window = new WebWindow(start, turn, page);
            bridge.Window = window.Hwnd;
            window.DesktopChanged = bridge.DesktopChanged;
            editor.Changed += (_, _) => window.Theme(editor.Config.WindowTheme);
            using var link = new WindowEnd(chart, editor, bridge.Pick, bridge.Tell, start.Time, Tell);
            bridge.Link = link;
            window.Shown = link.Shown;
            using var beacon = new SettingsBeacon(_ => window.Raise(), start.Environment.Log) { Received = link.Received };
            void Arrived(object? sender, EventArgs e)
            {
                turn.Post(bridge.Arrived);
            }

            start.Environment.Sensors.Received += Arrived;

            // The window is already open to the overlay, by its mutex: "show" brings every overlay up while it is.
            OverlayHost.AskToShow();
            // With no history in 500 ms the charts start with gaps.
            HiddenWindow.Send(HiddenWindow.HostClass, new HistoryAsked());
            window.Run();
            start.Environment.Sensors.Received -= Arrived;
            editor.EndGesture();
            editor.Detach();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    /// Whether WebView2's library, which thermi ships, could not load, which the window then says before it would open:
    /// Smart App Control refuses a copy whose signature is gone, and a file gone or damaged fails the same way.
    /// </summary>
    public static bool Refused(WindowStart start)
    {
        try
        {
            start.Environment.LoadWebView();
            return false;
        }
        catch (Exception ex) when (ex is FileLoadException or FileNotFoundException or BadImageFormatException)
        {
            start.Environment.Log.WebViewRefused(ex);
            CannotOpen(start, WindowText.WebViewRefused, MESSAGEBOX_STYLE.MB_OK);
            return true;
        }
    }

    /// <summary>The message box that shows in place of the window, with no window to own it.</summary>
    public static MESSAGEBOX_RESULT CannotOpen(WindowStart start, WindowText why, MESSAGEBOX_STYLE answers) =>
        start.Environment.Box(
            HWND.Null,
            start.Texts.Of(why),
            start.Texts.Of(WindowText.WebViewMissingTitle),
            answers | MESSAGEBOX_STYLE.MB_ICONWARNING | MESSAGEBOX_STYLE.MB_SETFOREGROUND);

    // Off the window's thread, so a busy overlay never holds the page.
    private static void Tell(WindowMessage message) => _ = Task.Run(() => HiddenWindow.Send(HiddenWindow.HostClass, message));
}
