using Microsoft.Extensions.Logging;
using System.Security.Principal;
using Microsoft.Win32;
using Thermi.App.Finder;
using Thermi.App.Logging;
using Thermi.App.Ping;
using Thermi.App.Processes;
using Thermi.App.SettingsFile;
using Thermi.Cli.Agents;
using Thermi.Cli.Reports;
using Thermi.Core.Fans;
using Thermi.Core.Frames;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Privacy;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;
using Thermi.Windows.Commands;
using Thermi.Windows.Install;
using Thermi.Windows.Overlay;
using Thermi.Windows.Processes;
using Thermi.Windows.Ui;
using Thermi.Windows.Updates;
using Thermi.Windows.Win32;
using Thermi.Windows.Win32.Games;
using Windows.Win32.Foundation;

namespace Thermi.Windows.Agents;

/// <summary>
/// What an agent's command reaches on Windows, each part of which a test may replace: the sensors read from the pipe as the
/// overlay reads them, the service's registration and the installer's key, the overlay's mutex, UAC's raised token, the
/// Run key, a network logon's token, the monitors and taskbars, the apps running with a window, the keyboard layouts'
/// AltGr keys, a <c>thermi cpu-load</c> of its own, the overlay's painter, as <c>thermi preview</c> paints with it, the processes, and
/// the service's fans door.
/// </summary>
internal sealed record AgentEnvironment(string SettingsPath, Func<ISensorFeed> Sensors, StartWithWindows Startup, ILogger Log) : IAgentEnvironment
{
    // The services' key, which every user may read; the service's own key there is its registration.
    private const string Services = @"SYSTEM\CurrentControlSet\Services\";

    public const string SensorsOnlyValue = "SensorsOnly";

    /// <summary>The system's ping, which a read sends while the settings it reads hold a ping item.</summary>
    public IEcho? Echo { get; init; } = new IcmpEcho();

    public Func<bool> Installed { get; init; } = () => Exists(Services + StartSensors.Service);

    /// <summary>Whether this is a per-user install with no service, whose own host the sensors are read from.</summary>
    public Func<bool> PerUser { get; init; } = () => SensorPipes.UserPipe is not null && !Exists(Services + StartSensors.Service);

    /// <summary>Whether an overlay runs in this session: its single-instance mutex is there, which is looked at, never taken.</summary>
    public Func<bool> Overlay { get; init; } = () => NamedMutex.Exists(HostEnvironment.OverlayMutexName);

    public Func<bool> SensorsOnly { get; init; } = InstalledSensorsOnly;

    /// <summary>Whether this process runs the installed version, so a newer settings file is a rollback to it.</summary>
    public Func<bool> RunsInstalled { get; init; } = ThermiPaths.RunsInstalled;

    /// <summary>Whether this process runs with a token UAC raised, as from an elevated terminal, which only reads.</summary>
    public Func<bool> Raised { get; init; } = Elevation.Raised;

    public Func<UpdatesSwitch?> Updates { get; init; } = () => UpdatesSwitch.OnWindows(UpdatesHere.Policy());

    /// <summary>Whether this process runs in a network logon, as SSH's, WinRM's and PsExec's, which only reads.</summary>
    public Func<bool> Remote { get; init; } = NetworkLogon;

    public Func<IReadOnlyList<Screen>> Screens { get; init; } = Desktop.Screens;

    public Func<IReadOnlySet<int>> AltGrKeys { get; init; } = HotkeyRegistry.AltGrKeys;

    /// <summary>The apps running with a window, named in <see cref="Of"/> by one <see cref="KnownGames"/>, which reads Game Bar once a minute.</summary>
    public Func<IReadOnlyList<AppName>> RunningApps { get; init; } = () => [];

    public Func<IProcesses> Processes { get; init; } = () => new WindowsProcesses();

    /// <summary>The service's fans door, asked over a connection of its own; none answers where none is given.</summary>
    public Func<FanMessage, CancellationToken, Task<FanDoorAnswer?>> Fans { get; init; } = (_, _) => Task.FromResult<FanDoorAnswer?>(null);

    // The window's load: a thermi cpu-load of its own, at idle priority, so the PC stays as it was for the person using it.
    public Action<CancellationToken> Load { get; init; } =
        stop => CpuLoad.Start(ThermiPaths.Own, CpuLoad.Arguments((int)FanFinder.MaxRun.TotalSeconds), stop);

