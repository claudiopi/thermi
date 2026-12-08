using Microsoft.Extensions.Logging;
using Thermi.App.Link;
using Thermi.App.Logging;
using Thermi.App.Painting;
using Thermi.App.Processes;
using Thermi.App.Window;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Messages;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Updates;
using Thermi.Linux.Agents;
using Thermi.Linux.Desktop;
using Thermi.Linux.Processes;
using Thermi.Linux.Updates;

namespace Thermi.Linux.Window;

/// <summary>
/// What the window's bridge asks of Linux, from GTK, the session's bus and the desktop's prompts. Updates are the package
/// manager's. Used on GTK's loop alone.
/// </summary>
internal sealed partial class LinuxHost : IWindowHost, IDisposable
{
    // GTK's minor version from which it has GtkInterfaceColorScheme, and that enum's dark and light.
    private const int InterfaceColorScheme = 20;
    private const int SchemeDark = 2;
    private const int SchemeLight = 3;

    private readonly ILogger _log;
    private readonly DesktopPortal _portal;
    private readonly UserUnit _signInUnit;
    private readonly Gnome.ShellLink? _link;
    private readonly WindowScreens _screens;
    private readonly OverlayLink _overlay;
    private readonly BusObjects? _objects;

    // GNOME as the overlay tells it, by its Shell on the bus, so a window started without the session's variables names the
    // top bar as the overlay sits on it, and Budgie's, which names GNOME, none.
    private readonly bool _gnome;
    private WindowEnd? _windowEnd;
    private WindowTheme _theme;
    private bool? _dark;
    private ExtensionState? _extension;
    private bool? _signIn;

    public LinuxHost(ILogger log, TimeProvider time)
    {
        _log = log;
        _signInUnit = new UserUnit(time);
        var bus = Connect();
        _portal = new DesktopPortal(bus, Changed, log);
        _link = bus is null ? null : new Gnome.ShellLink(bus, log) { StateChanged = () => Turn.Post(Changed) };
        _gnome = DesktopSession.IsGnome();
        _extension = ExtensionOf();
        _screens = new WindowScreens(bus, _link, Turn.Post, () => DesktopChanged?.Invoke(), log);
        _overlay = new OverlayLink(bus, () =>
        {
            _screens.AskOverlay();
            DesktopChanged?.Invoke();
            OverlayChanged?.Invoke();
        });
        _objects = bus is null ? null : new BusObjects(bus, Turn.Post, log);
    }

    public Gtk.Window? Window { get; set; }

    /// <summary>Does what the page's caption asks, as the window that holds the press it came from answers it.</summary>
    public Action<CaptionAction>? Captioned { get; set; }

    /// <summary>Runs when the desktop changed its scheme, accent or contrast, or the extension came or went.</summary>
    public Action? DesktopChanged { get; set; }

    /// <summary>Runs on GTK's loop when the overlay started or ended.</summary>
    public Action? OverlayChanged { get; set; }

    /// <summary>The window's side of an update, once it follows the program's files.</summary>
    public WindowUpdates? Follows { get; set; }

