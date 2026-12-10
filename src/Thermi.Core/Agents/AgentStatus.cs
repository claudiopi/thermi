using Thermi.Core.Bridge;
using Thermi.Core.Frames;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Core.Updates.Choice;

namespace Thermi.Core.Agents;

/// <summary>What stops an agent's answers, each said to the agent with its cause and what a person does about it.</summary>
public enum AgentProblem
{
    ServiceMissing,

    ServiceStopped,

    /// <summary>The service runs and sent nothing for a while.</summary>
    ServiceStale,

    PipeTaken,

    /// <summary>A CPU temperature, power or clock of exactly zero.</summary>
    DriverMissing,

    SettingsBroken,

    /// <summary>A per-user install whose own host serves the sensors only while thermi runs, and none runs.</summary>
    NotRunning,

    /// <summary>A host whose games' frames thermi does not read, as macOS, or Linux's where they cannot be read: FPS and frame time read missing.</summary>
    FramesNotRead,

    /// <summary>A desktop where no overlay can show, as GNOME without thermi's extension.</summary>
    OverlayCannotShow,

    /// <summary>No overlay runs to tell the monitors, which on Linux and macOS only the overlay measures, as <c>monitors</c> says.</summary>
    OverlayNotRunning,

    /// <summary>
    /// A sensor pipe answered but refused this logon, as the service's refuses a scheduled task's or a service's; on a per-user
    /// install, the pipe can be the user's own host.
    /// </summary>
    ServiceRefused,
}

/// <summary>Why no overlay can show on a desktop, which the person fixes in different ways.</summary>
public enum NoOverlayCause
{
    /// <summary>The desktop offers nothing thermi shows an overlay on, as GNOME without thermi's extension.</summary>
    Desktop,

    /// <summary>On Linux, gtk4-layer-shell is not installed, which thermi shows its overlays through off GNOME on Wayland.</summary>
    LayerShellMissing,

    /// <summary>
    /// On GNOME, thermi's extension is in place, as a package put it after the person signed in, and the running Shell reads
    /// it only at the next sign-in.
    /// </summary>
    SignInAgain,
}

/// <summary>Each problem's cause and fix, as an agent reads them; the contract answers them in English.</summary>
[Translated]
public enum AgentText
{
    ServiceMissingCause,
    ServiceMissingFix,
    ServiceStoppedCause,
    ServiceStoppedFix,
    ServiceStaleCause,
    ServiceStaleFix,
    PipeTakenCause,
    PipeTakenFix,
    DriverMissingCause,
    DriverMissingFix,
    SettingsBrokenCause,
    SettingsBrokenFix,
    ServiceStoppedFixSensorsOnly,
    DriverMissingFixSensorsOnly,
    SettingsBrokenFixSensorsOnly,
    NotRunningCause,
    NotRunningFix,
    FramesNotReadCause,
    FramesNotReadFix,
    OverlayCannotShowCause,
    OverlayCannotShowFix,
    ServiceStoppedFixLinux,
    ServiceStaleFixLinux,
    PipeTakenCauseLinux,
    PipeTakenFixLinux,
    DriverMissingFixLinux,
    SettingsBrokenFixLinuxSensorsOnly,
    DriverMissingCauseLinux,
    OverlayNotRunningCause,
    OverlayNotRunningFix,
    OverlayCannotShowCauseLayerShell,
    OverlayCannotShowFixLayerShell,
    OverlayCannotShowCauseSignIn,
    OverlayCannotShowFixSignIn,
    ServiceMissingFixMac,
    ServiceStoppedCauseMac,
    ServiceStoppedFixMac,
    ServiceStaleFixMac,
    PipeTakenFixMac,
    FramesNotReadCauseMac,
    OverlayNotRunningCauseMac,
    OverlayNotRunningFixMac,
    ServiceRefusedCause,
    ServiceRefusedFix,
    FramesNotReadFixLinux,
    FramesNameHeldCause,
    FramesNameHeldFix,
    FramesOldKernelCause,
    FramesOldKernelFix,
    FramesNoLayerCause,
    FramesNoLayerFix,
    FramesConsoleCause,
    FramesConsoleFix,
    FramesSignInCause,
    FramesSignInFix,
}

/// <summary>Whether thermi's updates come by themselves, as the person's switch, or on Windows an administrator's policy, says.</summary>
public enum AutoUpdatesWord
{
    On,
    Off,
}

/// <summary>The update channel General's switch and its channel's row follow, as status says it.</summary>
public enum ChannelWord
{
    Stable,
    Beta,
}

