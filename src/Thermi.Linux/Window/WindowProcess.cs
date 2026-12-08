using System.CommandLine;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Thermi.App.Finder;
using Thermi.App.Gestures;
using Thermi.App.Link;
using Thermi.App.Logging;
using Thermi.App.Ping;
using Thermi.App.Sensors;
using Thermi.App.SettingsFile;
using Thermi.App.Window;
using Thermi.Cli.Commands;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Translations;
using Thermi.Linux.Desktop;
using Thermi.Linux.Gnome;
using Thermi.Linux.Overlay.Link;
using Thermi.Linux.Sensors;
using Thermi.Linux.Updates;

namespace Thermi.Linux.Window;

/// <summary>
/// <c>thermi settings</c> on Linux: the window, its page in WebKitGTK, on a thread of its own that GTK keeps. One window
/// exists: GTK's application, by its id on the session's bus, hands a second request's arguments to the first, which
/// comes to the front on the overlay or item asked, and the second ends. Closing the window ends its process, WebKit's
/// own with it, and SIGTERM closes it so too.
/// </summary>
internal static class WindowProcess
{
    /// <summary>The window's id on the session's bus and the desktop's, which its launcher's file is named after.</summary>
    public const string Id = "io.github.claudiopi.thermi";

    /// <summary>
    /// Shows the window until it closes; one that closed to hand over to an update starts its successor from the program it
    /// ran, which the package replaced since, as it ends.
    /// </summary>
    public static async Task<int> RunAsync(SettingsRequest request, IReadOnlyList<string> args, TimeProvider time)
    {
        using var logs = ThermiLog.Create(ThermiLog.WindowPath, time, request.Trace, request.Trace ? Console.Error : null);
        var log = logs.CreateLogger("Thermi.Ui");
        if (HandedToOverlay(request, log))
        {
            return 0;
        }

        var games = new GameFeed(new SocketFeed(time, logs.CreateLogger<SocketFeed>()));
        var sensors = new PingFeed(games, new PingReader(new DatagramEcho(time), time, logs.CreateLogger<PingReader>()));
        var program = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "thermi");
        await WindowUpdates.WaitForPredecessorAsync(time);
        var updates = new WindowUpdates();
        var code = await ThermiLog.RunLoggedAsync(log, () => ShowAsync(request, (args, updates), (sensors, games), time, log));
        if (updates.HandsOver)
        {
            WindowUpdates.StartSuccessor(program, updates.Place is { } at ? ThermiCommandLine.SettingsArgs(at, args) : args, log);
        }

        return code;
    }

    // The overlay opens the window as a process of its own unit, which a package's removal stops; one the launcher ran would
    // outlive it. The overlay's own start always names an overlay; --trace and --pseudo keep the window here, for their output.
    private static bool HandedToOverlay(SettingsRequest request, ILogger log) =>
        request is { Overlay: 0, Item: null, How: SelectHow.DoubleClick, Trace: false, Pseudo: false }
        && SessionBus.HasOwner(ShellLink.Name)
        && OverlayLinks.HandOver(Gio.Functions.BusGetSync(Gio.BusType.Session, null), log, LaunchAsk.Settings);

    // The settings are read before the window opens, for its language and its overlays, and every write that waits goes
    // out once it has closed. The sensors are read only while it is open. GTK registers, runs and ends on one thread.
    private static async Task<int> ShowAsync(
        SettingsRequest request, (IReadOnlyList<string> Args, WindowUpdates Updates) asked, (PingFeed All, GameFeed Games) feeds, TimeProvider time,
        ILogger log)
    {
        WebKit.Module.Initialize();
        using var store = new ConfigStore(ConfigStore.DefaultPath, time, DesktopLooks.RunsInstalled);
        await using var settings = new Settings(store, time, log);
        await settings.SyncAsync();
        var sensors = feeds.All;
        sensors.Follow(() => settings.Config);
        using var watcher = settings.Watch(log);
        using var stop = new CancellationTokenSource();
        var reading = Task.CompletedTask;
        var start = StartOf(request, settings.Config, sensors, time, log);
        var code = 0;
        ExceptionDispatchInfo? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = Gtk.Application.New(Id, Gio.ApplicationFlags.HandlesCommandLine);
                code = !app.Register(null) || app.GetIsRemote()
                    ? app.Run(["thermi", .. asked.Args])
                    : Run(app, start, settings, (asked.Args, request.Trace, asked.Updates), host =>
                    {
                        var followed = Follow(feeds.Games, host, request.Trace ? new TraceEvents(time, Console.Error) : null);
                        reading = Task.Run(() => sensors.RunAsync(stop.Token), stop.Token);
                        return followed;
                    });
            }
