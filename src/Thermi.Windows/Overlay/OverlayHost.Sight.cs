using Thermi.App.Overlay;
using Thermi.Core.Placement;
using Thermi.Core.Placement.Mirror;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Windows.Logging;
using Thermi.Windows.Tray;
using Thermi.Windows.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Power;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Thermi.Windows.Overlay;

// Nobody sees the overlays while the session is away, as Desktop.UserState says, or its display is off: they draw nothing and
// their own frames rest, while the sensors are still read, so the history, the notices and the agents stay right. Windows
// tells at once; the tick asks again, which sees a screen saver Windows never tells of, and heals a word missed. Which
// windows there are to show, one per overlay and copy, is kept here too, as the same paint decides it.
internal sealed partial class OverlayHost
{
    // The display's state as Windows gives it: off, on, or dimmed, which still shows.
    private const uint DisplayOff = 0;

    // Long enough for the key that locked the session or turned its display off to be let go.
    private static readonly TimeSpan KeyLetGo = TimeSpan.FromSeconds(1);

    private IDisposable? _sightWatch;
    private NotificationState _state;
    private bool _locked;
    private long _lockedAt;
    private bool _dark;
    private long _darkAt;

    /// <summary>Where each reading's minute goes, the history kept on disk, whether or not anybody sees the overlays.</summary>
    internal App.Archive.ArchiveRecorder? Archive { get; init; }

    /// <summary>What the history records of each reading: what the overlay shows, the ping's with it, or none while the service sends none.</summary>
    internal Func<Snapshot?> Recorded { get; init; } = () => null;

    // Whether a full-screen app was in front on any monitor at the last paint, or the last tick while nobody sees the overlays.
    private bool _fullScreen;

    // The windows that covered a whole monitor at the last tick, for the remote-session rule, which a walk of every window
    // tells, too dear for each paint.
    private IReadOnlyList<ForegroundWindow> _covering = [];

    private bool Seen => !_locked && _state != NotificationState.Away && !_dark;

    private void WatchSight()
    {
        _sightWatch = _environment.Sight.Watch(Hwnd);
        _state = _environment.Sight.State();
    }

    private void ForgetSight() => _sightWatch?.Dispose();

    // Asked once a second, for whether anybody is there and for the full-screen rule, which every paint till the next tick
    // reads. A lock holds till its unlock, and a display off till it is back, unless the word was missed: a key or the
    // mouse since, past the moment that lets go of the key that locked it or turned it off. Unseen, no paint reads the
    // window in front, which "Notify me" waits on, and no overlay needs keeping on top; seen just now, they were raised.
    private void LookAgain()
    {
        _covering = _environment.Covering();
        var seen = Seen;
        _state = _environment.Sight.State();
        var input = _environment.Sight.SinceInput();
        _locked = _locked && !InputSince(_lockedAt, input);
        _dark = _dark && !InputSince(_darkAt, input);
        SightChanged(seen);
        if (!Seen)
        {
            var screens = _desktop.Screens();
            FullScreen(MirrorCopies.Expand(_settings.Config, screens).Config, screens, _environment.Foreground());
        }
        else if (seen)
        {
            Raise();
        }
    }

    private bool InputSince(long at, TimeSpan sinceInput) => _actions.Time.GetElapsedTime(at) - sinceInput > KeyLetGo;

    private IReadOnlyList<bool> FullScreen(ThermiConfig config, IReadOnlyList<Screen> screens, ForegroundWindow? foreground)
    {
        var fullScreen = OverlayVisibility.FullScreen(config, screens, foreground, _state);
        _fullScreen = fullScreen.Any(full => full);
        return fullScreen;
    }

    // What covers each overlay's monitor: a full-screen app in front, or a remote session full screen, in front or not.
    private (IReadOnlyList<bool> FullScreen, IReadOnlyList<bool> Remote) Covered(ThermiConfig config, IReadOnlyList<Screen> screens) =>
        (FullScreen(config, screens, _environment.Foreground()), OverlayVisibility.RemoteSession(config, screens, _covering));