/// <summary>A problem, with why it happens and what a person does about it; nothing an agent may do itself.</summary>
public sealed record ProblemAnswer(AgentProblem Code, string Cause, string Fix);

/// <summary>Whether the service runs and sends fresh readings, an overlay runs, and what stops the answers.</summary>
public sealed record StatusAnswer(ServiceState Service, bool Overlay, bool SensorsOnly, IReadOnlyList<ProblemAnswer> Problems)
{
    public int Schema { get; init; } = AgentSchema.Current;

    /// <summary>The settings file's problem, or null when it can be used.</summary>
    public ConfigProblemKind? Settings { get; init; }

    /// <summary>thermi's version, as About says it, or null where the answer does not say it.</summary>
    public string? Version { get; init; }

    /// <summary>
    /// The channel of where updates come from, stable or beta, as About says it beside <see cref="Updates"/>: on Linux the
    /// system's repository, or the AUR's stable; null where About says nothing, as on Windows and macOS. Unlike
    /// <see cref="UpdateChannel"/>, it is said where nothing of thermi's can be turned too.
    /// </summary>
    public string? Channel { get; init; }

    /// <summary>
    /// Where updates come from, as About says it: <c>thermi</c>, its own updater, or <c>system</c>, the system's package
    /// manager; null where the answer does not say it.
    /// </summary>
    public string? Updates { get; init; }

    /// <summary>Whether updates come by themselves, null where nothing of thermi's updates can be turned; agents only read it.</summary>
    public AutoUpdatesWord? AutoUpdates { get; init; }

    /// <summary>
    /// The channel General's switch follows on every OS, its channel's row as the window reads it, from the policy or the
    /// OS's own record, and stable where the switch holds only the notice of a new version; null where
    /// <see cref="AutoUpdates"/> is. <see cref="Channel"/> is About's, which only Linux says.
    /// </summary>
    public ChannelWord? UpdateChannel { get; init; }
}

/// <summary>What the service, the pipe, the readings and the settings say, as the status decides it.</summary>
public sealed record AgentFacts(ServiceState Service, bool Installed, bool Taken, Snapshot? Latest, ConfigProblem? Settings)
{
    public bool Overlay { get; init; }

    public bool SensorsOnly { get; init; }

    /// <summary>Whether a sensor pipe answered but refused this logon, which tells a pipe that is there from a service that stopped.</summary>
    public bool PipeDenied { get; init; }

    /// <summary>Whether this is a per-user install, which has no service: the user's own host serves while thermi runs.</summary>
    public bool PerUser { get; init; }

    public HostOs Os { get; init; }

    /// <summary>Why no overlay can show on this desktop; null where one can, as on every Windows desktop.</summary>
    public NoOverlayCause? OverlayCannotShow { get; init; }

    /// <summary>What About says of the version, the channel and where updates come from, which status says too.</summary>
    public AboutFacts About { get; init; } = AboutFacts.None;

    /// <summary>General's updates switch as the host reads it, null where the host does not say it.</summary>
    public UpdatesSwitch? Updates { get; init; }
}

/// <summary>
/// thermi's version, the update channel it follows, and where its updates come from, <c>thermi</c> or <c>system</c>; each
/// null where the host does not say it.
/// </summary>
public sealed record AboutFacts(string? Version, string? Channel, string? Updates)
{
    public static AboutFacts None { get; } = new(null, null, null);
}

public static class AgentStatus
{
    public static StatusAnswer Of(AgentFacts facts)
    {
        var problems = new List<AgentProblem>();
        problems.AddRange(facts switch
        {
            { Installed: false, PerUser: false } => [AgentProblem.ServiceMissing],
            { Taken: true } => [AgentProblem.PipeTaken],
            { PipeDenied: true } => [AgentProblem.ServiceRefused],
            { Service: ServiceState.Stopped, PerUser: true } => [AgentProblem.NotRunning],
            { Service: ServiceState.Stopped } => [AgentProblem.ServiceStopped],
            { Service: ServiceState.Stale } => [AgentProblem.ServiceStale],
            _ => [],
        });
        if (facts.Latest is { } latest && HostDesktop.DriverMissing(facts.Os, latest))
        {
            problems.Add(AgentProblem.DriverMissing);
        }

        if (facts.Settings is { Kind: not ConfigProblemKind.Missing })
        {
            problems.Add(AgentProblem.SettingsBroken);
        }

        // With no snapshot, the service's own problem is the one to say.
        var (framesRead, framesBlock) = facts.Latest is { } snapshot ? GameSensors.FramesOf(snapshot) : (true, null);
        if (facts.Os == HostOs.MacOS || (facts.Os == HostOs.Linux && !framesRead))
        {
            problems.Add(AgentProblem.FramesNotRead);
        }

        if (facts.OverlayCannotShow is not null)
        {
            problems.Add(AgentProblem.OverlayCannotShow);
        }

        var said = problems.Select(problem => Said(problem, facts.SensorsOnly, facts.Os, facts.OverlayCannotShow, framesBlock));
        var (auto, channel) = Updates(facts.Updates);
        return new StatusAnswer(facts.Service, facts.Overlay, facts.SensorsOnly, [.. said])
        {
            Settings = facts.Settings is { Kind: not ConfigProblemKind.Missing } problem ? problem.Kind : null,
            Version = facts.About.Version,
            Channel = facts.About.Channel,
            Updates = facts.About.Updates,
            AutoUpdates = auto,
            UpdateChannel = channel,
        };
    }

