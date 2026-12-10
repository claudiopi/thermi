using Microsoft.Extensions.Logging;
using Thermi.App.Finder;
using Thermi.App.Logging;
using Thermi.App.Processes;
using Thermi.App.Releases;
using Thermi.App.SettingsFile;
using Thermi.Cli.Agents;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Updates.Choice;
using Thermi.MacOS.Cli.Native;
using Thermi.MacOS.Cli.Processes;
using Thermi.MacOS.Cli.Sensors;
using Thermi.Sensors.MacOS.Updates;

namespace Thermi.MacOS.Cli.Agents;

/// <summary>
/// What an agent's command reaches on a Mac: the sensors from the person's service's socket, the service installed when its
/// agent's plist is in the person's LaunchAgents, Open at login as the overlay's agent and launchd say it, the load of a
/// <c>thermi-cli cpu-load</c>, and a login over SSH, which only reads. Only the running overlay tells the monitors it places
/// its overlays on, in what it writes for agents (<see cref="OverlayState"/>); with none running, the monitors are none,
/// with why. A Mac reads no game's frames. It loads no AppKit, so it answers over SSH, where no one signed in graphically.
/// </summary>
internal sealed class MacAgentEnvironment(ILogger log, TimeProvider time) : IAgentEnvironment
{
    /// <summary>Why <c>thermi-cli</c> paints no overlay on a Mac, for the readings of now or a saved snapshot.</summary>
    public const string NoPainter = "thermi-cli paints no overlay on a Mac; thermi preview <snapshot> <png> paints a saved snapshot's.";

    // EWOULDBLOCK, which .NET gives as the error's code when another process holds the file.
    private const int WouldBlock = 35;

    public string SettingsPath => ConfigStore.DefaultPath;

    public ILogger Log => log;

    public IStartAtSignIn Startup { get; } = new OpenAtLogin();

    public string FinderRan => Path.Combine(UserFolders.Local, "thermi", "fan-finder-ran.txt");

    public ISensorFeed Sensors() => new MacSocketFeed(time, log);

    public bool Installed() => File.Exists(LaunchAgents.PlistOf(LaunchAgents.ServiceLabel));

    public bool PerUser() => false;

    public bool Overlay() => OverlayState.Read() is not null;

    public bool SensorsOnly() => false;

    // Root writes into the person's folders would leave files the person cannot change, so as root it only reads.
    public bool Raised() => User.Id == 0;

    // sshd names its client in either variable, which an MCP client's own environment, a switch to root or env -u drop; the
    // Security framework's session of the login, which sshd marks remote, none of them leave. Screen Sharing's is the person's
    // own session at the screen, as Windows' Remote Desktop is, and may write: a policy, not a wall, as the same user may
    // edit their own file anyway.
    public bool Remote() =>
        Environment.GetEnvironmentVariable("SSH_CONNECTION") is { Length: > 0 }
        || Environment.GetEnvironmentVariable("SSH_CLIENT") is { Length: > 0 }
        || Login.Remote();

    public bool RunsInstalled() => false;

    public IReadOnlyList<Screen> Screens() => OverlayState.Read() ?? [];

    public AgentProblem? WhyNoScreens() => Overlay() ? null : AgentProblem.OverlayNotRunning;

    public IReadOnlySet<int> AltGrKeys() => new HashSet<int>();

    // The person's own processes alone, as a Mac tells them without root; no icon, title or Activity Monitor, which only AppKit gives.
    public IProcesses Processes() => new MacProcesses();

    public void Load(CancellationToken stop) =>
        CpuLoad.Start(Path.Combine(AppContext.BaseDirectory, "thermi-cli"), CpuLoad.Arguments((int)FanFinder.MaxRun.TotalSeconds), stop);

    public bool HeldElsewhere(IOException error) => error.HResult == WouldBlock;

    public HostOs Os => HostOs.MacOS;

    // thermi-cli runs from the app's Contents/MacOS, so the app the service updates is two folders up.
    public UpdatesSwitch? Updates() => MacUpdateBuild.Of(typeof(MacAgentEnvironment).Assembly).Switch(
        UpdateStateFile.OfPerson.ReadOrNone(),
        ReleaseAsk.Tells,
        AppOwner.MayReplace(Path.GetDirectoryName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)))!));

    // Its painter is CoreGraphics', which only thermi.app loads, where thermi-cli loads no AppKit so it answers over SSH.
    public OverlayPng Paint(ThermiConfig settings, int overlay, Snapshot snapshot, float scale) => throw new InvalidOperationException(NoPainter);

    public (int Width, int Height) Measure(ThermiConfig settings, int overlay, Snapshot snapshot, float scale) =>
        throw new InvalidOperationException(NoPainter);
}
