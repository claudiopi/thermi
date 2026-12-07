using System.CommandLine;
using System.Globalization;
using System.Runtime.InteropServices;
using CoreFoundation;
using Microsoft.Extensions.Logging;
using Thermi.App.Finder;
using Thermi.App.Link;
using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.App.SettingsFile;
using Thermi.App.Window;
using Thermi.Cli.Commands;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Translations;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Cli.Sensors;
using Thermi.MacOS.Link;

namespace Thermi.MacOS.Window;

/// <summary>
/// <c>thermi settings</c> on macOS: the window, its page in WKWebView, in a process of its own. One window exists: a start
/// hands its request to the running overlay, which opens the window or brings it in front, or else to the window already
/// open, and ends; <c>--trace</c> and <c>--pseudo</c> keep the window here, for their output. AppKit runs only on the
/// process's main thread, so everything up to the end of its loop runs before anything is awaited, and the settings are
/// read once the loop runs. Closing the window ends its process, WebKit's own with it, and so does SIGTERM.
/// </summary>
internal static partial class WindowStart
{
    private static string LockPath => Path.Combine(Path.GetDirectoryName(OverlayState.LockPath)!, "window.lock");

    public static async Task<int> RunAsync(SettingsRequest request, IReadOnlyList<string> args, TimeProvider time)
    {
        using var logs = ThermiLog.Create(ThermiLog.WindowPath, time, request.Trace, request.Trace ? Console.Error : null);
        var log = logs.CreateLogger("Thermi.Ui");
        return await ThermiLog.RunLoggedAsync(log, async () =>
        {
            if (HandedToOverlay(request, args))
            {
                return 0;
            }

            Func<Task>? reopen;
            // The window that comes back after Restart to update finds no window's lock held, so opens rather than hands over.
            using (var held = Hold())
            {
                if (held is null)
                {
                    LinkSockets.Hand(LinkSockets.WindowPath, args);
                    return 0;
                }

                reopen = await OpenWindowAsync(request, time, logs, log);
            }

            await (reopen?.Invoke() ?? Task.CompletedTask);
            return 0;
        });
    }

    /// <summary>Shows the window until it closes, with what it reads and saves: the way back Restart to update left, if any.</summary>
    private static async Task<Func<Task>?> OpenWindowAsync(SettingsRequest request, TimeProvider time, ILoggerFactory logs, ILogger log)
    {
        var sensors = new MacSocketFeed(time, logs.CreateLogger<MacSocketFeed>());
        using var stop = new CancellationTokenSource();
        // WebKit hands each call of the page in a WKScriptMessage, a wrapper no code of thermi's can spare.
        using var sweep = new HeapSweep(time);
        using var store = new ConfigStore(ConfigStore.DefaultPath, time, static () => false);
        await using var settings = new Settings(store, time, log);
        var reading = Task.Run(() => sensors.RunAsync(stop.Token), stop.Token);
        Func<Task>? reopen;
        try
        {
            reopen = Run(StartOf(request, sensors, time, log), settings, request.Trace ? new TraceEvents(time, Console.Error) : null);
        }
        finally
        {
            // AppKit's loop has ended: what follows goes on on any thread, as the main one runs no loop to come back to.
            SynchronizationContext.SetSynchronizationContext(null);
        }

        await stop.CancelAsync();
        await reading;
        return reopen;
    }

