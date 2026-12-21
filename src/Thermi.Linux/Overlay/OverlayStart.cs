using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.App.Ping;
using Thermi.App.Releases;
using Thermi.App.SettingsFile;
using Thermi.Cli.Commands;
using Thermi.Core.Translations;
using Thermi.Linux.Agents;
using Thermi.Linux.Desktop;
using Thermi.Linux.Frames;
using Thermi.Linux.Gnome;
using Thermi.Linux.Hyprland;
using Thermi.Linux.Kwin;
using Thermi.Linux.Logging;
using Thermi.Linux.Overlay.Link;
using Thermi.Linux.Sensors;
using Thermi.Linux.Sway;
using Thermi.Linux.X11;
using Thermi.App.Sensors;

namespace Thermi.Linux.Overlay;

/// <summary>
/// <c>thermi</c> with no command, as its user unit starts it in the person's session: the overlay, until "Exit thermi"; and
/// <c>thermi show</c> or <c>thermi hide</c>, which ask the overlay that runs.
/// Under <c>--trace</c> its events go to the standard error, a line each, so a test waits for what thermi did, and what
/// goes wrong there too. A desktop with nowhere to show the overlays ends it at once, with <see cref="CannotShowCode"/>,
/// and says why in one notice, only the first time; with no display for GTK, it ends with 1, and only logs it, as no
/// desktop is there to tell.
/// </summary>
internal static class OverlayStart
{
    /// <summary>The button of the notice that this desktop shows no overlay, which only closes it.</summary>
    public const string NoOverlayAction = "no-overlay";

    /// <summary>
    /// The exit code of a desktop that cannot show the overlays, which the overlay's unit does not start it again on, as
    /// each start would find the same; systemd names it NOTCONFIGURED. One with no display yet may find one at the next, which
    /// comes at once, as long as the unit's start limit lets it.
    /// </summary>
    public const int CannotShowCode = 6;

    // How long the notice's server has to take it, past which thermi ends without it, as every server answers in far less.
    private static readonly TimeSpan NoticeBound = TimeSpan.FromSeconds(5);

    // The service's readings with the game's sensors and the ping added.
    private static (PingFeed Sensors, GameFeed Games) SensorsOf(TimeProvider time, ILoggerFactory logs)
    {
        var games = new GameFeed(new SocketFeed(time, logs.CreateLogger<SocketFeed>()));
        return (new PingFeed(games, new PingReader(new DatagramEcho(time), time, logs.CreateLogger<PingReader>())), games);
    }

    // What tells the apps' windows lasts as the overlay does, as KWin runs a script of thermi's until it ends.
    private static IDisposable? FollowGames(GameFeed games, SurfaceKind kind, Gio.DBusConnection bus, TraceEvents trace, ILogger log)
    {
        var processes = new AppProcesses(trace.Time);
        games.Apps = kind switch
        {
            SurfaceKind.Shell => new ShellApps(bus, processes, trace.Time),
            // Beside KWin's Wayland, Xwayland sees only its own clients' windows, and KWin tells them all.
            SurfaceKind.X11 when DesktopSession.BesideWayland && KWinApps.Runs(bus) => new KWinApps(bus, processes, trace.Time, log),
            SurfaceKind.X11 when Gdk.Display.GetDefault() is { } display => new X11FrontApps(display, processes),
            SurfaceKind.Layer when KWinApps.Runs(bus) => new KWinApps(bus, processes, trace.Time, log),
            // Hyprland's is found only while it runs, and a SWAYSOCK systemd kept from a Sway on another seat may remain.
            SurfaceKind.Layer when HyprlandApps.Find() is { } hyprland => new HyprlandApps(hyprland, processes, trace.Time, log),
            SurfaceKind.Layer when SwayApps.Find() is { } sway => new SwayApps(sway, processes, trace.Time, log),
            SurfaceKind.X11 or SurfaceKind.Layer or SurfaceKind.None or SurfaceKind.NoLayerShell or SurfaceKind.NoDisplay => null,
            _ => null,
        };
        games.Picked = trace.WriteGame;
        return games.Apps as IDisposable;
    }

    public static async Task<int> RunAsync(OverlayRequest request, TimeProvider time)
    {
        var unit = Watchdog.Take();
        using var logs = ThermiLog.Create(ThermiLog.OverlayPath, time, request.Trace, request.Trace ? Console.Error : null);
        var log = logs.CreateLogger("thermi");
        return await ThermiLog.RunLoggedAsync(log, async () =>
        {
            var kind = DesktopSession.Start();
            FoundSurfaces.Write(kind);
            await new UserUnit(time).EnableOnceAsync(UserUnit.Marker, log, CancellationToken.None);
            // GirCore hands the session's one connection out as one object, which lives as long as the process.
            var bus = Gio.Functions.BusGetSync(Gio.BusType.Session, null);
            if (kind == SurfaceKind.NoDisplay)
            {
                log.NoDisplay();
                return 1;
            }

            if (kind is SurfaceKind.None or SurfaceKind.NoLayerShell)
            {
                log.NoSurfaces(kind);
                await TellNoOverlayAsync(bus, time, log, kind == SurfaceKind.NoLayerShell ? HostText.NoOverlayLayerShell : HostText.NoOverlaySurfaces);
                return CannotShowCode;
            }

            var (sensors, games) = SensorsOf(time, logs);
            using var stop = new CancellationTokenSource();
            var reading = Task.Run(() => sensors.RunAsync(stop.Token), stop.Token);
            ReleaseWatch.Start(channel: LinuxAbout.Read().Updates is not null, LinuxAbout.NoticeOff, time, logs, stop.Token);
            var start = new ThermiStart(kind, FirstStart(kind), unit, request.Ask);
            var store = new ConfigStore(ConfigStore.DefaultPath, time, DesktopLooks.RunsInstalled);
            await PrepareAsync(store, kind, request, time, log);
            var trace = new TraceEvents(time, request.Trace ? Console.Error : null);
            var code = await RunHostAsync(bus, store, (sensors, games), start, trace, logs, log);
            await stop.CancelAsync();
            await reading;
            return code;
        });
    }

