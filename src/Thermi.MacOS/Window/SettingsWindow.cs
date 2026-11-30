using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Overlay;
using WebKit;

namespace Thermi.MacOS.Window;

/// <summary>
/// The window and its page in WKWebView, as <see cref="PageScheme"/> serves it: no navigation away and no new window. The
/// page reaches C# only through <c>window.thermi</c>, which a script set before the page's own answers with the bridge;
/// the answers and the bridge's events are run in the page as WebKit's host must.
/// </summary>
internal sealed partial class SettingsWindow : IDisposable
{
    private readonly NSWindow _window;
    private readonly WKWebView _view;
    private readonly PageBridge _bridge;
    private readonly ILogger _log;
    private readonly TraceEvents? _trace;
    private readonly Action _closed;

    // AppKit and WebKit hold their delegates weakly.
    private readonly Events _events;
    private readonly Navigation _navigation;
    private readonly PageScheme _scheme = new();
    private readonly Messages _messages;
    private readonly App _app;
    private bool _loaded;
    private Action<bool> _shown = _ => { };

    // A coming in front the trace has not said yet, and the item it shows.
    private (bool Owed, string? Item) _fronted;

    // asked: the log, the trace and the item the window opens on, which the trace says once it shows.
    public SettingsWindow(PageBridge bridge, MacHost host, ThermiConfig config, (ILogger Log, TraceEvents? Trace, string? Item) asked, Action closed)
    {
        (_bridge, _log, _trace, _closed) = (bridge, asked.Log, asked.Trace, closed);
        _messages = new Messages(this);
        _app = new App(this);
        NSApplication.SharedApplication.Delegate = _app;
        _fronted = (true, asked.Item);
        var screens = MacScreens.Read();
        var place = FirstPlace(config, screens);
        var (least, lowest) = WindowRoom.Minimum(place);
        // The page runs under the title bar, whose three buttons sit at the start of the page's title row.
        const NSWindowStyle Style = NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable
            | NSWindowStyle.FullSizeContentView;
        var frame = screens.Cocoa(place.Left, place.Top, place.Width, place.Height);
        _window = new NSWindow(frame, Style, NSBackingStore.Buffered, false)
        {
            Title = "thermi",
            TitleVisibility = NSWindowTitleVisibility.Hidden,
            TitlebarAppearsTransparent = true,
            MinSize = new CGSize(least, lowest),
        };
        _window.ReleaseWhenClosed(false);
        _window.SetFrame(frame, false);
        _events = new Events(this);
        _window.Delegate = _events;
        _navigation = new Navigation(this);
        _view = Page(_window.ContentView!.Bounds, asked.Trace is not null);
        _view.NavigationDelegate = _navigation;
        _window.ContentView = _view;
        _bridge.Changed += OnChanged;
        _bridge.Readings += OnReadings;
        _bridge.Picked += OnPicked;
        host.Window = _window;
        host.DesktopChanged = bridge.DesktopChanged;
        using var url = new NSUrl(PageScheme.Origin + PageFiles.Index);
        using var request = new NSUrlRequest(url);
        using var loading = _view.LoadRequest(request);
    }

    public static void Menu(Texts texts) => NSApplication.SharedApplication.MainMenu = WindowMenu.Of(texts);

    /// <summary>The theme Settings chose, or the Mac's appearance while it chose none, which the page's light or dark mode follows.</summary>
    public static void Theme(WindowTheme theme) => NSApplication.SharedApplication.Appearance = theme switch
    {
        WindowTheme.Light => NSAppearance.GetAppearance(NSAppearance.NameAqua),
        WindowTheme.Dark => NSAppearance.GetAppearance(NSAppearance.NameDarkAqua),
        WindowTheme.System => null,
        _ => null,
    };

    /// <summary>Comes in front, focused, on <paramref name="item"/>, which the trace says once it is the key window.</summary>
    public void Raise(string? item)
    {
        _fronted = (true, item);
        if (_loaded)
        {
            Front();
        }
    }

    /// <summary>Writes what the settings still wait to write, before macOS ends the process it asked to quit.</summary>
    public Func<Task> Written { get; init; } = () => Task.CompletedTask;

