using System.Globalization;
using CoreFoundation;
using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.App.SettingsFile;
using Thermi.Core.Bridge;
using Thermi.Core.Editing;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Link;
using Thermi.MacOS.Logging;
using Thermi.MacOS.Overlay.Pointer;

namespace Thermi.MacOS.Overlay;

/// <summary>
/// thermi's overlay process on macOS: AppKit's main thread runs the panels, the paints and the pointer, and what comes
/// from other threads, the readings, the settings file and the once-a-second tick, is posted to it. Each overlay of the
/// settings shows in its panel as Core's <see cref="OverlayVisibility"/> says, an app full screen being one whose window
/// covers its monitor, as the window server lists it.
/// </summary>
internal sealed class OverlayHost : IDisposable
{
    // Readings drift from a second apart, so the tick paints only once they are late, never a second time between two.
    private static readonly TimeSpan Late = TimeSpan.FromSeconds(1.5);

    private readonly ISensorFeed _feed;
    private readonly OverlayParts _parts;
    private readonly List<DesktopOverlay> _overlays = [];
    private readonly TraceEvents _trace;
    private readonly PressWatch _press;
    private readonly WindowChannel _window;
    private readonly List<NSObject> _heard = [];
    private MacScreens _screens = MacScreens.None;
    private IReadOnlySet<string> _full = new HashSet<string>();
    private long? _readAt;

    // What --trace still owes: each once the paint after what made it is on screen.
    private bool _shownOwed = true;
    private bool _wasHidden;
    private bool _loaded;
    private bool _editOwed;
    private bool _droppedOwed;
    private bool _droppedOnSave;

    public OverlayHost(Settings settings, ISensorFeed feed, TraceEvents trace, ILogger log)
    {
        _feed = feed;
        _trace = trace;
        _window = new WindowChannel(log, trace.Time, trace.On, Post);
        _parts = new OverlayParts(settings, trace.Time, CultureInfo.CurrentCulture, log)
        {
            Channel = _window,
            Escape = new EscapeKey(log, () => Post(Escaped)),
            RequestPaint = () => Post(Repaint),
            Post = Post,
            Screens = () => _screens,
            OpenSettings = (overlay, item) => _parts!.Window.OpenWindow(overlay, item),
            Settle = Settle,
            Dropped = Dropped,
            Shown = Boxes,
            JoinAt = (onto, cursor, within) => onto < _overlays.Count ? _overlays[onto].JoinAt(cursor, within) : default,
            Trace = name => trace.Write(name),
            Holding = held => _press!.Holding(held),
        };
        _press = new PressWatch(_parts, _overlays);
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
    }

    private Settings Settings => _parts.Settings;

    private ILogger Log => _parts.Log;

