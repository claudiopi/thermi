using System.Globalization;
using CoreFoundation;
using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.App.Overlay;
using Thermi.App.SettingsFile;
using Thermi.Core.Bridge;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Link;
using Thermi.MacOS.Logging;
using Thermi.MacOS.MenuBar;
using Thermi.MacOS.Overlay.Pointer;

namespace Thermi.MacOS.Overlay;

/// <summary>
/// thermi's overlay process on macOS: AppKit's main thread runs the panels, the paints and the pointer, and what comes
/// from other threads, the readings, the settings file and the once-a-second tick, is posted to it. Each overlay of the
/// settings shows in its panel as Core's <see cref="OverlayVisibility"/> says, an app full screen being one whose window
/// covers its monitor, as the window server lists it.
/// </summary>
internal sealed partial class OverlayHost : IDisposable
{
    // Readings drift from a second apart, so the tick paints only once they are late, never a second time between two.
    private static readonly TimeSpan Late = TimeSpan.FromSeconds(1.5);

    private readonly ISensorFeed _feed;
    private readonly OverlayParts _parts;
    private readonly List<DesktopOverlay> _overlays = [];
    private readonly TraceEvents _trace;
    private readonly PressWatch _press;
    private readonly BusiestSampler _busiest;
    private readonly WindowChannel _window;
    private readonly List<NSObject> _heard = [];
    private readonly ThermiBar _bar;
    private readonly SettingsPaints _settingsPaints;
    private MacScreens _screens = MacScreens.None;
    private IReadOnlySet<string> _full = new HashSet<string>();
    private long? _readAt;

    // What --trace still owes: each once the paint after what made it is on screen.
    private bool _shownOwed = true;
    private bool _wasHidden;

    public OverlayHost(Settings settings, ISensorFeed feed, TraceEvents trace, ILogger log, App.Gestures.LaunchAsk ask)
    {
        _feed = feed;
        _trace = trace;
        _window = new WindowChannel(log, trace.Time, trace.On, Post);
        _settingsPaints = new SettingsPaints(() => Post(SettingsShown), trace.Time);
        _parts = new OverlayParts(settings, trace.Time, CultureInfo.CurrentCulture, log)
        {
            Channel = _window,
            Escape = new EscapeKey(log, () => Post(Escaped)),
            RequestPaint = () => Post(Repaint),
            Post = Post,
            Screens = () => _screens,
            OpenSettings = (overlay, item) => _parts!.Window.OpenWindow(overlay, item),
            Menu = (overlay, cursor, item) => _bar!.Menus.Show(overlay, cursor, item),
            Settle = Settle,
            Dropped = Dropped,
            Shown = Boxes,
            JoinAt = (onto, cursor, within) => onto < _overlays.Count ? _overlays[onto].JoinAt(cursor, within) : default,
            Trace = name => trace.Write(name),
            TraceAbout = trace.Write,
            Holding = Held,
        };
        _bar = new ThermiBar(_parts, _overlays, feed, trace, _window) { Owed = ask };
        _press = new PressWatch(_parts, _overlays);
        _busiest = BusiestNow.Sampler(trace.Time, () => new Cli.Processes.MacProcesses(), found => trace.Write(TraceEvents.Busiest, found.Cpu?.Name));
        _window.Changed = () =>
        {
            _parts.Window.LookForWindow();
            Repaint();
        };
        _window.Heard = message =>
        {
            if (_parts.Window.Heard(message))
            {
                Post(_parts.Window.SendHistory);
            }
        };
        _window.Quit = Stop;
        _window.Failed = () => _parts.Notices?.WindowFailed();
    }

    private Settings Settings => _parts.Settings;

    private ILogger Log => _parts.Log;