    /// <summary>Tells <paramref name="shown"/> whether the window shows each time it is minimized or shown again.</summary>
    public void Follow(Action<bool> shown) => _shown = shown;

    public void Dispose()
    {
        _bridge.Changed -= OnChanged;
        _bridge.Readings -= OnReadings;
        _bridge.Picked -= OnPicked;
        _view.NavigationDelegate = null!;
        _window.Delegate = null!;
        NSApplication.SharedApplication.Delegate = null!;
        _view.Dispose();
        _window.Dispose();
        _navigation.Dispose();
        _events.Dispose();
        _messages.Dispose();
        _scheme.Dispose();
        _app.Dispose();
    }

    // Of the first overlay's monitor, as Core places the first window, in AppKit's points.
    private static PixelRect FirstPlace(ThermiConfig config, MacScreens screens) =>
        screens.Screens.Count == 0
            ? new PixelRect(0, 0, 1280, 800)
            : WindowRoom.First(config.Overlays.Count > 0 ? config : ThermiConfig.New, screens.Screens, []);

    // What a person could do to a browser and not to a window: zoom, go back, or open its tools, which stay with --trace, to
    // look into a fault.
    private WKWebView Page(CGRect bounds, bool tools)
    {
        using var configuration = new WKWebViewConfiguration();
        configuration.SetUrlSchemeHandler(_scheme, PageScheme.Scheme);
        using var source = new NSString(BridgeCalls.Client);
        using var script = new WKUserScript(source, WKUserScriptInjectionTime.AtDocumentStart, true);
        configuration.UserContentController.AddUserScript(script);
        configuration.UserContentController.AddScriptMessageHandler(_messages, BridgeCalls.WebKitHandler);
        return new WKWebView(bounds, configuration)
        {
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable,
            AllowsMagnification = false,
            AllowsBackForwardNavigationGestures = false,
            Inspectable = tools,
        };
    }

