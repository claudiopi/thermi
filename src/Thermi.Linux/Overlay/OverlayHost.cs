using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.App.SettingsFile;
using Thermi.Core;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Pipe;
using Thermi.Core.Placement.Mirror;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Linux.Desktop;
using Thermi.Linux.Gnome;
using Thermi.Linux.LayerShell;
using Thermi.Linux.Logging;
using Thermi.Linux.Overlay.Link;
using Thermi.Linux.X11;

namespace Thermi.Linux.Overlay;

/// <summary>
/// thermi's overlay process on Linux: one GLib main loop runs the desktop's surfaces, the paints and the menu, and what
/// comes from other threads, the readings, the settings file and the once-a-second tick, is posted to it. Each overlay of
/// the settings shows through the surfaces as Core's <see cref="OverlayVisibility"/> says, and nothing shows until they
/// are ready, as GNOME's once its extension runs thermi's protocol.
/// </summary>
internal sealed class OverlayHost : IDisposable
{
    // Readings drift from a second apart, so the tick paints only once they are late, never a second time between two.
    private static readonly TimeSpan Late = TimeSpan.FromSeconds(1.5);

    private readonly Gio.DBusConnection _bus;
    private readonly ShellLink _link;
    private readonly SurfaceKind _kind;
    private readonly IOverlaySurfaces _surfaces;
    private readonly ISensorFeed _feed;
    private readonly OverlayParts _parts;
    private readonly DesktopNotices _notices;
    private readonly ThermiDesk _desk;
    private readonly OverlayMenu _menu;
    private readonly List<DesktopOverlay> _overlays = [];
    private readonly WindowChannel _channel;
    private readonly OverlayLinks _links;
    private readonly ThermiStart _start;
    private readonly double? _baseClock = DesktopLooks.BaseClock();
    private readonly GLib.MainLoop _loop = GLib.MainLoop.New(null, false);
    private ShellScreens _screens = new([], new Dictionary<(int X, int Y), string>());
    private readonly TraceEvents _trace;
    private long? _readAt;

    // What --trace still owes: each once the paint after what made it is on screen.
    private bool _shownOwed = true;
    private bool _wasHidden;
    private bool _loaded;
    private bool _editOwed;
    private bool _liveOwed;
    private bool _droppedOwed;
    private bool _droppedOnSave;
    private bool _watching;

    public OverlayHost(Gio.DBusConnection bus, Settings settings, ISensorFeed feed, Func<int?> game, TraceEvents trace, ILogger log, ThermiStart start)
    {
        (_bus, _feed, _trace) = (bus, feed, trace);
        var kind = _kind = start.Kind;
        var time = trace.Time;
        _link = new ShellLink(bus, log);
        _notices = new DesktopNotices(bus, log);
        // The first start opens the window only where the overlay's unit is installed, as OverlayLinks.Start does.
        var welcomes = start.FirstStart && !Agents.LinuxAgentEnvironment.InstalledSensorsOnly();
        var arrival = new ExtensionArrival(_link, _notices, () => TextsOf(settings.Config), log, Post, trace, welcomes);
        _surfaces = SurfacesOf(kind, arrival, time, log);
        _start = start;
        _channel = new WindowChannel(bus, log) { Activation = _surfaces.ActivationAsync, Post = Post, Traced = trace.On, Time = trace.Time };
        _parts = new OverlayParts(settings, _link, _surfaces, time, CultureInfo.CurrentCulture, log)
        {
            Channel = _channel,
            MarksAccessKeys = kind is SurfaceKind.Layer or SurfaceKind.X11,
            RequestPaint = () => Post(Repaint),
            Post = Post,
            Screens = () => _screens,
            OpenSettings = (overlay, item, at) => _menu!.OpenSettings(overlay, item, at),
            Menu = (overlay, surface, cursor, item) => _menu!.Show(overlay, surface, cursor, item, feed.State, feed.Latest),
            Settle = Settle,
            Dropped = Dropped,
            Shown = Boxes,
            OverlayOf = window => window < _overlays.Count ? _overlays[window].Shown.Overlay : window,
            JoinAt = (onto, cursor, within) => onto < _overlays.Count ? _overlays[onto].JoinAt(cursor, within) : default,
            Trace = Traced,
        };
        _links = new OverlayLinks(bus, _parts, _loop.Quit, () => _overlays.Exists(overlay => overlay.Pointer.Holds), start.Unit);
        _menu = new OverlayMenu(_parts, _loop.Quit, _overlays, () => _screens);
        _desk = new ThermiDesk(bus, _parts, _menu, _notices, trace, feed, start)
        {
            State = () => new OverlayState(_surfaces.Ready, _screens.Screens),
            Heard = _links.Heard,
            Launch = (token, ask) => _links.Launched(token, ask, _menu),
            Game = game,
        };
        _channel.Changed = _links.WindowChanged;
        _channel.Failed = _desk.Notices.WindowFailed;
    }