    /// <summary>Runs AppKit's main loop until <see cref="Stop"/>, then takes every overlay off the screen.</summary>
    public int Run()
    {
        var app = NSApplication.SharedApplication;
        app.ActivationPolicy = NSApplicationActivationPolicy.Accessory;
        if (!WindowServer.SetsCursorInBackground())
        {
            Log.CursorRefused();
        }

        _parts.Window.Start(firstStart: false, sensorsOnly: false);
        _window.Listen();
        Listen();
        _feed.Received += (_, _) => Post(Record);
        Settings.Changed += (_, _) => Post(() => _settingsPaints.Changed());
        Settings.LiveChanged += (_, _) => Post(() => _settingsPaints.Changed(live: true));
        using var watcher = Settings.Watch(Log);
        Settings.FileChanged();
        Monitors();
        // A click on a pill before any move takes it.
        _parts.Cursor = _screens.Thermi(NSEvent.CurrentMouseLocation);
        using var pointer = new PointerWatch(() => Post(() => Pointer()), at => Post(() => PressedElsewhere(at)));
        using var ticks = _parts.Time.CreateTimer(_ => Post(Tick), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        using var notices = _parts.Notices = new MacNotices(_parts);
        app.Run();
        _overlays.ForEach(overlay => overlay.Hide());
        OverlayState.Clear();
        return 0;
    }

    public void Reopened() => _window.Reopened();

    /// <summary>Ends <see cref="Run"/>'s loop, from any thread.</summary>
    public static void Stop() => DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        var app = NSApplication.SharedApplication;
        app.Stop(app);
        // The loop looks at its stop only after an event, which this one is.
        app.PostEvent(NSEvent.OtherEvent(NSEventType.ApplicationDefined, CGPoint.Empty, default, 0, 0, null, 0, 0, 0), atStart: true);
    });

    public void Dispose()
    {
        foreach (var heard in _heard)
        {
            heard.Dispose();
        }

        _bar.Dispose();
        _press.Dispose();
        _busiest.Dispose();
        _settingsPaints.Dispose();
        _window.Dispose();
        _overlays.ForEach(overlay => overlay.Dispose());
        _parts.Escape.Dispose();
    }

    // AppKit runs it on the main thread once it is free, and only once.
    private void Post(Action action) => DispatchQueue.MainQueue.DispatchAsync(() =>
    {
        try
        {
            action();
        }
#pragma warning disable CA1031 // The next reading, press or paint finds thermi as it was.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Log.PaintFailed(ex);
        }
    });

    // The monitors, the Spaces and the display's options each paint again at once, as they change. What macOS tells every
    // app of the appearance and the menu bar's hiding AppKit holds back while its app is not active, which thermi never
    // is: the tick reads those each second.
    private void Listen()
    {
        var workspace = NSWorkspace.SharedWorkspace.NotificationCenter;
        var center = NSNotificationCenter.DefaultCenter;
        _heard.Add(center.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ => Post(Monitors)));
        _heard.Add(workspace.AddObserver(NSWorkspace.ActiveSpaceDidChangeNotification, _ => Post(SpaceChanged)));
        _heard.Add(workspace.AddObserver(NSWorkspace.DisplayOptionsDidChangeNotification, _ => Post(Looked)));
    }

    private void SpaceChanged()
    {
        _press.Taken("the Space changed");
        _ = FullScreenRead();
        Repaint();
    }

    private void Looked()
    {
        _parts.Look = MacLook.Now();
        Repaint();
    }

    private void Monitors()
    {
        _screens = MacScreens.Read();
        WriteState();
        _ = FullScreenRead();
        Repaint();
    }

    private void WriteState()
    {
        try
        {
            OverlayState.Write(_screens.Told);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.StateNotWritten(OverlayState.StatePath, ex);
        }
    }

    // The monitors an app is full screen on, read only while an overlay shows by it, and never at each paint of a drag;
    // true when they changed.
    private bool FullScreenRead()
    {
        var full = Settings.Loaded && Settings.Config.Overlays.Any(overlay => overlay.Visibility != Visibility.Always)
            ? FullScreen.Monitors(_screens)
            : new HashSet<string>();
        var changed = !full.SetEquals(_full);
        _full = full;
        return changed;
    }

    // The menu bar's hiding, the look and an app going full screen, which reach thermi as no news, read each second.
    private void Tick()
    {
        var began = _parts.Time.GetTimestamp();
        // A move the pointer's watch was never told of is heard at the next second, or the overlay would let a press through.
        if (_screens.Thermi(NSEvent.CurrentMouseLocation) != _parts.Cursor)
        {
            Pointer();
        }

        var look = MacLook.Now();
        var screens = MacScreens.Read();
        var moved = !screens.Screens.SequenceEqual(_screens.Screens);
        if (moved)
        {
            _screens = screens;
            WriteState();
        }

        var reading = _parts.Time.GetTimestamp();
        var full = FullScreenRead();
        var asked = _parts.Time.GetElapsedTime(reading);
        var changed = moved || full || look != _parts.Look;
        _parts.Look = look;
        if (_readAt is not { } read || _parts.Time.GetElapsedTime(read) >= Late)
        {
            Repaint(second: true);
        }
        else if (changed)
        {
            Repaint();
        }

        // A second that held AppKit's thread past half of it holds the next paint back: which of it says why.
        if (_parts.Time.GetElapsedTime(began) is { TotalMilliseconds: > 500 } took)
        {
            Log.SecondHeld(took.TotalMilliseconds, asked.TotalMilliseconds);
        }
    }

    private void Record()
    {
        if (_feed.Latest is not { } snapshot)
        {
            return;
        }

        var config = Settings.Config;
        _parts.History.Add(config, snapshot);
        _busiest.Sample(ValueTooltips.WantsBusiest(config, snapshot));
        _parts.Notices?.Readings(config, snapshot);
        _readAt = _parts.Time.GetTimestamp();
        Repaint(second: true);
    }

    // The settings hold a drop at once, so it shows at once, as Windows shows it, in place of the gap and the pill carried;
    // --trace says it only once it is saved too.
    private void Dropped(bool written)
    {
        _settingsPaints.Dropped(written);
        Repaint();
    }

    // What the settings' throttle lets through: whether an app is full screen by an overlay depends on the settings' visibility.
    private void SettingsShown()
    {
        _ = FullScreenRead();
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
        _parts.Notices?.Update(config);
        if (_screens.Monitors.Count == 0)
        {
            // Nothing shows, but the second is thermi's all the same.
            if (second)
            {
                _trace.Write(TraceEvents.Paint);
            }

            return;
        }

        Fit(config.Overlays.Count);
        var scene = SceneOf(config);
        _bar.Refresh(config, scene.Input);
        // Full screen where each overlay shows, measured only for one shown by it.
        var fullScreen = config.Overlays.Select((overlay, at) => overlay.Visibility != Visibility.Always
            && Snaps.ScreenOf(Placed(scene, at, overlay), _screens.Screens) is { } screen && _full.Contains(screen.Id)).ToList();
        var shown = _parts.Visibility.Decide(config, fullScreen);
        for (var at = 0; at < _overlays.Count; at++)
        {
            if (shown[at] == OverlayShown.Shown)
            {
                _overlays[at].Show(scene, Boxes());
            }
            else
            {
                _overlays[at].Hide();
            }
        }

        Announce(second, scene.Input);
    }

    private void Fit(int count)
    {
        while (_overlays.Count < count)
        {
            _overlays.Add(new DesktopOverlay(_overlays.Count, _parts));
        }

        while (_overlays.Count > count)
        {
            _overlays[^1].Hide();
            _overlays[^1].Dispose();
            _overlays.RemoveAt(_overlays.Count - 1);
        }
    }

    // Each event --trace owes, once the panels show what the paint drew.
    private void Announce(bool second, TrayInput painted)
    {
        var hiding = _parts.Visibility.HideOverlays;
        // At start, the overlays are shown once they show what the service says: its first second, or that it is stopped, as
        // the paint read it. The reader's thread may take the first second between that read and this one.
        var shown = !hiding && (_wasHidden || (_shownOwed && (painted.Snapshot is not null || painted.Service != ServiceState.Running)));
        if (shown && _shownOwed)
        {
            // A pointer still since thermi started sends no move, and the moves right after a start can reach neither watch.
            Pointer(moved: false);
        }

        List<string> owed =
        [
            .. second ? [TraceEvents.Paint] : Array.Empty<string>(),
            .. _settingsPaints.Owed(),
            .. hiding && !_wasHidden ? [TraceEvents.Hidden] : Array.Empty<string>(),
            .. shown ? [TraceEvents.Shown] : Array.Empty<string>(),
        ];
        (_shownOwed, _wasHidden) = (_shownOwed && !shown && !hiding, hiding);
        if (owed.Count > 0)
        {
            // What the panels were given reaches the screen with the transaction's commit, which this sends now.
            CoreAnimation.CATransaction.Flush();
            owed.ForEach(name => _trace.Write(name));
        }
    }

    private OverlayPaint SceneOf(ThermiConfig config)
    {
        var texts = Texts.For(config.Language, CultureInfo.CurrentUICulture);
        var input = new TrayInput(_feed.Latest, _feed.State, _parts.Culture, texts, _parts.Look.LightMenuBar, "")
        {
            History = _parts.History,
            HideOverlays = _parts.Visibility.HideOverlays,
            HighContrast = _parts.Look.HighContrast is not null,
            WindowOpen = _parts.Window.WindowOpen,
            Editing = _parts.Window.Editing(config.Overlays.Count),
            Busiest = _busiest.Now,
            Os = HostOs.MacOS,
        };
        return new OverlayPaint(config, Settings.Problem, _screens, input, _parts.Look.HighContrast);
    }
}