    /// <summary>Ends the window's loop, from any thread.</summary>
    public static void Stop() => DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        var app = NSApplication.SharedApplication;
        app.Stop(app);
        // The loop looks at its stop only after an event, which this one is.
        app.PostEvent(NSEvent.OtherEvent(NSEventType.ApplicationDefined, CGPoint.Empty, default, 0, 0, null, 0, 0, 0), atStart: true);
    });

    /// <summary>Runs <paramref name="action"/> on AppKit's thread once it is free, from any thread.</summary>
    public static void OnMain(Action action) => DispatchQueue.MainQueue.DispatchAsync(action);

    // The window the overlay started hands its request to no one, as it would come back to the overlay, which would start
    // another; --trace and --pseudo keep the window here, for their output. That window leaves the overlay's process group
    // for a session of its own: launchd ends the overlay agent's whole group with it, on Exit thermi or a restart, and the
    // window outlives it to offer starting it again.
    private static bool HandedToOverlay(SettingsRequest request, IReadOnlyList<string> args)
    {
        var started = Environment.GetEnvironmentVariable(LinkSockets.Started) is not null;
        Environment.SetEnvironmentVariable(LinkSockets.Started, null);
        if (started)
        {
            _ = NewSession();
        }

        return !started && !request.Trace && !request.Pseudo && LinkSockets.Hand(LinkSockets.OverlayPath, args);
    }

    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "setsid")]
    private static partial int NewSession();

    // What the page starts from, in English until the settings say the window's language.
    private static PageStart StartOf(SettingsRequest request, MacSocketFeed sensors, TimeProvider time, ILogger log) =>
        new(request.Overlay, Texts.English, time, sensors, ConfigStore.DefaultPath, log)
        {
            Load = token => CpuLoad.Start(Environment.ProcessPath ?? "thermi", CpuLoad.Arguments((int)Core.Sensors.FanFinder.MaxRun.TotalSeconds), token),
            Pseudo = request.Pseudo,
            Item = request.Item,
            How = request.How,
            Welcome = request.Welcome,
        };

    // The lock the window holds while it runs, which a second start finds held; null where another window holds it.
    private static FileStream? Hold()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LockPath)!);
        try
        {
            return new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    // AppKit's loop, on the main thread: first until the settings are read, for the window's language and its overlays, then
    // until the window closes or SIGTERM closes it; what then opens the window again after Restart to update, if it asked.
    private static Func<Task>? Run(PageStart asked, Settings settings, TraceEvents? trace)
    {
        NSApplication.Init();
        SynchronizationContext.SetSynchronizationContext(new MainThread());
        var app = NSApplication.SharedApplication;
        app.ActivationPolicy = NSApplicationActivationPolicy.Regular;
        var ended = false;
        using var terminated = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            ended = true;
            Stop();
        });
        _ = settings.SyncAsync().ContinueWith(_ => Stop(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        app.Run();
        return !ended && settings.Loaded ? Show(app, asked, settings, trace) : null;
    }

    private static Func<Task>? Show(NSApplication app, PageStart asked, Settings settings, TraceEvents? trace)
    {
        var config = settings.Config;
        var start = asked with { Texts = asked.Pseudo ? Texts.Pseudo() : Texts.For(config.Language, CultureInfo.CurrentUICulture) };
        using var watcher = settings.Watch(start.Log);
        var editor = new WindowEditor(settings, OnMain, start.Log, start.Time);
        var chart = new ChartHistory(start.Time);
        using var link = new OverlayLink(start.Time, OnMain, start.Log, trace);
        using var host = new MacHost(link, start.Log, start.Time);
        using var bridge = new PageBridge(host, start, editor, chart, OnMain);
        using var window = new SettingsWindow(bridge, host, config, (start.Log, trace, start.Item), Stop) { Written = settings.SyncAsync };
        SettingsWindow.Menu(start.Texts);
        editor.Changed += (_, _) => SettingsWindow.Theme(editor.Config.WindowTheme);
        SettingsWindow.Theme(config.WindowTheme);
        using var end = new WindowEnd(chart, editor, bridge.Pick, bridge.Tell, start.Time, link.Send);
        window.Follow(end.Shown);
        host.Listen(end);
        Hear(link, end, bridge, window);
        link.Changed = host.OverlayChanged;
        link.Start();
        void Arrived(object? sender, EventArgs e)
        {
            OnMain(bridge.Arrived);
        }

        start.Sensors.Received += Arrived;
        try
        {
            app.Run();
        }
        finally
        {
            start.Sensors.Received -= Arrived;
            editor.EndGesture();
            editor.Detach();
        }

        return host.Reopen;
    }

    // What the overlay picks comes to the page, and the window in front where a click lets it; a second start's too.
    private static void Hear(OverlayLink link, WindowEnd end, PageBridge bridge, SettingsWindow window)
    {
        link.Received = (message, front) =>
        {
            end.Received(message);
            if (front)
            {
                window.Raise(message switch { Select select => select.ItemId, Raise raise => raise.ItemId, _ => null });
            }
        };
        link.Launched = again => Again(again, bridge, window);
    }

    // A second start's overlay and item, as the first one's are the bridge's start, and the window in front.
    private static void Again(IReadOnlyList<string> args, PageBridge bridge, SettingsWindow window)
    {
        var parsed = ThermiCommandLine.Parse(args, new Dictionary<Command, Func<ParseResult, IThermiRequest>>(), _ => [], door: false, out _);
        if (parsed is not SettingsRequest again)
        {
            return;
        }

        if (again.Pick is { } pick)
        {
            bridge.Pick(pick);
        }

        window.Raise(again.Item);
    }

    // Continuations of what the window awaits come back to AppKit's thread, as the bridge's answers must.
    private sealed class MainThread : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => DispatchQueue.MainQueue.DispatchAsync(() => d(state));

        public override void Send(SendOrPostCallback d, object? state) => DispatchQueue.MainQueue.DispatchSync(() => d(state));

        public override SynchronizationContext CreateCopy() => this;
    }
}
