using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Thermi.App.Gestures;
using Thermi.App.Overlay;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Linux.Desktop;
using Thermi.Linux.Gnome;
using Thermi.Linux.Updates;
using Thermi.Linux.Window;

namespace Thermi.Linux.Overlay.Link;

/// <summary>
/// What links the running overlay to the rest of the session, past its surfaces: the settings window, whose messages it
/// hears and answers; a second start of thermi, which hands it what it asks, as Windows' does; the
/// desktop's look, which it follows as the settings portal says it changes, and on KDE Plasma as its config files do;
/// systemd's watchdog, told each second, and its SIGTERM at sign-out, which ends the overlay as "Exit thermi" does; and the
/// package that updates thermi, which it hands over to.
/// </summary>
internal sealed partial class OverlayLinks : IDisposable
{
    /// <summary>The exit code the overlay's unit starts it again on, as after a crash, and counts as no failure.</summary>
    public const int HandOverCode = 75;

    // The bus's call of a second start in the version before Launch, with the start's token alone.
    private const string BeforeLaunch = "Open";

    private readonly Gio.DBusConnection _bus;
    private readonly OverlayParts _parts;
    private readonly Watchdog _watchdog;
    private readonly Func<bool> _dragging;
    private readonly Action _quit;
    private readonly List<Gio.FileMonitor> _watches = [];
    private DesktopPortal? _portal;
    private ProgramFolder? _folder;
    private OverlayHandOver? _handOver;
    private PosixSignalRegistration? _terminated;

    /// <summary>
    /// The links of the overlay that <paramref name="quit"/> ends, whose pointers say whether a drag is under way, with what
    /// systemd handed its <paramref name="unit"/>.
    /// </summary>
    public OverlayLinks(Gio.DBusConnection bus, OverlayParts parts, Action quit, Func<bool> dragging, Watchdog.Handed unit)
    {
        (_bus, _parts, _quit, _dragging) = (bus, parts, quit, dragging);
        _watchdog = new Watchdog(parts.Log, unit);
    }

    /// <summary>The overlay's exit code: 0, or <see cref="HandOverCode"/> once it ended to hand over to an update.</summary>
    public int ExitCode => _handOver?.HandedOver == true ? HandOverCode : 0;

    /// <summary>
    /// Asks the overlay already running in this session what this start asks, with the desktop's token this start was
    /// given, so a window it opens comes in front as one the launcher started; true once it took it.
    /// </summary>
    public static bool HandOver(Gio.DBusConnection bus, ILogger log, LaunchAsk ask)
    {
        // An overlay of the version before, which runs until it hands over to an update at a quiet moment, knows only Open,
        // which opens the window: a start that means the window still gets it there.
        var token = LaunchTokens.Given() ?? "";
        return Ask(bus, log, OverlayObject.Launch, token, ask.ToString())
            || (ask is LaunchAsk.Open or LaunchAsk.Settings && Ask(bus, log, BeforeLaunch, token));
    }

    private static bool Ask(Gio.DBusConnection bus, ILogger log, string method, params string[] values)
    {
        try
        {
            using var asked = GLib.Variant.NewTuple([.. values.Select(GLib.Variant.NewString)]);
            using var _ = bus.CallSync(
                ShellLink.Name, OverlayObject.Path, OverlayObject.Name, method, asked, null, Gio.DBusCallFlags.NoAutoStart, -1, null);
            return true;
        }
        catch (GLib.GException ex)
        {
            NotHandedOver(log, ex);
            return false;
        }
    }