    public Func<ThermiConfig, int, Snapshot, float, OverlayPng> Paint { get; init; } = Preview.Png;

    public Func<ThermiConfig, int, Snapshot, float, (int Width, int Height)> Measure { get; init; } = Preview.Measure;

    public string FinderRan { get; init; } = Path.Combine(UserFolders.Local, "thermi", "fan-finder-ran.txt");

    IStartAtSignIn IAgentEnvironment.Startup => Startup;

    public static AgentEnvironment Of(ILoggerFactory logs, TimeProvider time)
    {
        var games = new KnownGames(time);
        return new(
            ConfigStore.DefaultPath,
            () => new SystemFeed(
                new SensorClient(time, logs.CreateLogger<SensorClient>(), new SensorPipes(time, logs.CreateLogger<SensorPipes>(), starts: false)), time),
            StartWithWindows.Of(ThermiPaths.Launcher),
            logs.CreateLogger("Thermi.Agents"))
        {
            RunningApps = () => Win32.Games.RunningApps.List(games),
            Fans = (message, stop) => new FanPipe().AskAsync(message, time, stop),
        };
    }

    Task<FanDoorAnswer?> IAgentEnvironment.FansAsync(FanMessage message, CancellationToken stop) => Fans(message, stop);

    ISensorFeed IAgentEnvironment.Sensors() => Sensors();

    bool IAgentEnvironment.Installed() => Installed();

    bool IAgentEnvironment.PerUser() => PerUser();

    bool IAgentEnvironment.Overlay() => Overlay();

    bool IAgentEnvironment.SensorsOnly() => SensorsOnly();

    bool IAgentEnvironment.Raised() => Raised();

    bool IAgentEnvironment.Remote() => Remote();

    bool IAgentEnvironment.RunsInstalled() => RunsInstalled();

    UpdatesSwitch? IAgentEnvironment.Updates() => Updates();

    IReadOnlyList<Screen> IAgentEnvironment.Screens() => Screens();

    IReadOnlySet<int> IAgentEnvironment.AltGrKeys() => AltGrKeys();

    IReadOnlyList<AppName> IAgentEnvironment.RunningApps() => RunningApps();

    IProcesses IAgentEnvironment.Processes() => Processes();

    void IAgentEnvironment.Load(CancellationToken stop) => Load(stop);

    OverlayPng IAgentEnvironment.Paint(ThermiConfig settings, int overlay, Snapshot snapshot, float scale) => Paint(settings, overlay, snapshot, scale);

    (int Width, int Height) IAgentEnvironment.Measure(ThermiConfig settings, int overlay, Snapshot snapshot, float scale) =>
        Measure(settings, overlay, snapshot, scale);

    PcLogFolder? IAgentEnvironment.PcLogs =>
        WindowsReport.PcLogs(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), PerUser());

    IReadOnlyList<string> IAgentEnvironment.AsideDumps =>
        WindowsReport.AsideDumps(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

    string? IAgentEnvironment.UserSid => WindowsIdentity.GetCurrent().User?.Value;

    Task<PersonalFacts> IAgentEnvironment.PersonalAsync(CancellationToken stop) => Task.FromResult(WindowsReport.Personal());

    IReadOnlyList<string>? IAgentEnvironment.Events(DateTimeOffset since) => WindowsReport.Events(since);

    // Only a share or a lock another process holds: any other failure is no run under way elsewhere.
    bool IAgentEnvironment.HeldElsewhere(IOException error) =>
        (WIN32_ERROR)(error.HResult & 0xFFFF) is WIN32_ERROR.ERROR_SHARING_VIOLATION or WIN32_ERROR.ERROR_LOCK_VIOLATION;

    /// <summary>Whether the installer put the sensors and thermi-cli alone, leaving the overlay out.</summary>
    public static bool InstalledSensorsOnly()
    {
        using var key = Registry.LocalMachine.OpenSubKey(UpdatePolicy.InstallKey);
        return key?.GetValue(SensorsOnlyValue) is 1;
    }

    // Windows puts NETWORK in every token a network logon makes, and INTERACTIVE in none of them.
    private static bool NetworkLogon()
    {
        using var self = WindowsIdentity.GetCurrent();
        return self.Groups?.Contains(new SecurityIdentifier(WellKnownSidType.NetworkSid, null)) == true;
    }

    private static bool Exists(string key)
    {
        using var found = Registry.LocalMachine.OpenSubKey(key);
        return found is not null;
    }
}
