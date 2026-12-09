using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Link;
using Thermi.App.Logging;
using Thermi.App.Painting;
using Thermi.App.Processes;
using Thermi.App.Window;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Placement;
using Thermi.Core.Settings;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Cli.Processes;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Link;
using Thermi.MacOS.Painting;
using Thermi.MacOS.Processes;
using Thermi.MacOS.Updates;

namespace Thermi.MacOS.Window;

/// <summary>
/// What the window's bridge asks of macOS, from AppKit and launchd: the person's agents start the overlay and the service
/// with no prompt, and Open at login is the overlay's agent's. Used on AppKit's thread alone.
/// </summary>
internal sealed partial class MacHost : IWindowHost, IDisposable
{
    private readonly OverlayLink _overlay;
    private readonly ILogger _log;
    private readonly OpenAtLogin _openAtLogin = new();
    private readonly MacFixes _fixes;
    private readonly AboutUpdates _updates;
    private readonly List<NSObject> _heard = [];
    private WindowEnd? _windowEnd;

    private static string Text => NSPasteboardType.String.GetConstant()!.ToString();

    public MacHost(OverlayLink overlay, ILogger log, TimeProvider time)
    {
        (_overlay, _log, _fixes) = (overlay, log, new MacFixes(log, time, () => DesktopChanged?.Invoke()));
        _updates = new AboutUpdates(time, log);
        var center = NSNotificationCenter.DefaultCenter;
        _heard.Add(center.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ => DesktopChanged?.Invoke()));
        _heard.Add(center.AddObserver(NSApplication.DidBecomeActiveNotification, _ => _fixes.Refresh()));
        _heard.Add(NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(
            NSWorkspace.DisplayOptionsDidChangeNotification, _ => DesktopChanged?.Invoke()));
    }

    public NSWindow? Window { get; set; }

    /// <summary>Runs when the Mac's look or monitors changed, or the overlay started or ended.</summary>
    public Action? DesktopChanged { get; set; }

    public HostDesktop Desktop
    {
        get
        {
            var look = MacLook.Now();
            var accent = string.Create(CultureInfo.InvariantCulture, $"#{look.Accent.R:x2}{look.Accent.G:x2}{look.Accent.B:x2}");
            return new HostDesktop(HostOs.MacOS, accent, Contrast: look.HighContrast is not null, Bar: DesktopBar.MenuBar, Maximized: Window?.IsZoomed ?? false)
            {
                CliOnPath = _fixes.CliOnPath,
                Notices = _fixes.Notices,
            };
        }
    }

    // The sensors are the person's own agent, which they start themselves.
    public bool ForEveryone => false;

    public IReadOnlyList<Screen> Screens() => MacScreens.Read().Screens;

    public bool LightTaskbar() => MacLook.Now().LightMenuBar;

    public HighContrastColors? HighContrast() => MacLook.Now().HighContrast;

    public IOverlayPainter Painter() => new FitPainter(Picture.Srgb);

    // Apple silicon gives no base clock.
    public double? BaseClock() => null;

    public IReadOnlySet<int> AltGrKeys() => new HashSet<int>();

    public bool HotkeyHeld(string combination, HotkeysConfig? own) => false;

    // What the overlay told over the link last, which it tells as it connects and each time it takes the hotkeys again.
    public long? HotkeyStatus() => _overlay.HotkeyStatus();

    public bool OverlayRunning() => _overlay.Running;

    // Carbon gives a held hotkey's keys to the overlay alone, so a hotkey's row would never hear them.
    public void RestHotkeys(bool rest) => _overlay.Rest(rest);

    public void Editing(int? overlay, string? selected, string? pointed) => _windowEnd?.Editing(overlay, selected, pointed);

    public Task<bool> StartsAtSignIn() => _openAtLogin.OnAsync(CancellationToken.None);

    public Task StartAtSignIn(bool on) => _openAtLogin.SetAsync(on, CancellationToken.None);

    /// <summary>The window's end of its link with the overlay, which tells it what the page edits from now on.</summary>
    public void Listen(WindowEnd link) => _windowEnd = link;

    /// <summary>The overlay started or ended, which the page's status shows.</summary>
    public void OverlayChanged() => DesktopChanged?.Invoke();

    public void ExitThermi()
    {
        _overlay.Quit();
        Window?.PerformClose(null);
    }

    // The overlay's agent, which launchd starts in the person's session with no prompt.
    public async Task<bool> StartOverlay()
    {
        var (exit, said) = await Launchctl.RunAsync(["kickstart", $"{Launchctl.GuiDomain}/{LaunchAgents.OverlayLabel}"], CancellationToken.None);
        if (exit != 0)
        {
            OverlayNotStarted(_log, said.Trim());
        }

        return exit == 0;
    }

    // The Mac's own title bar moves, zooms and closes the window.
    public void Caption(CaptionAction action)
    {
        switch (action)
        {
            case CaptionAction.Move when NSApplication.SharedApplication.CurrentEvent is { } press:
                Window?.PerformWindowDrag(press);
                break;
            case CaptionAction.Move:
                break;
            case CaptionAction.TitleDoubleClick:
                TitleDoubleClicked();
                break;
            case CaptionAction.Minimize:
                Window?.PerformMiniaturize(null);
                break;
            case CaptionAction.Maximize:
                Window?.PerformZoom(null);
                break;
            case CaptionAction.Close:
                Window?.PerformClose(null);
                break;
            default:
                break;
        }
    }

    public void Open(string target, ILogger log) => OpenTarget(target, log);

    /// <summary>Opens a page or a file as the Mac's default app for it does, and logs one it would not.</summary>
    public static void OpenTarget(string target, ILogger log)
    {
        using var url = target.Contains("://", StringComparison.Ordinal) ? new NSUrl(target) : NSUrl.FromFilename(target);
        if (!NSWorkspace.SharedWorkspace.OpenUrl(url))
        {
            OpenRefused(log, target);
        }
    }

    public bool Copy(string text)
    {
        var board = NSPasteboard.GeneralPasteboard;
        board.ClearContents();
        return board.SetStringForType(text, Text);
    }

    public Task<string?> Paste() =>
        Task.FromResult<string?>(NSPasteboard.GeneralPasteboard.GetStringForType(Text));

    public Task<string?> SaveFile(string kind, string extension, string name)
    {
        var panel = NSSavePanel.SavePanel;
        panel.NameFieldStringValue = name + extension;
        return PickedAsync(panel, () => panel.Url?.Path);
    }

    public Task<string?> OpenFile(string kind, string extension)
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.CanChooseDirectories = false;
        panel.AllowsMultipleSelection = false;
        return PickedAsync(panel, () => panel.Urls.FirstOrDefault()?.Path);
    }

    // A Mac reads its sensors with no driver.
    public Task<DriverInstall> InstallDriver() => Task.FromResult(DriverInstall.NotInstalled);

    // The service's agent, which launchd starts again in the person's background session with no prompt. A stop with
    // launchctl bootout takes it out of launchd, where kickstart finds no service: its plist loads it again first.
    public async Task<bool> StartService()
    {
        var service = $"{Launchctl.UserDomain}/{LaunchAgents.ServiceLabel}";
        string[] load = ["bootstrap", Launchctl.UserDomain, LaunchAgents.PlistOf(LaunchAgents.ServiceLabel)];
        if (!await Launchctl.HoldsAsync(service, CancellationToken.None) && (await Launchctl.RunAsync(load, CancellationToken.None)).Exit != 0)
        {
            return false;
        }

        return (await Launchctl.RunAsync(["kickstart", service], CancellationToken.None)).Exit == 0;
    }

    public Task<bool> InstallExtension() => Task.FromResult(false);

    public Task<FixAnswer> Fix(HostFix fix) => _fixes.Take(fix);

    public UpdateLine Updates() => _updates.Line();

    public void CheckUpdates() => _updates.Ask();

    public UpdatesSwitch? AutoUpdates() => _updates.Switch();

    public Task<UpdatesChange> SetAutoUpdates(bool on) => _updates.SetAutoUpdates(on);

    public Task<UpdatesChange> SetUpdateChannel(bool beta) => _updates.SetChannel(beta);

    /// <summary>The window's way back after Restart to update closed it, run once its loop ended; null where none was asked.</summary>
    public Func<Task>? Reopen { get; private set; }

    public void RestartToUpdate(DesktopPickEventArgs at)
    {
        if (_updates.Restart(at) is { } reopen)
        {
            Reopen = reopen;
            Window?.PerformClose(null);
        }
    }

    // Beside thermi in the app, by its name where a client finds it on the PATH.
    public AgentsView Agents(ValueFormat format, TimeZoneInfo zone) => AgentActivity.View(
        AgentSetup.Command(
            Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, AgentSetup.Program),
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')),
        AgentActivity.Changes(AgentsLog.Lines(ThermiLog.AgentsPath)),
        format,
        zone);

    public IProcesses? Processes() => new MacProcesses { Files = ProgramFiles.Of, OpensMonitor = ActivityMonitor.Open };

    public void Dispose()
    {
        foreach (var heard in _heard)
        {
            heard.Dispose();
        }
    }

    // As Desktop & Dock's "Double-click a window's title bar to" says; zoom, unset, stands for Fill too, which AppKit offers no call of.
    private void TitleDoubleClicked()
    {
        switch (NSUserDefaults.StandardUserDefaults.StringForKey("AppleActionOnDoubleClick"))
        {
            case "Minimize":
                Window?.PerformMiniaturize(null);
                break;
            case "None":
                break;
            default:
                Window?.PerformZoom(null);
                break;
        }
    }

    private Task<string?> PickedAsync(NSSavePanel panel, Func<string?> picked)
    {
        var answered = new TaskCompletionSource<string?>();
        void Done(nint result)
        {
            answered.TrySetResult(result == (nint)(long)NSModalResponse.OK ? picked() : null);
        }

        if (Window is { } window)
        {
            panel.BeginSheet(window, Done);
        }
        else
        {
            panel.Begin(Done);
        }

        return answered.Task;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "launchd did not start the overlay's agent: {Said}")]
    private static partial void OverlayNotStarted(ILogger logger, string said);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Mac did not open {Target}")]
    private static partial void OpenRefused(ILogger logger, string target);
}
