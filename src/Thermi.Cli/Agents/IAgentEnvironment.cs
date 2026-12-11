using Microsoft.Extensions.Logging;
using Thermi.App.Archive;
using Thermi.App.Logging;
using Thermi.App.Ping;
using Thermi.App.Processes;
using Thermi.Cli.Reports;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Core.Frames;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Privacy;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Updates.Choice;

namespace Thermi.Cli.Agents;

/// <summary>
/// What an agent's command reaches outside thermi's own logic, which each OS's host answers and tests replace: the
/// settings file, the sensors, read with a new connection for each read, whether the service is installed or this is a
/// per-user install, whether an overlay runs, whether this install is the sensors alone, the start at sign-in, the
/// monitors, the apps running with a window, the keys AltGr types with, the fan finder's load and the file that says when it last ran, the painter,
/// the service's fans door, the processes <c>top</c> lists and <c>end</c> ends, and what a report gathers of the OS's: the log folders,
/// the event log or the journal, the core dumps and the PC's names.
/// </summary>
internal interface IAgentEnvironment
{
    string SettingsPath { get; }

    ILogger Log { get; }

    IStartAtSignIn Startup { get; }

    string FinderRan { get; }

    ISensorFeed Sensors();

    /// <summary>The system's ping, which a read sends while the settings it reads hold a ping item; null where the host sends none.</summary>
    IEcho? Echo => null;

    bool Installed();

    /// <summary>Whether this is a per-user install with no service, whose own host the sensors are read from.</summary>
    bool PerUser();

    /// <summary>
    /// Asks the sensor service's fans door, its pipe or its socket, <paramref name="message"/> over a connection of its own,
    /// trusted only where the service made it; null where none of the service's answers, as one stopped, a per-user install's
    /// host or a Mac's, whose service sets no fan.
    /// </summary>
    Task<FanDoorAnswer?> FansAsync(FanMessage message, CancellationToken stop) => Task.FromResult<FanDoorAnswer?>(null);

    /// <summary>Whether an overlay runs in this session.</summary>
    bool Overlay();

    bool SensorsOnly();

    /// <summary>Whether this process runs with raised rights, as from an elevated terminal, which only reads.</summary>
    bool Raised();

    /// <summary>Whether this process runs in a logon made from elsewhere, as over SSH or WinRM, which only reads.</summary>
    bool Remote() => false;

    /// <summary>Whether this process runs the installed version, so a newer settings file is a rollback to it.</summary>
    bool RunsInstalled();

    IReadOnlyList<Screen> Screens();

    /// <summary>Why <see cref="Screens"/> holds none, where only a running overlay measures them; null where it holds them, as Windows always does.</summary>
    AgentProblem? WhyNoScreens() => null;

    IReadOnlySet<int> AltGrKeys();

    /// <summary>Loads every core until <paramref name="stop"/>, in a process of its own, for the fan finder.</summary>
    void Load(CancellationToken stop);

    /// <summary>Whether a file failed to open because another process holds it, as each OS says so in its own error.</summary>
    bool HeldElsewhere(IOException error);

    /// <summary>The OS this runs on, which says whether the frames of the game in front are read and which fixes a person reads.</summary>
    HostOs Os => HostOs.Windows;

    /// <summary>Why this desktop can show no overlay at all, or null where it can, as every Windows desktop.</summary>
    NoOverlayCause? OverlayCannotShow() => null;

    /// <summary>What About says of the version, the channel and the updates, which status says too where the host gives it.</summary>
    AboutFacts About() => AboutFacts.None;

    /// <summary>
    /// General's updates switch, read as the settings window reads it, which status answers and no command sets; null where
    /// the host does not say it.
    /// </summary>
    UpdatesSwitch? Updates() => null;

    /// <summary>The processes running with a window, each named by its program and whether the OS knows it as a game; none where it cannot list them.</summary>
    IReadOnlyList<AppName> RunningApps() => [];

    /// <summary>
    /// Every process, as the person's own program lists and ends them (<c>docs/adr/0039-processes-are-measured-and-ended-as-the-person.md</c>).
    /// </summary>
    IProcesses Processes();

