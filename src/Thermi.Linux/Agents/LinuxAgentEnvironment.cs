using Microsoft.Extensions.Logging;
using Thermi.App.Finder;
using Thermi.App.Logging;
using Thermi.App.Ping;
using Thermi.App.Processes;
using Thermi.App.SettingsFile;
using Thermi.Cli.Agents;
using Thermi.Cli.Reports;
using Thermi.Core.Agents;
using Thermi.Core.Fans;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Privacy;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Updates.Choice;
using Thermi.Linux.Desktop;
using Thermi.Linux.Gnome;
using Thermi.Linux.Overlay;
using Thermi.Linux.Processes;
using Thermi.Linux.Sensors;
using Thermi.Linux.Updates;

namespace Thermi.Linux.Agents;

/// <summary>
/// What an agent's command reaches on Linux: the sensors and the fans from <c>thermi-sensors</c>' sockets, the service installed when
/// systemd has its socket unit, an overlay running when it owns its name on the session bus, the start at sign-in as its
/// user unit, the monitors as the running overlay measures them, the load of a <c>thermi cpu-load</c> at the scheduler's
/// idle priority, the kernel's answer for a file another process holds, a network logon as sshd or logind tell it,
/// which only reads, and what a report gathers through <see cref="LinuxReport"/>. It asks only
/// through Gio, never GTK, so it answers with the sensors' package alone and over SSH, where there is no display.
/// </summary>
internal sealed partial class LinuxAgentEnvironment(ILogger log, TimeProvider time) : IAgentEnvironment
{
    /// <summary>The GNOME Shell extension that shows the overlay on GNOME.</summary>
    public const string Extension = "thermi@claudiopi.github.io";

    /// <summary>Why <c>thermi-cli</c> paints no overlay on Linux, for the readings of now or a saved snapshot.</summary>
    public const string NoPainter = "thermi-cli paints no overlay on Linux; thermi preview <snapshot> <png> paints a saved snapshot's.";

    // flock's EWOULDBLOCK, which .NET gives as the error's code when another process holds the file.
    private const int WouldBlock = 11;

    private const string Logind = "org.freedesktop.login1";

    // GNOME Shell's state of an extension that is on and running.
    private const int Active = 1;

    // One answer serves a command's screens, why there are none and whether the overlay can show, and the MCP server's next.
    private static readonly TimeSpan Asked = TimeSpan.FromSeconds(1);

    private readonly UserUnit _unit = new(time);

    // One for every read and watch of a process, whose sequence numbers go on from one echo to the next.
    private readonly DatagramEcho _echo = new(time);
    private (long At, OverlayState? State)? _asked;

    public string SettingsPath => ConfigStore.DefaultPath;

    public ILogger Log => log;

    public IStartAtSignIn Startup => _unit;

    public string FinderRan => Path.Combine(UserFolders.Local, "thermi", "fan-finder-ran.txt");

    public ISensorFeed Sensors() => OverlayGame.Feed(time, log);

    public IEcho? Echo => _echo;

    public bool Installed() => SocketFeed.Installed();

    public bool PerUser() => false;

    public bool Overlay() => SessionBus.HasOwner(ShellLink.Name);

    /// <summary>The sensors' package alone has no overlay's unit for the session to start.</summary>
    public static bool InstalledSensorsOnly() => UserUnit.File is null;

    public bool SensorsOnly() => InstalledSensorsOnly();

    // Root writes into the user's folders would leave files the user cannot change, so as root it only reads.
    public bool Raised() => SocketFeed.OwnUserId() == 0;

    // sshd names its client in either variable, which an MCP client's own environment, a switch to root or env -u drop; logind tells
    // the session this process runs in by its cgroup, which none of them leave. A remote desktop's session, as xrdp's, is a
    // person at a screen, as Windows' Remote Desktop is, and may write. With no logind to ask, or no session, as a unit of
    // the user's manager, it is local: a policy, not a wall, as the same user may edit their own file anyway.
    public bool Remote() =>
        Environment.GetEnvironmentVariable("SSH_CONNECTION") is { Length: > 0 }
        || Environment.GetEnvironmentVariable("SSH_CLIENT") is { Length: > 0 }
        || RemoteTerminal();

    public bool RunsInstalled() => LinuxAbout.Installed;

    // The monitors as the overlay places the overlays on them, so an agent's place is the overlay's pixel on every desktop.
    public IReadOnlyList<Screen> Screens() => State()?.Screens ?? [];

    // The state the monitors were just read from: only an overlay that does not answer is asked whether it runs.
    public AgentProblem? WhyNoScreens() => State() is { } state
        ? state is { CanShow: false, Screens.Count: 0 } ? AgentProblem.OverlayCannotShow : null
        : Overlay() ? null : AgentProblem.OverlayNotRunning;

    public IReadOnlySet<int> AltGrKeys() => new HashSet<int>();

    public IProcesses Processes() => new LinuxProcesses();

    public Task<FanDoorAnswer?> FansAsync(FanMessage message, CancellationToken stop) => new FanSocket().AskAsync(message, time, stop);