    /// <summary>
    /// The overlay's loop runs: it looks for the window, follows the desktop's look, tells the watchdog, ends on SIGTERM,
    /// and watches its program's files for an update. An install with no unit of thermi's own has the sensors alone.
    /// </summary>
    public void Start(bool firstStart)
    {
        _terminated = Termination.QuitsOn(_quit);
        _parts.Window.Start(firstStart, sensorsOnly: firstStart && Agents.LinuxAgentEnvironment.InstalledSensorsOnly());
        var folder = _folder = new ProgramFolder(_parts.Time, _parts.Log);
        var idle = new SessionIdle(_bus, _parts.Log);
        var handOver = _handOver = new OverlayHandOver(() => folder.SinceChange, () => (idle.SinceInput(), idle.Locked()), _quit, _parts.Log);
        // The menus offer the restart for the version a package put in place, as About does. No window holds the hand-over back
        // here, and one opened since the package is the new version's, which offers none, so the overlay hands over itself
        // and an open window is told too, to follow it from where it is.
        _parts.Restart = new UpdateRestart(
            () => Agents.LinuxAbout.Updates(folder.InPlace()).Restart,
            () =>
            {
                handOver.Heard(new RestartAsked());
                _parts.Window.Restart(() => { });
            });
        _portal = new DesktopPortal(_bus, Looked, _parts.Log);
        Watch();
        Looked();
    }

    // KDE Plasma's panels change colour with its Plasma theme or its colour scheme, which its config files say as it writes
    // them, and the settings portal does not for the theme.
    private void Watch()
    {
        if (!DesktopLooks.OnPlasma())
        {
            return;
        }

        foreach (var file in new[] { "plasmarc", "kdeglobals" })
        {
            var monitor = Gio.FileHelper.NewForPath(Path.Combine(DesktopLooks.ConfigHome(), file)).MonitorFile(Gio.FileMonitorFlags.None, null);
            MainLoopRelease.Lasting.On(Gio.FileMonitor.ChangedSignal, monitor, (_, _) => Looked());
            _watches.Add(monitor);
        }
    }

    /// <summary>The overlay's second: the watchdog hears its loop runs, and an update settled hands over at a quiet one.</summary>
    public void Tick()
    {
        _watchdog.Tell();
        _handOver?.Tick(_dragging(), _parts.Visibility.HideOverlays);
    }

    /// <summary>
    /// A message of the settings window's, as <see cref="OverlayObject"/> took it from <paramref name="caller"/>; one that does
    /// not read is dropped, and settings to show from any but the window's own process too, as any program of the person's
    /// can call the overlay.
    /// </summary>
    public void Heard(string payload, string caller)
    {
        if (WindowObject.Read(payload) is not { } message || (message is Live or RestartAsked && !_parts.Channel.IsWindow(caller)))
        {
            Dropped(_parts.Log);
            return;
        }

        _handOver?.Heard(message);

        // The window's call returns first, so neither side sends inside the other's handler.
        if (_parts.Window.Heard(message))
        {
            _parts.Post(_parts.Window.SendHistory);
        }
    }

    /// <summary>
    /// A second start of thermi's ask: the row of thermi's menu it means, chosen in <paramref name="menu"/>, so a window it
    /// opens comes in front with the token that start was given.
    /// </summary>
    public void Launched(string token, LaunchAsk ask, IMenuHost menu)
    {
        _parts.Channel.Token = token.Length > 0 ? token : null;
        if (Launches.RowOf(ask, _parts.Settings.Config, _parts.Visibility.HideOverlays) is { } row)
        {
            MenuChoices.Choose(menu, row, null);
        }
    }

    /// <summary>The window opened or closed: its marks and fades change.</summary>
    public void WindowChanged()
    {
        _parts.Window.LookForWindow();
        _parts.RequestPaint();
    }

    public void Dispose()
    {
        _terminated?.Dispose();
        _portal?.Dispose();
        _watches.ForEach(watch => watch.Dispose());
        _watchdog.Dispose();
        _folder?.Dispose();
    }

    private void Looked()
    {
        var portal = _portal;
        var contrast = portal?.HighContrast == true ? DesktopLooks.Contrasted : null;
        var accent = contrast?.Highlight ?? RgbOf(portal?.Accent) ?? DesktopLooks.Accent(null);
        _parts.Look = new DesktopLook(contrast, accent, portal?.Scheme == true, DesktopLooks.LightPanels());
        _parts.RequestPaint();
    }

    private static Rgb? RgbOf(string? accent) =>
        accent is { Length: 7 } && accent[0] == '#' && int.TryParse(accent.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? new Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "The overlay that runs in this session did not take the request to open the settings window")]
    private static partial void NotHandedOver(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A message from the settings window could not be read: it is dropped")]
    private static partial void Dropped(ILogger logger);
}