    private IOverlaySurfaces SurfacesOf(SurfaceKind kind, ExtensionArrival arrival, TimeProvider time, ILogger log) => kind switch
    {
        SurfaceKind.Layer => new LayerSurfaces(log, _bus, time, Post),
        SurfaceKind.X11 => new X11Surfaces(log),
        SurfaceKind.Shell or SurfaceKind.None or SurfaceKind.NoLayerShell or SurfaceKind.NoDisplay => new ShellSurfaces(_link, arrival),
        _ => new ShellSurfaces(_link, arrival),
    };

    private Settings Settings => _parts.Settings;

    private ILogger Log => _parts.Log;

    /// <summary>
    /// Runs until "Exit thermi", from the menu or the settings window's <c>quit</c>, which only the person's own session bus
    /// reaches, with 0, or until it hands over to an update, with its own code; 0 at once when another overlay of the session
    /// runs, which does what this start asks, as a second start does on Windows.
    /// </summary>
    public int Run()
    {
        if (!_link.Own())
        {
            Log.AlreadyRunning();
            _ = OverlayLinks.HandOver(_bus, Log, _start.Ask);
            return 0;
        }

        _surfaces.Arrived += () => Safe(Arrived, Log.ArrivalFailed);
        _surfaces.MonitorsChanged += monitors => Safe(() => Monitors(monitors), Log.MonitorsFailed);
        _surfaces.Pointer += pointer => Safe(() => Pointer(pointer), Log.PointerFailed);
        _surfaces.Key += (overlay, key) => Safe(() => Key(overlay, key), Log.PointerFailed);
        _surfaces.Lost += overlay => Safe(() => Key(overlay, "Escape"), Log.PointerFailed);
        _surfaces.Chosen += (overlay, row) => Safe(() => _menu.Chosen(overlay, row), Log.ChoiceFailed);
        _links.Start(_start.FirstStart);
        _feed.Received += (_, _) => Post(Record);
        // The window's live edits and the file's reads paint together at most 10 times a second, as spec 002 asks of an edit.
        using var changes = new Throttle<bool>(Settings.Interval, _ => Post(Repaint), _parts.Time);
        Settings.Changed += (_, _) => Post(() => SettingsChanged(changes));
        Settings.LiveChanged += (_, _) => Post(() => SettingsChanged(changes, live: true));
        using var watcher = Settings.Watch(Log);
        Settings.FileChanged();
        _surfaces.Start();

        using var ticks = _parts.Time.CreateTimer(_ => Post(Tick), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        using var quit = Gio.SimpleAction.New("quit", null);
        MainLoopRelease.Lasting.On(Gio.SimpleAction.ActivateSignal, quit, (_, _) => Safe(_loop.Quit, Log.ChoiceFailed));
        using var actions = Gio.SimpleActionGroup.New();
        actions.AddAction(quit);
        var exported = _bus.ExportActionGroup(ShellLink.ObjectPath, actions);
        _loop.Run();
        _bus.UnexportActionGroup(exported);
        _overlays.ForEach(overlay => _ = overlay.Hide());
        return _links.ExitCode;
    }

    public void Dispose()
    {
        _overlays.ForEach(overlay => overlay.Dispose());
        _desk.Dispose();
        _links.Dispose();
        _channel.Dispose();
        _surfaces.Dispose();
        _link.Dispose();
        _notices.Dispose();
        _loop.Dispose();
    }

    // GLib runs it on the main loop's thread once it is free, and only once.
    private void Post(Action action) => GLib.Functions.IdleAdd(0, () =>
    {
        Safe(action, Log.PaintFailed);
        return false;
    });

    private static void Safe(Action action, Action<Exception> failed) => Callbacks.Safely(action, failed);

    private void Arrived()
    {
        _overlays.ForEach(overlay => overlay.Forget());
        _desk.Arrived();
        _watching = false;
        _ = TellMonitorsAsync();
    }

    // On the main loop, where layer surfaces and X11 read GTK's monitors; what the Shell's call fails to bring, its next change or arrival does.
    private async Task TellMonitorsAsync()
    {
        try
        {
            var monitors = await _surfaces.MonitorsAsync().ConfigureAwait(false);
            Post(() => Monitors(monitors));
        }
        catch (GLib.GException ex)
        {
            Log.MonitorsFailed(ex);
        }
    }

    private void Monitors(IReadOnlyList<ShellMonitor> monitors)
    {
        _screens = new ShellScreens(monitors, _kind == SurfaceKind.Shell ? ShellScreens.Names(_bus) : new Dictionary<(int X, int Y), string>());
        Repaint();
    }

    private void Tick()
    {
        _links.Tick();
        PaintIfLate();
    }

    private void PaintIfLate()
    {
        if (_readAt is not { } read || _parts.Time.GetElapsedTime(read) >= Late)
        {
            Repaint(second: true);
        }
    }

    // What the overlay shows, the ping included while the service is stopped, as Windows records it.
    private void Record()
    {
        var snapshot = _feed.Shown;
        var config = Settings.Config;
        _parts.History.Add(config, snapshot);
        _desk.Notices.Readings(config, snapshot, _screens.Monitors.Any(monitor => monitor.FullScreen));
        _readAt = _parts.Time.GetTimestamp();
        Repaint(second: true);
    }

    // The first is the file's first read; each after, a change saved: a drop's, when one waits on it, or else an edit. Live,
    // the window's edit before it lands, which comes only once the file was read and leaves a drop to its save.
    private void SettingsChanged(Throttle<bool> changes, bool live = false)
    {
        _liveOwed |= live;
        _editOwed |= !live && _loaded && !_droppedOnSave;
        _loaded = true;
        _droppedOwed |= !live && _droppedOnSave;
        _droppedOnSave &= live;
        changes.Post(true);
    }

    private void Dropped(bool written)
    {
        if (written)
        {
            _droppedOnSave = true;
            return;
        }

        _droppedOwed = true;
        Repaint();
    }

    private void Repaint() => Repaint(second: false);

    // A second is one of the service's taken, or one late without any, which --trace counts.
    private void Repaint(bool second)
    {
        if (!Settings.Loaded)
        {
            return;
        }

        var config = Settings.Config;
        _desk.Notices.Update(config);
        if (!_surfaces.Ready || _screens.Monitors.Count == 0)
        {
            // Nothing shows, but the second is thermi's all the same.
            if (second)
            {
                _trace.Write(TraceEvents.Paint);
            }

            return;
        }

        var said = _feed.State is var state && (state != ServiceState.Running || _feed.Latest is not null);
        var scene = SceneOf(config, state);
        // A surface that goes is gone before the paint says it is done.
        var dropped = new List<Task>();
        MirrorWindows.Keep(_overlays, scene.View, each => each.Shown, (at, shown) => new DesktopOverlay(at, shown, _parts), each =>
        {
            dropped.Add(each.Hide());
            each.Dispose();
        });
        // Full screen where each overlay shows, measured only for one shown by it.
        var fullScreen = scene.Config.Overlays.Select((overlay, at) => overlay.Visibility != Visibility.Always
            && _screens.FullScreen(Snaps.ScreenOf(Placed(scene, at, overlay), _screens.Screens))).ToList();
        var shown = _parts.Visibility.Decide(scene.Config, fullScreen);
        var sent = _overlays.Select((overlay, at) => shown[at] == OverlayShown.Shown ? overlay.Show(scene, Boxes()) : overlay.Hide()).Concat(dropped).ToList();
        var primary = _screens.Monitors.FirstOrDefault(monitor => monitor.Primary) ?? _screens.Monitors[0];
        sent.Add(_desk.Tray.Refresh(config, scene.Input, primary.Scale));
        sent.Add(_desk.Hotkeys.Update(config));
        Announce(sent, second, said);
        Watch(scene.Config, shown);
    }

    // The pointer anywhere is told only while an overlay that fades near it shows, so one without costs nothing.
    private void Watch(ThermiConfig config, IReadOnlyList<OverlayShown> shown)
    {
        var fades = config.Overlays.Where((overlay, at) => shown[at] == OverlayShown.Shown && overlay.Fade && !overlay.ClickThrough).Any();
        if (fades != _watching && _surfaces.PointerAnywhere)
        {
            _surfaces.Watch(fades);
            _watching = fades;
        }
    }

    // An event of --trace's, once the surfaces show what made it.
    private void Traced(string name, Task shown) => _ = shown.ContinueWith(
        _ => _trace.Write(name), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

    // Each event --trace owes, once the Shell shows what the paint sent.
    private void Announce(List<Task> sent, bool second, bool said)
    {
        var hiding = _parts.Visibility.HideOverlays;
        // At start, shown once they show the service's first second or that it stopped, as read before the paint with the state it painted.
        var shown = !hiding && (_wasHidden || (_shownOwed && said));
        List<string> owed =
        [
            .. second ? [TraceEvents.Paint] : Array.Empty<string>(),
            .. _editOwed ? [TraceEvents.EditApplied] : Array.Empty<string>(),
            .. _liveOwed ? [TraceEvents.EditShown] : Array.Empty<string>(),
            .. _droppedOwed ? [TraceEvents.Dropped] : Array.Empty<string>(),
            .. hiding && !_wasHidden ? [TraceEvents.Hidden] : Array.Empty<string>(),
            .. shown ? [TraceEvents.Shown] : Array.Empty<string>(),
        ];
        (_editOwed, _liveOwed, _droppedOwed, _shownOwed, _wasHidden) = (false, false, false, _shownOwed && !shown && !hiding, hiding);
        if (owed.Count > 0)
        {
            _ = Task.WhenAll(sent).ContinueWith(
                _ => owed.ForEach(name => _trace.Write(name)), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private OverlayPaint SceneOf(ThermiConfig config, ServiceState state)
    {
        var input = new TrayInput(_feed.Shown, state, _parts.Culture, TextsOf(config), _parts.Look.LightPanels, "")
        {
            History = _parts.History,
            HideOverlays = _parts.Visibility.HideOverlays,
            HighContrast = _parts.Look.HighContrast is not null,
            WindowOpen = _parts.Window.WindowOpen,
            BaseClock = _baseClock,
            Os = HostOs.Linux,
        };
        return new OverlayPaint(MirrorCopies.Expand(config, _screens.Screens), Settings.Problem, _screens, input, _parts.Look.HighContrast);
    }

    private List<PixelRect?> Boxes() => [.. _overlays.Select(overlay => overlay.Box)];

    // Each pointer the surfaces tell moves the fade of the overlays that fade near it, on their surfaces alone; one off every
    // overlay, as a leave, is out of their reach.
    private void Pointer(ShellPointer pointer)
    {
        _parts.Cursor = pointer.Kind == "leave" && !_surfaces.PointerAnywhere ? null : (_screens.Thermi(pointer.X, pointer.Y), pointer.Modifiers);
        if (pointer.Overlay < _overlays.Count)
        {
            _overlays[(int)pointer.Overlay].Pointer.On(pointer, _screens);
        }

        foreach (var overlay in _overlays)
        {
            if (overlay.Placed is { } placed)
            {
                _ = overlay.Fade(placed);
            }
        }
    }

    private void Key(uint overlay, string key)
    {
        if (key == "Escape" && overlay < _overlays.Count)
        {
            _overlays[(int)overlay].Pointer.Cancel();
        }
    }

    // The others measured as they show now, each as its painter fits it beside the rest on its taskbar.
    private EditResult Settle(ThermiConfig before, ThermiConfig after)
    {
        var scene = SceneOf(after, _feed.State);
        return MirrorCopies.Settled(before, after, _screens.Screens, Boxes(), config => (at, room) => Placed(scene, at, config.Overlays[at], room));
    }

    // Where an overlay shows, measured as its painter fits it now, within a room when given one.
    private PixelRect Placed(OverlayPaint scene, int at, OverlayConfig overlay, Func<(int Width, int Height), int?>? room = null)
    {
        var (width, height) = at < _overlays.Count ? _overlays[at].Measure(scene, overlay, room) : (0, 0);
        var place = Snaps.Locate(overlay, _screens.Screens, width, height) ?? new Position(0, 0);
        return new PixelRect(place.X, place.Y, place.X + width, place.Y + height);
    }

    private static Texts TextsOf(ThermiConfig config) => Texts.For(config.Language, CultureInfo.CurrentUICulture);
}