    /// <summary>This process's id, which an end never reaches, nor any process it descends from, as the agent that runs it.</summary>
    int ProcessId => Environment.ProcessId;

    /// <summary>
    /// Overlay <paramref name="overlay"/> of <paramref name="settings"/>, counted from 0, painted as it draws
    /// <paramref name="snapshot"/>, at its size times <paramref name="scale"/>, with the OS's own painter, laid on the
    /// taskbar's color of the theme now, or high contrast's; an <see cref="InvalidOperationException"/> says why the host
    /// could not paint it, or paints none.
    /// </summary>
    OverlayPng Paint(ThermiConfig settings, int overlay, Snapshot snapshot, float scale);

    /// <summary>The size <see cref="Paint"/> would paint at, in pixels, without painting.</summary>
    (int Width, int Height) Measure(ThermiConfig settings, int overlay, Snapshot snapshot, float scale);

    /// <summary>The folder a relative path starts from.</summary>
    string Here => Environment.CurrentDirectory;

    /// <summary>The folder of the person's own logs, thermi's, the window's, the agents' and a per-user host's.</summary>
    string UserLogs => ThermiLog.Folder;

    /// <summary>The folder of the person's history, which <c>history</c> only reads, where their overlay records it.</summary>
    string HistoryFolder => ArchiveFolder.Default;

    /// <summary>Whether this PC reads frames at all, which a Mac does not, so it keeps no game's session.</summary>
    bool ReadsFrames => Os != HostOs.MacOS;

    /// <summary>
    /// The folder of the logs the processes that run for the PC write, and why they are not to be trusted where they are not;
    /// or null where the OS's own log keeps them, or a per-user install's process writes the person's own.
    /// </summary>
    PcLogFolder? PcLogs => null;

    /// <summary>The folders the service's dumps were in before they were set aside, which the copy of the dumps never reads.</summary>
    IReadOnlyList<string> AsideDumps => [];

    /// <summary>The SID of the Windows account thermi-cli runs as, which an administrator's copy of the dumps lets read them.</summary>
    string? UserSid => null;

    /// <summary>What names this PC and its person that no pattern finds, which a report replaces.</summary>
    Task<PersonalFacts> PersonalAsync(CancellationToken stop) => Task.FromResult(new PersonalFacts
    {
        Pc = Environment.MachineName,
        User = Environment.UserName,
        Folders = [Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)],
    });

    /// <summary>
    /// Since <paramref name="since"/>, each event of thermi's source in the event log, and of Windows' crash events, as its
    /// XML, for <see cref="EventLines"/> to pick thermi's from; null where the OS has no event log. An
    /// <see cref="IOException"/> or an <see cref="UnauthorizedAccessException"/> says why it could not be read.
    /// </summary>
    IReadOnlyList<string>? Events(DateTimeOffset since) => null;

    /// <summary>The journal's entries of thermi's units since <paramref name="since"/>, or null where the OS keeps none.</summary>
    Task<JournalRead?> JournalAsync(DateTimeOffset since, CancellationToken stop) => Task.FromResult<JournalRead?>(null);

    /// <summary>Where the system keeps its processes' core dumps, which a report takes the user's own of with <c>--dumps</c>.</summary>
    Task<KeptCores> CoresAsync(CancellationToken stop) => Task.FromResult(KeptCores.None);

    /// <summary>
    /// Writes <paramref name="core"/>, which <c>coredumpctl</c> keeps, to <paramref name="to"/> as it is handed over: that of
    /// its process, executable and time, never another's a reused process id names; and stops at <paramref name="most"/>
    /// bytes, so a core of gigabytes is never written whole. An <see cref="IOException"/> says why it could not be.
    /// </summary>
    Task CopyCoreAsync(KeptCore core, Stream to, long most, CancellationToken stop) =>
        throw new NotSupportedException("This OS keeps no core dumps for coredumpctl.");
}

/// <summary>A picture as a PNG file holds it, <see cref="Width"/> by <see cref="Height"/> pixels.</summary>
internal sealed record OverlayPng(byte[] Png, int Width, int Height);