    // chrt runs thermi-cli in its place, so ending the process it started ends the load; thermi-cli, which every package
    // installs, where thermi comes only with the overlay's.
    public void Load(CancellationToken stop) => CpuLoad.Start(
        "chrt",
        ["--idle", "0", Path.Combine(AppContext.BaseDirectory, Program.ConsoleDoor), .. CpuLoad.Arguments((int)FanFinder.MaxRun.TotalSeconds)],
        stop);

    public bool HeldElsewhere(IOException error) => error.HResult == WouldBlock;

    public Core.Bridge.HostOs Os => Core.Bridge.HostOs.Linux;

    // The running overlay says whether its surfaces show. With none, one that ran here and found none, as on Weston, or
    // found no gtk4-layer-shell to show them through, says why; GNOME shows it only through thermi's extension, on; whether
    // another desktop can, through layer-shell or X11, only the overlay's own surfaces find, so it says it can.
    public NoOverlayCause? OverlayCannotShow() => State() is { } state
        ? state.CanShow ? null : NotShown()
        : FoundSurfaces.Read() switch
        {
            SurfaceKind.NoLayerShell => NoOverlayCause.LayerShellMissing,
            SurfaceKind.None or SurfaceKind.NoDisplay => NoOverlayCause.Desktop,
            SurfaceKind.Shell or SurfaceKind.Layer or SurfaceKind.X11 or null => DesktopSession.IsGnome() && !ExtensionOn() ? NotShown() : null,
            _ => null,
        };

    public AboutFacts About() => LinuxAbout.Read();

    // A repository file that cannot be read now leaves the switch unsaid, rather than fail the whole status.
    public UpdatesSwitch? Updates()
    {
        try
        {
            return new SystemUpdates(log).Switch();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SwitchNotRead(log, ex);
            return null;
        }
    }

    public async Task<PersonalFacts> PersonalAsync(CancellationToken stop) => new()
    {
        Pc = Environment.MachineName,
        User = Environment.UserName,
        Folders = [Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)],
        WiFi = await LinuxReport.WiFiAsync(stop),
    };

    public Task<JournalRead?> JournalAsync(DateTimeOffset since, CancellationToken stop) => LinuxReport.JournalAsync(since, stop);

    public Task<KeptCores> CoresAsync(CancellationToken stop) => LinuxReport.CoresAsync(stop);

    public Task CopyCoreAsync(KeptCore core, Stream to, long most, CancellationToken stop) => LinuxReport.CopyCoreAsync(core, to, most, stop);

    // Its painter needs Cairo and Pango, which only the overlay's package brings, where thermi-cli comes with the sensors'
    // alone too; thermi preview paints a saved snapshot's picture where the overlay is installed.
    public OverlayPng Paint(ThermiConfig settings, int overlay, Snapshot snapshot, float scale) => throw new InvalidOperationException(NoPainter);

    public (int Width, int Height) Measure(ThermiConfig settings, int overlay, Snapshot snapshot, float scale) =>
        throw new InvalidOperationException(NoPainter);

    /// <summary>
    /// Whether thermi's extension is one a package put in place after the person signed in, which the running Shell knows
    /// nothing of: it reads it at the next sign-in, which shows the overlays where
    /// <see cref="ShellSettings.NextSignInShows"/> says so.
    /// </summary>
    public static bool ExtensionUnread() => ExtensionInfo() is { } info && info.NChildren() == 0 && ShellLink.OnDisk();

    private static NoOverlayCause NotShown() => ShellSettings.NextSignInShows(ExtensionUnread()) ? NoOverlayCause.SignInAgain : NoOverlayCause.Desktop;

    private static bool ExtensionOn() => ExtensionInfo() is { } info && SessionBus.Lookup(info, "state")?.GetDouble() is { } shown && (int)shown == Active;

    // What the Shell knows of thermi's extension, empty for one it never read; null where no Shell answers.
    private static GLib.Variant? ExtensionInfo() =>
        SessionBus.Call("org.gnome.Shell", "/org/gnome/Shell", "org.gnome.Shell.Extensions", "GetExtensionInfo", Extension)?.GetChildValue(0);

    // logind's own session of the caller, session/self, remote and of no graphical kind.
    private static bool RemoteTerminal() =>
        SessionBus.CallSystem(Logind, "/org/freedesktop/login1/session/self", "org.freedesktop.DBus.Properties", "GetAll", $"{Logind}.Session")
            is { } answer
        && answer.GetChildValue(0) is var session
        && SessionBus.Lookup(session, "Remote")?.GetBoolean() == true
        && SessionBus.Lookup(session, "Type")?.GetString(out _) is not ("x11" or "wayland");

    private OverlayState? State()
    {
        if (_asked is not { } asked || time.GetElapsedTime(asked.At) > Asked)
        {
            _asked = asked = (time.GetTimestamp(), OverlayState.Ask());
        }

        return asked.State;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read thermi's repository file for status's updates switch")]
    private static partial void SwitchNotRead(ILogger logger, Exception error);
}