    // Shown once the page has loaded, so its first frame is already in the window's mode.
    private void Loaded()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        Front();
    }

    // In front of the app the person was in, as a window they asked for comes; the trace says it once the window is key.
    private void Front()
    {
        if (_window.IsMiniaturized)
        {
            _window.Deminiaturize(null);
        }

        _window.MakeKeyAndOrderFront(null);
#pragma warning disable CA1422 // macOS 14's activate() waits for the app in front to yield, which a click on an overlay never asks.
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
#pragma warning restore CA1422
        if (_window.IsKeyWindow)
        {
            BecameKey();
        }
    }

    // The key window sits above the overlays but the one it edits, which rises above it, as on Windows; full screen, it is
    // on a Space of its own, where a level would only take it off it.
    private void Keyed(bool key)
    {
        if (!_window.StyleMask.HasFlag(NSWindowStyle.FullScreenWindow))
        {
            _window.Level = key ? OverlayPanel.OverlayLevel : NSWindowLevel.Normal;
        }
    }

    private void BecameKey()
    {
        Keyed(true);
        if (_fronted is (true, var item))
        {
            _fronted = (false, null);
            _trace?.Write(TraceEvents.WindowShown, item);
        }
    }

    private void Received(NSObject body)
    {
        using var json = NSJsonSerialization.IsValidJSONObject(body) ? NSJsonSerialization.Serialize(body, NSJsonWritingOptions.FragmentsAllowed, out _) : null;
        if (json is null)
        {
            CallUnread(_log);
            return;
        }

        _ = AnswerAsync(json.ToString(NSStringEncoding.UTF8));
    }

    private async Task AnswerAsync(string call)
    {
        string answer;
        try
        {
            answer = await BridgeCalls.AnswerAsync(_bridge, call);
        }
#pragma warning disable CA1031 // Logged, and the page's promise rejected: a fault in one call never takes the window down.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            CallFailed(_log, call, ex);
            answer = BridgeCalls.Failed(call, ex.Message);
        }

        Run(answer);
    }

    private void OnChanged(object? sender, WindowChangeEventArgs change) => Send(nameof(IWindowBridge.Changed), change);

    // A window minimized, or one nobody sees, draws no readings, as WebView2 pauses a minimized one: the page reads the
    // latest once it shows again.
    private void OnReadings(object? sender, WindowReadingsEventArgs readings)
    {
        if (_window.IsVisible && !_window.IsMiniaturized && _window.OcclusionState.HasFlag(NSWindowOcclusionState.Visible))
        {
            Send(nameof(IWindowBridge.Readings), readings);
        }
    }

    private void OnPicked(object? sender, DesktopPickEventArgs pick) => Send(nameof(IWindowBridge.Picked), pick);

    private void Send(string name, object? value) => Run(BridgeCalls.EventOf(name, value));

    private void Run(string message) => _view.EvaluateJavaScript(BridgeCalls.Dispatched(message), (_, error) =>
    {
        if (error is not null)
        {
            Threw(_log, error.LocalizedDescription);
        }
    });

    [LoggerMessage(Level = LogLevel.Error, Message = "The page's call {Call} failed")]
    private static partial void CallFailed(ILogger logger, string call, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The page sent a call that is no JSON: it is dropped")]
    private static partial void CallUnread(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The page threw: {Error}")]
    private static partial void Threw(ILogger logger, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "WebKit's process of the page ended: the page loads again")]
    private static partial void PageDied(ILogger logger);

    private sealed class Messages(SettingsWindow window) : NSObject, IWKScriptMessageHandler
    {
        [Export("userContentController:didReceiveScriptMessage:")]
        public void DidReceiveScriptMessage(WKUserContentController userContentController, WKScriptMessage message) => window.Received(message.Body);
    }

    // A navigation within thermi's origin, and none anywhere else; a page WebKit's process dropped loads again.
    private sealed class Navigation(SettingsWindow window) : WKNavigationDelegate
    {
        public override void DecidePolicy(WKWebView webView, WKNavigationAction navigationAction, Action<WKNavigationActionPolicy> decisionHandler) =>
            decisionHandler(navigationAction.Request.Url?.AbsoluteString?.StartsWith(PageScheme.Origin, StringComparison.Ordinal) == true
                ? WKNavigationActionPolicy.Allow
                : WKNavigationActionPolicy.Cancel);

        public override void DidFinishNavigation(WKWebView webView, WKNavigation navigation) => window.Loaded();

        public override void ContentProcessDidTerminate(WKWebView webView)
        {
            PageDied(window._log);
            webView.Reload();
        }
    }

    // The app opened again from the Finder while the window runs brings it in front, and macOS's Quit, as a logout's or
    // Activity Monitor's, closes it as the person would. AppKit then waits in a loop of its own, never back in the window's,
    // until it is told it may end the process, once what the settings still wait to write went out.
    private sealed class App(SettingsWindow window) : NSApplicationDelegate
    {
        public override bool ApplicationShouldHandleReopen(NSApplication sender, bool hasVisibleWindows)
        {
            window.Raise(null);
            return false;
        }

        public override NSApplicationTerminateReply ApplicationShouldTerminate(NSApplication sender)
        {
            window._window.Close();
            return Quitting.Later(sender, window.Written, window._log);
        }
    }

    // Closing the window ends its process; minimized, it marks nothing on the overlays.
    private sealed class Events(SettingsWindow window) : NSWindowDelegate
    {
        public override void DidBecomeKey(NSNotification notification) => window.BecameKey();

        public override void DidResignKey(NSNotification notification) => window.Keyed(false);

        // Full screen takes a Space of its own, which a level above the Dock's would keep it off; back, it is as key as it is.
        public override void WillEnterFullScreen(NSNotification notification) => window._window.Level = NSWindowLevel.Normal;

        public override void DidExitFullScreen(NSNotification notification) => window.Keyed(window._window.IsKeyWindow);

        public override void WillClose(NSNotification notification) => window._closed();

        public override void DidMiniaturize(NSNotification notification) => window._shown(false);

        public override void DidDeminiaturize(NSNotification notification) => window._shown(true);
    }
}