    public HostDesktop Desktop => new(
        HostOs.Linux, _portal.Accent, _extension, _portal.HighContrast,
        HostDesktop.BarOf(Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"), _gnome), Window?.IsMaximized() ?? false);

    // Linux's packages install the sensors for everyone already.
    public bool ForEveryone => false;

    // GTK's loop turns on while systemctl answers, and GLib's context brings the answer back to it.
    public async Task<bool> StartsAtSignIn() => _signIn ??= await _signInUnit.OnAsync(CancellationToken.None);

    public async Task StartAtSignIn(bool on)
    {
        try
        {
            await _signInUnit.SetAsync(on, CancellationToken.None);
        }
        finally
        {
            _signIn = null;
        }
    }

    /// <summary>
    /// The theme Settings chose, or the desktop's scheme while it chose none or the desktop asks for high contrast, which
    /// WebKit's page follows; a desktop that prefers no scheme is light, as GNOME's default. GTK is told only as the
    /// answer changes, as each edit of the settings asks again.
    /// </summary>
    public void Theme(WindowTheme theme)
    {
        _theme = theme;
        var dark = WindowThemes.Dark(theme, lightApps: _portal.Scheme != true, _portal.HighContrast);
        if (dark != _dark && Gtk.Settings.GetDefault() is { } settings)
        {
            _dark = dark;
            Scheme(settings, dark);
        }
    }

    // GTK 4.20 takes the scheme an app prefers as gtk-interface-color-scheme, and warns of each set of the older
    // gtk-application-prefer-dark-theme, which an older GTK, as 4.14, takes alone.
    private static void Scheme(Gtk.Settings settings, bool dark)
    {
        if (Gtk.Functions.GetMinorVersion() < InterfaceColorScheme)
        {
            settings.GtkApplicationPreferDarkTheme = dark;
            return;
        }

        using var value = new GObject.Value(GObject.Functions.TypeFromName("GtkInterfaceColorScheme"));
        value.SetEnum(dark ? SchemeDark : SchemeLight);
        settings.SetProperty("gtk-interface-color-scheme", value);
    }

    public IReadOnlyList<Screen> Screens() => _screens.Screens;

    public bool LightTaskbar() => DesktopLooks.LightPanels();

    public HighContrastColors? HighContrast() => _portal.HighContrast ? DesktopLooks.Contrasted : null;

    public IOverlayPainter Painter() => new WindowPainter();

    public double? BaseClock() => DesktopLooks.BaseClock();

    // Linux's hotkeys are the desktop's, through the Shell or its portal, and take no key from a layout.
    public IReadOnlySet<int> AltGrKeys() => new HashSet<int>();

    public bool HotkeyHeld(string combination, HotkeysConfig? own) => false;

    // The overlay registers its hotkeys with the desktop, which tells it, not the window, of one it refused.
    public long? HotkeyStatus() => _overlay.HotkeyStatus();

    public bool OverlayRunning() => _overlay.Running;

    /// <summary>The game the running overlay picked, as <see cref="OverlayLink.Game"/> says, from any thread.</summary>
    public int? Game() => _overlay.Game();

    public void RestHotkeys(bool rest)
    {
        // The overlay's hotkeys are the desktop's own on Linux, which a field of the page does not take while it listens.
    }

    public void Editing(int? overlay, string? selected, string? pointed) => _windowEnd?.Editing(overlay, selected, pointed);

    /// <summary>
    /// The window's end of its link with the overlay hears it on the bus from now on, and asks it for its ten minutes; a
    /// message the overlay lets the window come in front for brings it there with the desktop's token, on the item it picks.
    /// </summary>
    public void Listen(WindowEnd link, Action<string, string?> front)
    {
        _windowEnd = link;
        _objects?.Serve(WindowProcess.Id, WindowObject.Path, new WindowObject(
            (message, token) =>
            {
                link.Received(message);
                if (token.Length > 0)
                {
                    front(token, message switch
                    {
                        Select select => select.ItemId,
                        Raise raise => raise.ItemId,
                        _ => null,
                    });
                }
            },
            () => MessageDropped(_log)));
        _overlay.Send(new HistoryAsked());
    }

    /// <summary>What the page edits, selects and points at, which the running overlay marks, and the settings it shows.</summary>
    public void Tell(WindowMessage message) => _overlay.Send(message);

    public void ExitThermi()
    {
        _overlay.Quit();
        Window?.Close();
    }

    public void Caption(CaptionAction action) => Captioned?.Invoke(action);

    // As a systemd user unit, which ends it with the session; thermi.service also restarts it if it fails.
    public async Task<bool> StartOverlay()
    {
        var started = await LinuxFixes.StartOverlay(Environment.ProcessPath ?? "/usr/bin/thermi");
        if (!started)
        {
            OverlayNotStarted(_log);
        }

        return started;
    }

    public void Open(string target, ILogger log)
    {
        var uri = target.Contains("://", StringComparison.Ordinal) ? target : Gio.FileHelper.NewForPath(target).GetUri();
        _ = Launch(Gtk.UriLauncher.New(uri), uri, log);
    }

    public bool Copy(string text)
    {
        if (Gdk.Display.GetDefault()?.GetClipboard() is not { } clipboard)
        {
            return false;
        }

        clipboard.SetText(text);
        return true;
    }

    public async Task<string?> Paste()
    {
        try
        {
            return Gdk.Display.GetDefault()?.GetClipboard() is { } clipboard ? await clipboard.ReadTextAsync() : null;
        }
        catch (GLib.GException)
        {
            return null;
        }
    }

    public async Task<string?> SaveFile(string kind, string extension, string name)
    {
        using var dialog = Dialog(kind, extension);
        dialog.SetInitialName(name + extension);
        try
        {
            return (await dialog.SaveAsync(Window))?.GetPath();
        }
        catch (GLib.GException)
        {
            return null;
        }
    }

    public async Task<string?> OpenFile(string kind, string extension)
    {
        using var dialog = Dialog(kind, extension);
        try
        {
            return (await dialog.OpenAsync(Window))?.GetPath();
        }
        catch (GLib.GException)
        {
            return null;
        }
    }

    // Linux reads the CPU's sensors with the kernel's own drivers.
    public Task<DriverInstall> InstallDriver() => Task.FromResult(DriverInstall.NotInstalled);

    public Task<bool> StartService() => LinuxFixes.StartService();

    /// <summary>
    /// Installs the extension behind GNOME's prompt, turns it on, asks for its update, or, for the package's copy the Shell has
    /// yet to read, signs out behind GNOME's dialog or turns it on in the person's settings where they turned it off; with
    /// every extension of theirs off, a switch of theirs, nothing: true once it runs or was asked; false otherwise.
    /// </summary>
    public async Task<bool> InstallExtension()
    {
        if (_link is null || _extension is not { } fix || fix == ExtensionState.AllOff)
        {
            return false;
        }

        if (fix == ExtensionState.NextSignIn)
        {
            return await LinuxFixes.SignOut();
        }

        // The Shell's own switch knows nothing of a copy it has yet to read: the person's settings turn it on for the next
        // sign-in, which the window then offers.
        if (fix == ExtensionState.Disabled && _link.State() == Gnome.ShellExtensionState.Unread)
        {
            var on = Gnome.ShellSettings.TurnOnTurnedOff();
            _extension = ExtensionOf();
            return on;
        }

        try
        {
            using var answer = await (fix switch
            {
                ExtensionState.Missing => _link.InstallAsync(),
                ExtensionState.Disabled => _link.EnableAsync(),
                ExtensionState.OtherVersion or ExtensionState.Enabled => _link.CheckForUpdatesAsync(),
                // Answered above: a lookup would send the person's extensions to extensions.gnome.org for nothing.
                ExtensionState.NextSignIn or ExtensionState.AllOff => throw new System.Diagnostics.UnreachableException(),
                _ => throw new System.Diagnostics.UnreachableException(),
            });
        }
        catch (GLib.GException)
        {
            // Declined or offline: what the Shell has now says which.
        }

        _extension = ExtensionOf();
        return fix == ExtensionState.OtherVersion || _extension == ExtensionState.Enabled;
    }

    public UpdateLine Updates() => LinuxAbout.Updates(Follows?.InPlace());

    public void CheckUpdates()
    {
        // The package manager updates thermi with the rest of the system, as the person runs it.
    }

    public void RestartToUpdate(DesktopPickEventArgs at) => Follows?.Restart(at, this, _overlay);

    // Beside thermi in the install's folder, by its name where a client finds it on the PATH.
    public AgentsView Agents(ValueFormat format, TimeZoneInfo zone) => AgentActivity.View(
        AgentSetup.Command(System.IO.Path.Combine(AppContext.BaseDirectory, AgentSetup.Program), (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')),
        AgentActivity.Changes(AgentsLog.Lines(ThermiLog.AgentsPath)),
        format,
        zone);

    public IProcesses? Processes() => new LinuxProcesses();

    public void Dispose()
    {
        _objects?.Dispose();
        _portal.Dispose();
        _link?.Dispose();
        _overlay.Dispose();
    }

    private static Gtk.FileDialog Dialog(string kind, string extension)
    {
        var filter = Gtk.FileFilter.New();
        filter.SetName(kind);
        filter.AddPattern("*" + extension);
        var filters = Gio.ListStore.New(Gtk.FileFilter.GetGType());
        filters.Append(filter);
        var dialog = Gtk.FileDialog.New();
        dialog.SetFilters(filters);
        dialog.SetDefaultFilter(filter);
        return dialog;
    }

    // The session's one connection, which GirCore hands out as one object to every part of the process: it stays open.
    private static Gio.DBusConnection? Connect()
    {
        try
        {
            return Gio.Functions.BusGetSync(Gio.BusType.Session, null);
        }
        catch (GLib.GException)
        {
            return null;
        }
    }

    private async Task Launch(Gtk.UriLauncher launcher, string uri, ILogger log)
    {
        try
        {
            await launcher.LaunchAsync(Window);
        }
        catch (GLib.GException ex)
        {
            OpenRefused(log, uri, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Neither the overlay's user unit nor a unit of its own started")]
    private static partial void OverlayNotStarted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A message from the overlay could not be read: it is dropped")]
    private static partial void MessageDropped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The desktop did not open {Target}")]
    private static partial void OpenRefused(ILogger logger, string target, Exception error);

    private ExtensionState? ExtensionOf() => _link is null || !_gnome ? null : LinuxFixes.ExtensionFix(_link.State());

    // The desktop's look or the extension changed: the extension is asked again, as a sign-in or the Shell may have changed it.
    private void Changed()
    {
        _extension = ExtensionOf();
        Theme(_theme);
        DesktopChanged?.Invoke();
    }
}
