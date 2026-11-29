using Microsoft.Extensions.Logging;
using Thermi.App.Finder;
using Thermi.App.Logging;
using Thermi.App.SettingsFile;
using Thermi.Cli.Agents;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.MacOS.Cli.Native;
using Thermi.MacOS.Cli.Sensors;

namespace Thermi.MacOS.Cli.Agents;

/// <summary>
/// What an agent's command reaches on a Mac: the sensors from the person's service's socket, the service installed when its
/// agent's plist is in the person's LaunchAgents, Open at login as the overlay's agent and launchd say it, and the load
/// of a <c>thermi-cli cpu-load</c>. Only the running overlay tells the monitors it places its overlays on, in what it
/// writes for agents (<see cref="OverlayState"/>); with none running, the monitors are none, with why. A Mac reads no game's frames. It
/// loads no AppKit, so it answers over SSH, where no one signed in graphically.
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

    public bool RunsInstalled() => false;

    public IReadOnlyList<Screen> Screens() => OverlayState.Read() ?? [];

    public AgentProblem? WhyNoScreens() => Overlay() ? null : AgentProblem.OverlayNotRunning;

    public IReadOnlySet<int> AltGrKeys() => new HashSet<int>();

    public void Load(CancellationToken stop) =>
        CpuLoad.Start(Path.Combine(AppContext.BaseDirectory, "thermi-cli"), CpuLoad.Arguments((int)FanFinder.MaxRun.TotalSeconds), stop);

    public bool HeldElsewhere(IOException error) => error.HResult == WouldBlock;

    public HostOs Os => HostOs.MacOS;

    // Its painter is CoreGraphics', which only thermi.app loads, where thermi-cli loads no AppKit so it answers over SSH.
    public OverlayPng Paint(ThermiConfig settings, int overlay, Snapshot snapshot, float scale) => throw new InvalidOperationException(NoPainter);

    public (int Width, int Height) Measure(ThermiConfig settings, int overlay, Snapshot snapshot, float scale) =>
        throw new InvalidOperationException(NoPainter);

    // Only the person loads the overlay's agent again, in Login Items or with thermi register, and thermi-cli installs no
    // agent where thermi was never registered: each refuses with why, and an off is kept.
    private sealed class OpenAtLogin : IStartAtSignIn
    {
        public async Task<bool> OnAsync(CancellationToken cancel) => LaunchAgents.OpensAtLogin() && !await LaunchAgents.UnloadedAsync(cancel);

        public async Task SetAsync(bool on, CancellationToken cancel)
        {
            if (!LaunchAgents.Registered)
            {
                if (on)
                {
                    throw new IOException("thermi is not registered for this person: ask them to open thermi once, which registers it.");
                }

                return;
            }

            if (on && await LaunchAgents.UnloadedAsync(cancel))
            {
                throw new IOException(
                    "launchd holds no agent of thermi's overlay in the session signed in at the screen: thermi is off under Allow in the "
                    + "Background in System Settings, General, Login Items & Extensions, or its agent was not loaded since it was registered. "
                    + "Ask the person to allow thermi there, or to run /Applications/thermi.app/Contents/MacOS/thermi register in a Terminal "
                    + "on the Mac's screen.");
            }

            LaunchAgents.SetOpenAtLogin(on);
        }
    }
}