#pragma warning disable CA1031 // Not handled: thrown again on the caller's thread, which a thread's own failure would never reach.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failed = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.Start();
        thread.Join();
        sensors.Follow(null);
        await stop.CancelAsync();
        await reading.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        failed?.Throw();
        return code;
    }

    // The game the running overlay picked, through the window's one link to it, until the host that holds it goes, as the
    // reading goes on a little longer; --trace says each the window reads.
    private static Unfollowed Follow(GameFeed games, LinuxHost host, TraceEvents? trace)
    {
        games.Told = host.Overlay.Game;
        if (trace is not null)
        {
            games.Picked = trace.WriteGame;
        }

        return new Unfollowed(games);
    }

    // What the page starts from: the window's language, unless the pseudo-language is asked, and what the window opens on.
    private static PageStart StartOf(SettingsRequest request, Core.Settings.ThermiConfig config, PingFeed sensors, TimeProvider time, ILogger log) =>
        new(request.Overlay, request.Pseudo ? Texts.Pseudo() : Texts.For(config.Language, CultureInfo.CurrentUICulture), time, sensors,
            ConfigStore.DefaultPath, log)
        {
            Load = token => CpuLoad.Start(Environment.ProcessPath ?? "thermi", CpuLoad.Arguments((int)Core.Sensors.FanFinder.MaxRun.TotalSeconds), token),
            Pseudo = request.Pseudo,
            Item = request.Item,
            How = request.How,
            Welcome = request.Welcome,
            Raised = Environment.IsPrivilegedProcess,
        };

    // GTK's loop, on the thread that made the window, until it closes or SIGTERM closes it.
    private static int Run(
        Gtk.Application app, PageStart start, Settings settings, (IReadOnlyList<string> Args, bool Trace, WindowUpdates Updates) asked,
        Func<LinuxHost, IDisposable> read)
    {
        using var terminated = Termination.QuitsOn(app.Quit);
        return Show(app, start, settings, asked, read);
    }

    // The window and its page, with the bridge's turns posted to GTK's loop.
    private static int Show(
        Gtk.Application app, PageStart start, Settings settings, (IReadOnlyList<string> Args, bool Trace, WindowUpdates Updates) asked,
        Func<LinuxHost, IDisposable> read)
    {
        PageServer.Serve(WebKit.WebContext.GetDefault());
        var editor = new WindowEditor(settings, Turn.Post, start.Log, start.Time);
        var chart = new ChartHistory(start.Time);
        using var host = new LinuxHost(start.Log, start.Time);
        using var followed = read(host);
        using var follow = asked.Updates.Follow(app, host, start.Time, start.Log);
        using var bridge = new PageBridge(host, start, editor, chart, Turn.Post);
        using var window = new SettingsWindow(app, bridge, host, start.Log, asked.Trace ? new TraceEvents(start.Time, Console.Error) : null, start.Item);
        editor.Changed += (_, _) => window.Theme(editor.Config.WindowTheme);
        window.Theme(editor.Config.WindowTheme);
        using var link = new WindowEnd(chart, editor, bridge.Pick, bridge.Tell, start.Time, host.Tell);
        window.Follow(link.Shown);
        host.Listen(link, window.Front);
        var first = true;
        void Arrived(object? sender, EventArgs e)
        {
            Turn.Post(bridge.Arrived);
        }

        // The other process ends once told it is done, as the line is freed: on the main loop, once GirCore's copy of it went.
        MainLoopRelease.Lasting.On(Gio.Application.CommandLineSignal, app, (application, line) =>
        {
            using var command = line.CommandLine;
            MainLoopRelease.Hold(start.Log, command);
            if (!first)
            {
                Again(command, bridge, window);
            }

            first = false;
            return 0;
        });
        start.Sensors.Received += Arrived;
        try
        {
            return app.RunWithSynchronizationContext(["thermi", .. asked.Args]);
        }
        finally
        {
            start.Sensors.Received -= Arrived;
            editor.EndGesture();
            editor.Detach();
        }
    }

    private static void Again(Gio.ApplicationCommandLine command, PageBridge bridge, SettingsWindow window)
    {
        var pick = PickOf(command.GetArguments(out _));
        if (pick is not null)
        {
            bridge.Pick(pick);
        }

        window.Raise(pick?.Item);
        command.Done();
    }

    // A second request's overlay and item, as the first one's are the bridge's start; none for the window as it is.
    private static DesktopPickEventArgs? PickOf(string[] line) =>
        (ThermiCommandLine.Parse(line[1..], new Dictionary<Command, Func<ParseResult, IThermiRequest>>(), _ => [], door: false, out _)
            as SettingsRequest)?.Pick;

    // The window's feed no longer asks the host's link, which goes before the reading ends.
    private sealed class Unfollowed(GameFeed games) : IDisposable
    {
        public void Dispose() => games.Told = null;
    }
}

/// <summary>Runs an action on GTK's loop, from any thread, as the window's turn: once, at the loop's next idle moment.</summary>
internal static class Turn
{
    public static void Post(Action action) => GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT, () =>
    {
        action();
        return false;
    });
}