    private static async Task<int> RunHostAsync(
        Gio.DBusConnection bus,
        ConfigStore store,
        (PingFeed Sensors, GameFeed Games) feeds,
        ThermiStart start,
        TraceEvents trace,
        ILoggerFactory logs,
        ILogger log)
    {
        var (sensors, games) = feeds;
        var time = trace.Time;
        await using var settings = new Settings(store, time, logs.CreateLogger<Settings>());
        await using var archive = App.Archive.ArchiveRecorder.ForPerson(time, logs);
        archive.Played = () => games.Played;
        using var host = new OverlayHost(bus, settings, sensors, () => games.Answer, trace, logs.CreateLogger<OverlayHost>(), start);
        using var told = FollowGames(games, start.Kind, bus, trace, log);
        using var recorded = new App.Archive.RecorderFeed(sensors, settings, archive, time, static tick => tick());

        // The ping and the apps that count as games follow the settings this overlay holds, and stop with it.
        sensors.Follow(() => settings.Loaded ? settings.Config : null);
        var code = host.Run();
        sensors.Follow(null);
        return code;
    }

    /// <summary>Whether an overlay runs in this session, which holds thermi's name on the session's bus.</summary>
    public static bool Runs()
    {
        Gio.Module.Initialize();
        return SessionBus.HasOwner(ShellLink.Name);
    }

    // A first start is one that found no settings, which thermi then writes. One in a GNOME session whose next sign-in alone
    // shows the overlay, as when the package came after the person signed in, shows only that a sign-in is owed: the
    // welcome waits for the start after it, which shows the overlay.
    private static bool FirstStart(SurfaceKind kind)
    {
        var owed = Path.Combine(UserFolders.State, "thermi", "welcome-owed");
        var first = !File.Exists(ConfigStore.DefaultPath) || File.Exists(owed);
        if (first && kind == SurfaceKind.Shell && ShellSettings.NextSignInShows(LinuxAgentEnvironment.ExtensionUnread()))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(owed)!);
            File.WriteAllText(owed, "");
        }
        else if (File.Exists(owed))
        {
            File.Delete(owed);
        }

        return first;
    }

    // Only GNOME's extension tells where its panel's things end, and the overlay keeps clear of them there on every paint;
    // another desktop's panel thermi cannot read, so its first place is the corner. Where no overlay runs yet, what this
    // start shows goes into the settings before it paints.
    private static async Task PrepareAsync(ConfigStore store, SurfaceKind kind, OverlayRequest request, TimeProvider time, ILogger log)
    {
        if (kind != SurfaceKind.Shell)
        {
            await FirstPlacing.WriteAsync(store, FirstMeasures.Unread, time, log);
        }

        if (!Runs())
        {
            await Launches.ShowAtStartAsync(store, request.Ask, request.FromIcon);
        }
    }

    // Once ever: each start after would tell it again at every sign-in, where nothing changed. A notice left unanswered, or
    // with no notices to show it, is told again at the next start.
    private static async Task TellNoOverlayAsync(Gio.DBusConnection bus, TimeProvider time, ILogger log, HostText why)
    {
        var told = Path.Combine(UserFolders.State, "thermi", "no-overlay-told");
        if (File.Exists(told))
        {
            return;
        }

        var texts = Texts.For(null, CultureInfo.CurrentUICulture);
        using var notices = new DesktopNotices(bus, log);
        var said = notices.Say(texts.Of(HostText.GnomeExtensionTitle), texts.Of(why), (NoOverlayAction, texts.Of(HostText.NoticeGotIt)));
        // The bus answers on GLib's main loop, which no host runs yet: it runs until the answer, or the bound, wakes it.
        var context = GLib.MainContext.Default();
        var ended = Task.WhenAny(said, Task.Delay(NoticeBound, time));
        _ = ended.ContinueWith(_ => context.Wakeup(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        while (!ended.IsCompleted)
        {
            _ = context.Iteration(true);
        }

        if (await ended != said)
        {
            log.NoticeUnanswered(NoticeBound);
            return;
        }

        if (await said is null)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(told)!);
        await File.WriteAllTextAsync(told, "");
    }
}