    // True when the message said the session locked or unlocked, or its display went off, came back or dimmed.
    private bool Heard(uint message, nuint wParam, nint lParam)
    {
        var seen = Seen;
        if (message == PInvoke.WM_WTSSESSION_CHANGE && (wParam == PInvoke.WTS_SESSION_LOCK || wParam == PInvoke.WTS_SESSION_UNLOCK))
        {
            // An unlock says somebody is there now, whatever Windows said at the last tick, which asks again.
            (_locked, _lockedAt) = (wParam == PInvoke.WTS_SESSION_LOCK, _actions.Time.GetTimestamp());
            _state = !_locked && _state == NotificationState.Away ? NotificationState.Normal : _state;
        }
        else if (message == PInvoke.WM_POWERBROADCAST && wParam == PInvoke.PBT_POWERSETTINGCHANGE && SessionSight.DisplayState(lParam) is { } state)
        {
            _dark = state == DisplayOff;
            _darkAt = _actions.Time.GetTimestamp();
        }
        else
        {
            return false;
        }

        SightChanged(seen);
        return true;
    }

    // Seen again, each overlay draws once, even with nothing new: the compositor may have dropped a layered window's
    // picture meanwhile, as a driver reset or a remote session's handover does.
    private void SightChanged(bool seen)
    {
        if (Seen == seen)
        {
            return;
        }

        if (Seen)
        {
            _overlays.ForEach(overlay => overlay.DrawAgain());
            Raise();
            RequestPaint();
        }
        else
        {
            _overlays.ForEach(overlay => overlay.Rest());
        }
    }

    private void OnePerWindow(MirrorView windows) => MirrorWindows.Keep(
        _overlays, windows, window => window.Shown, (at, shown) => new OverlayWindow(at, shown, _settings, _actions, _log), window => window.Dispose());

    private void Raise() => _overlays.ForEach(overlay => overlay.Raise());

    // The overlay a window shows, by its place among the windows, or the first where none is.
    private int OverlayOf(int? window) => window is { } at && at < _overlays.Count ? _overlays[at].Shown.Overlay : 0;

    private void Repaint()
    {
        if (!_settings.Loaded || !Seen)
        {
            return;
        }

        var config = _settings.Config;
        var screens = _desktop.Screens();
        var scene = Scene(config, screens);
        var windows = scene.View;
        OnePerWindow(windows);

        var editing = _link.Editing(config.Overlays.Count);
        var (fullScreen, remote) = Covered(windows.Config, screens);
        var shown = _visibility.Decide(windows.Config, fullScreen, remote);
        for (var at = 0; at < _overlays.Count; at++)
        {
            if (shown[at] == OverlayShown.Shown)
            {
                _overlays[at].Marks = _link.Marks(windows.Shown[at].Overlay, editing, windows.Config.Overlays[at], scene.LightTaskbar, scene.Accent);
                _overlays[at].Repaint(scene);
            }
            else
            {
                _overlays[at].Hide();
            }
        }

        Tray?.Refresh(new TrayState(scene, _link.WindowOpen));
        _log.Painted();
    }
}

/// <summary>
/// How the host learns whether anybody can see the session: what Windows tells the window <see cref="Watch"/> registers as
/// the session locks or unlocks and its display goes off or on, what Windows says the user is doing now, away included,
/// and how long since the last input. The session's display, not the console's, so a remote session that shows the
/// overlays keeps drawing them.
/// </summary>
internal sealed record SessionSight(Func<HWND, IDisposable> Watch, Func<NotificationState> State, Func<TimeSpan> SinceInput)
{
    // No answer of the last input counts as none, so it ends no display off or lock.
    public static SessionSight Real { get; } = new(window => new Registration(window), Desktop.UserState, () => Desktop.SinceInput() ?? TimeSpan.MaxValue);

    /// <summary>The session display's state a power setting's message carries, or null for another setting's.</summary>
    public static unsafe uint? DisplayState(nint lParam)
    {
        var setting = (POWERBROADCAST_SETTING*)lParam;
        return setting is not null && setting->PowerSetting == PInvoke.GUID_SESSION_DISPLAY_STATUS && setting->DataLength >= sizeof(uint)
            ? *(uint*)&setting->Data
            : null;
    }

    // Windows answers the display's registration at once with its state now, and then each time it changes.
    private sealed unsafe class Registration : IDisposable
    {
        private readonly HWND _window;
        private readonly HPOWERNOTIFY _display;

        public Registration(HWND window)
        {
            _window = window;
            PInvoke.WTSRegisterSessionNotification(window, PInvoke.NOTIFY_FOR_THIS_SESSION);
            var display = PInvoke.GUID_SESSION_DISPLAY_STATUS;
            _display = PInvoke.RegisterPowerSettingNotification(new HANDLE(window.Value), &display, REGISTER_NOTIFICATION_FLAGS.DEVICE_NOTIFY_WINDOW_HANDLE);
        }

        public void Dispose()
        {
            PInvoke.UnregisterPowerSettingNotification(_display);
            PInvoke.WTSUnRegisterSessionNotification(_window);
        }
    }
}