    // The channel's row, or stable where the window shows none, as where the switch holds only the notice of a new version,
    // which asks GitHub's latest release, a stable one, whatever channel a state or install value left behind.
    private static (AutoUpdatesWord?, ChannelWord?) Updates(UpdatesSwitch? shown) => shown is { Turns: true }
        ? (shown.On ? AutoUpdatesWord.On : AutoUpdatesWord.Off, shown.Channel?.Beta == true ? ChannelWord.Beta : ChannelWord.Stable)
        : (null, null);

    /// <summary>The problem that keeps the service's readings from a read, or null when they are fresh.</summary>
    public static ProblemAnswer? Unread(AgentFacts facts) =>
        Of(facts).Problems.FirstOrDefault(problem => problem.Code is AgentProblem.ServiceMissing or AgentProblem.PipeTaken or AgentProblem.NotRunning
            or AgentProblem.ServiceStopped or AgentProblem.ServiceStale or AgentProblem.ServiceRefused);

    /// <summary>
    /// A problem's cause and fix; with the sensors alone installed, a fix sends the person to no menu or window, on Linux to
    /// systemd and the package rather than to Windows, and on macOS to launchd, Login Items and thermi's app; an overlay that
    /// cannot show, to what <paramref name="noOverlay"/> lacks; frames that cannot be read, to what <paramref name="frames"/> says.
    /// </summary>
    public static ProblemAnswer Said(
        AgentProblem problem, bool sensorsOnly = false, HostOs os = HostOs.Windows, NoOverlayCause? noOverlay = null, FrameBlock? frames = null)
    {
        var own = os switch
        {
            HostOs.Linux => OnLinux(problem, sensorsOnly, noOverlay, frames),
            HostOs.MacOS => OnMac(problem),
            HostOs.Windows => null,
            _ => throw new ArgumentOutOfRangeException(nameof(os), os, "Unknown OS."),
        };
        var (cause, fix) = own ?? problem switch
        {
            AgentProblem.ServiceMissing => (AgentText.ServiceMissingCause, AgentText.ServiceMissingFix),
            AgentProblem.ServiceStopped when sensorsOnly => (AgentText.ServiceStoppedCause, AgentText.ServiceStoppedFixSensorsOnly),
            AgentProblem.DriverMissing when sensorsOnly => (AgentText.DriverMissingCause, AgentText.DriverMissingFixSensorsOnly),
            AgentProblem.SettingsBroken when sensorsOnly => (AgentText.SettingsBrokenCause, AgentText.SettingsBrokenFixSensorsOnly),
            AgentProblem.ServiceStopped => (AgentText.ServiceStoppedCause, AgentText.ServiceStoppedFix),
            AgentProblem.ServiceStale => (AgentText.ServiceStaleCause, AgentText.ServiceStaleFix),
            AgentProblem.PipeTaken => (AgentText.PipeTakenCause, AgentText.PipeTakenFix),
            AgentProblem.DriverMissing => (AgentText.DriverMissingCause, AgentText.DriverMissingFix),
            AgentProblem.SettingsBroken => (AgentText.SettingsBrokenCause, AgentText.SettingsBrokenFix),
            AgentProblem.NotRunning => (AgentText.NotRunningCause, AgentText.NotRunningFix),
            AgentProblem.FramesNotRead => (AgentText.FramesNotReadCause, AgentText.FramesNotReadFix),
            AgentProblem.OverlayCannotShow => (AgentText.OverlayCannotShowCause, AgentText.OverlayCannotShowFix),
            AgentProblem.OverlayNotRunning => (AgentText.OverlayNotRunningCause, AgentText.OverlayNotRunningFix),
            AgentProblem.ServiceRefused => (AgentText.ServiceRefusedCause, AgentText.ServiceRefusedFix),
            _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "Unknown problem."),
        };
        return new ProblemAnswer(problem, Texts.English.Of(cause), Texts.English.Of(fix));
    }

    // Why Linux's service says it reads no frames; one that says nothing is of an earlier version, or its socket failed.
    private static readonly Dictionary<FrameBlock, (AgentText Cause, AgentText Fix)> LinuxFrames = new()
    {
        [FrameBlock.NameHeld] = (AgentText.FramesNameHeldCause, AgentText.FramesNameHeldFix),
        [FrameBlock.OldKernel] = (AgentText.FramesOldKernelCause, AgentText.FramesOldKernelFix),
        [FrameBlock.NoLayer] = (AgentText.FramesNoLayerCause, AgentText.FramesNoLayerFix),
        [FrameBlock.Console] = (AgentText.FramesConsoleCause, AgentText.FramesConsoleFix),
        [FrameBlock.SignInAgain] = (AgentText.FramesSignInCause, AgentText.FramesSignInFix),
    };

    private static (AgentText Cause, AgentText Fix)? OnLinux(
        AgentProblem problem, bool sensorsOnly, NoOverlayCause? noOverlay, FrameBlock? frames) => problem switch
        {
            AgentProblem.FramesNotRead => frames is { } block && LinuxFrames.TryGetValue(block, out var said)
                ? said
                : (AgentText.FramesNotReadCause, AgentText.FramesNotReadFixLinux),
            AgentProblem.OverlayCannotShow when noOverlay == NoOverlayCause.LayerShellMissing =>
                (AgentText.OverlayCannotShowCauseLayerShell, AgentText.OverlayCannotShowFixLayerShell),
            AgentProblem.OverlayCannotShow when noOverlay == NoOverlayCause.SignInAgain =>
                (AgentText.OverlayCannotShowCauseSignIn, AgentText.OverlayCannotShowFixSignIn),
            AgentProblem.ServiceStopped => (AgentText.ServiceStoppedCause, AgentText.ServiceStoppedFixLinux),
            AgentProblem.ServiceStale => (AgentText.ServiceStaleCause, AgentText.ServiceStaleFixLinux),
            AgentProblem.PipeTaken => (AgentText.PipeTakenCauseLinux, AgentText.PipeTakenFixLinux),
            AgentProblem.DriverMissing => (AgentText.DriverMissingCauseLinux, AgentText.DriverMissingFixLinux),
            AgentProblem.SettingsBroken when sensorsOnly => (AgentText.SettingsBrokenCause, AgentText.SettingsBrokenFixLinuxSensorsOnly),
            // Said as on Windows: they name nothing of Windows', or never happen on Linux, as a per-user install's.
            AgentProblem.ServiceMissing or AgentProblem.SettingsBroken or AgentProblem.NotRunning
                or AgentProblem.OverlayCannotShow or AgentProblem.OverlayNotRunning or AgentProblem.ServiceRefused => null,
            _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "Unknown problem."),
        };

    // A socket launchd holds answers even while the service it starts fails, so one that does not answer is one launchd
    // no longer holds: Login Items keeps thermi's agents out of it, or someone took the service's out.
    private static (AgentText Cause, AgentText Fix)? OnMac(AgentProblem problem) => problem switch
    {
        AgentProblem.ServiceMissing => (AgentText.ServiceMissingCause, AgentText.ServiceMissingFixMac),
        AgentProblem.ServiceStopped => (AgentText.ServiceStoppedCauseMac, AgentText.ServiceStoppedFixMac),
        AgentProblem.ServiceStale => (AgentText.ServiceStaleCause, AgentText.ServiceStaleFixMac),
        AgentProblem.PipeTaken => (AgentText.PipeTakenCauseLinux, AgentText.PipeTakenFixMac),
        AgentProblem.FramesNotRead => (AgentText.FramesNotReadCauseMac, AgentText.FramesNotReadFix),
        AgentProblem.OverlayNotRunning => (AgentText.OverlayNotRunningCauseMac, AgentText.OverlayNotRunningFixMac),
        // Said as on Windows: they name nothing of Windows', or never happen on a Mac, which has no driver, no install for
        // one person apart from a service, and no desktop that cannot show the overlay.
        AgentProblem.DriverMissing or AgentProblem.SettingsBroken or AgentProblem.NotRunning or AgentProblem.OverlayCannotShow
            or AgentProblem.ServiceRefused => null,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "Unknown problem."),
    };
}