    /// <summary>Runs AppKit's main loop until <see cref="Stop"/>, then takes every overlay off the screen.</summary>
    public int Run()
    {
        var app = NSApplication.SharedApplication;
        app.ActivationPolicy = NSApplicationActivationPolicy.Accessory;
        // VoiceOver reaches the values through thermi's menu bar item and its menu, never through the overlays' panels.
        app.AccessibilityWindows = [];
        if (!WindowServer.SetsCursorInBackground())
        {
            Log.CursorRefused();
        }

        _parts.Window.Start(firstStart: false, sensorsOnly: false);
        _window.Listen(app);
        Listen();
        _feed.Received += (_, _) => Post(Record);
        Settings.Changed += (_, _) => Post(SettingsChanged);
        using var watcher = Settings.Watch(Log);
        Settings.FileChanged();
        Monitors();
        using var pointer = new PointerWatch(() => Post(Pointer));
        using var ticks = _parts.Time.CreateTimer(_ => Post(Tick), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        app.Run();
        _overlays.ForEach(overlay => overlay.Hide());
        OverlayState.Clear();
        return 0;
    }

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

        _press.Dispose();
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

    private void Escaped() => _overlays.ForEach(overlay => overlay.Pointer.Cancel());

    // The menu bar's hiding, the look and an app going full screen, which reach thermi as no news, read each second.
    private void Tick()
    {
        var look = MacLook.Now();
        var screens = MacScreens.Read();
        var moved = !screens.Screens.SequenceEqual(_screens.Screens);
        if (moved)
        {
            _screens = screens;
            WriteState();
        }

        var full = FullScreenRead();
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
    }

    private void Record()
    {
        if (_feed.Latest is not { } snapshot)
        {
            return;
        }

        var config = Settings.Config;
        _parts.History.Add(config, snapshot);
        _readAt = _parts.Time.GetTimestamp();
        Repaint(second: true);
    }

    // The first is the file's first read; each after, a change saved: a drop's, when one waits on it, or else an edit.
    private void SettingsChanged()
    {
        _editOwed |= _loaded && !_droppedOnSave;
        _loaded = true;
        _droppedOwed |= _droppedOnSave;
        _droppedOnSave = false;
        _ = FullScreenRead();
        Repaint();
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
        if (_screens.Monitors.Count == 0)
        {
            // Nothing shows, but the second is thermi's all the same.
            if (second)
            {
                _trace.Write(TraceEvents.Paint);
            }

            return;
        }

        while (_overlays.Count < config.Overlays.Count)
        {
            _overlays.Add(new DesktopOverlay(_overlays.Count, _parts));
        }

        while (_overlays.Count > config.Overlays.Count)
        {
            _overlays[^1].Hide();
            _overlays[^1].Dispose();
            _overlays.RemoveAt(_overlays.Count - 1);
        }

        var scene = SceneOf(config);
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

        Announce(second);
    }

    // Each event --trace owes, once the panels show what the paint drew.
    private void Announce(bool second)
    {
        var hiding = _parts.Visibility.HideOverlays;
        // At start, the overlays are shown once they show what the service says: its first second, or that it is stopped.
        var shown = !hiding && (_wasHidden || (_shownOwed && (_feed.Latest is not null || _feed.State != ServiceState.Running)));
        List<string> owed =
        [
            .. second ? [TraceEvents.Paint] : Array.Empty<string>(),
            .. _editOwed ? [TraceEvents.EditApplied] : Array.Empty<string>(),
            .. _droppedOwed ? [TraceEvents.Dropped] : Array.Empty<string>(),
            .. hiding && !_wasHidden ? [TraceEvents.Hidden] : Array.Empty<string>(),
            .. shown ? [TraceEvents.Shown] : Array.Empty<string>(),
        ];
        (_editOwed, _droppedOwed, _shownOwed, _wasHidden) = (false, false, _shownOwed && !shown && !hiding, hiding);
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
            Os = HostOs.MacOS,
        };
        return new OverlayPaint(config, Settings.Problem, _screens, input, _parts.Look.HighContrast);
    }

    private List<PixelRect?> Boxes() => [.. _overlays.Select(overlay => overlay.Box)];

    // The pointer anywhere moves the fade of the overlays that fade near it, and whether each takes it there.
    private void Pointer()
    {
        _parts.Cursor = _screens.Thermi(NSEvent.CurrentMouseLocation);
        var overlays = Settings.Config.Overlays;
        for (var at = 0; at < _overlays.Count && at < overlays.Count; at++)
        {
            _overlays[at].Over(_parts.Cursor);
            _overlays[at].Fade(overlays[at]);
        }
    }

    // The others measured as they show now, each as its painter fits it beside the rest on its taskbar.
    private EditResult Settle(ThermiConfig before, ThermiConfig after)
    {
        var scene = SceneOf(after);
        return TaskbarRow.Settled(before, after, _screens.Screens, Boxes(), (at, room) => Placed(scene, at, after.Overlays[at], room));
    }

    private PixelRect Placed(OverlayPaint scene, int at, OverlayConfig overlay, Func<(int Width, int Height), int?>? room = null)
    {
        var (width, height) = at < _overlays.Count ? _overlays[at].Measure(scene, overlay, room) : (0, 0);
        var place = Snaps.Locate(overlay, _screens.Screens, width, height) ?? new Position(0, 0);
        return new PixelRect(place.X, place.Y, place.X + width, place.Y + height);
    }
}
