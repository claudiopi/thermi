using System.CommandLine;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Ping;
using Thermi.App.Processes;
using Thermi.App.SettingsFile;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Cli.Reports;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Fans;
using Thermi.Core.Frames;
using Thermi.Core.Pipe;
using Thermi.Core.Placement;
using Thermi.Core.Processes;
using Thermi.Core.Privacy;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Updates.Choice;
using Thermi.Tests.Fans;

namespace Thermi.Tests.Agents;

/// <summary>A command's end: its exit code, what it printed on stdout, and on stderr.</summary>
internal sealed record AgentEnd(int Exit, string Out, string Error)
{
    public JsonObject Json => JsonNode.Parse(Out)!.AsObject();
}

/// <summary>
/// <c>thermi-cli</c> run in the test's process as a host runs it, on a settings file of the test's own, a recorded service,
/// one monitor, no overlay and a start at sign-in of its own, on the folder's fake clock.
/// </summary>
internal sealed class AgentRig : IDisposable
{
    public SettingsFolder Folder { get; } = new();

    public Func<ISensorFeed> Sensors { get; set; } = () => new RecordedFeed([TestRecordings.Read(TestRecordings.Admin)]);

    public bool Overlay { get; set; }

    public bool SensorsOnly { get; set; }

    public bool Installed { get; set; } = true;

    public bool PerUser { get; set; }

    public bool Raised { get; set; }

    // An administrator whose rights need no raising, as UAC turned off or SYSTEM, whom only the processes' reader tells.
    public bool Administrator { get; set; }

    public bool Remote { get; set; }

    public HostOs Os { get; set; }

    /// <summary>Why no overlay can show on the desktop, as the host says; null where one can.</summary>
    public NoOverlayCause? OverlayCannotShow { get; set; }

    /// <summary>Why the monitors read none, as the host says.</summary>
    public AgentProblem? WhyNoScreens { get; set; }

    /// <summary>General's updates switch as the host reads it; none, as a host that does not say it, when null.</summary>
    public UpdatesSwitch? Updates { get; set; }

    /// <summary>The system's ping as a read sees it; none, as on a host that sends no echo, when null.</summary>
    public IEcho? Echo { get; set; }

    /// <summary>Whether the host fails to paint a picture.</summary>
    public bool Unpaintable { get; set; }

    /// <summary>The pixels the host's picture has past those that grow with the scale.</summary>
    public int Margin { get; set; }

    /// <summary>Where the commands log, the folder's own list when null.</summary>
    public ILogger? Log { get; set; }

    public IReadOnlyList<Screen> Screens { get; set; } =
        [new Screen("DISPLAY1", Primary: true, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1032), Scale: 1)];

    /// <summary>When each run of the fan finder's load started and ended, on the folder's clock.</summary>
    public List<(long Started, long? Ended)> Loads { get; } = [];

    /// <summary>The folder a command's relative paths start from, the person's logs and the PC's, each of the test's own.</summary>
    public string Here => Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Folder.File)!, "here")).FullName;

    public string UserLogs => Path.Combine(Path.GetDirectoryName(Folder.File)!, "logs");

    /// <summary>The person's history, which no command makes.</summary>
    public string HistoryFolder => Path.Combine(Path.GetDirectoryName(Folder.File)!, "history");

    /// <summary>The PC's log folder, none as on Linux when null.</summary>
    public string? PcLogs { get; set; }

    /// <summary>Why the PC's log folder is not read, as one another user could change.</summary>
    public string? PcLogsUnread { get; set; }

    /// <summary>The folders the service's dumps were in before they were set aside.</summary>
    public IReadOnlyList<string> AsideDumps { get; set; } = [];

    /// <summary>The account's SID, a made-up one.</summary>
    public string UserSid { get; set; } = "S-1-5-21-1000000001-2000000002-3000000003-1001";

    /// <summary>What names the PC and its person, none of the test's PC's own.</summary>
    public PersonalFacts Personal { get; set; } = PersonalFacts.None;

    /// <summary>Each event the event log holds, as its XML, or null for an OS with none.</summary>
    public IReadOnlyList<string>? Events { get; set; }

    /// <summary>Whether the event log refuses this logon, as it refuses a network logon over SSH.</summary>
    public bool EventsRefused { get; set; }

    public JournalRead? Journal { get; set; }

    public KeptCores Cores { get; set; } = KeptCores.None;

    /// <summary>The size of the core coredumpctl hands over of each process, and the processes it handed over.</summary>
    public Func<long, long> CoreBytes { get; set; } = _ => 0;

    public List<long> CoresSaved { get; } = [];

    /// <summary>The processes whose core coredumpctl will not hand over, as one whose file went as it was asked.</summary>
    public IReadOnlyCollection<long> CoresRefused { get; set; } = [];

    /// <summary>The processes the OS lists with a window, each named by its program, as many as it shows.</summary>
    public IReadOnlyList<AppName> RunningApps { get; set; } = [];

    /// <summary>The processes the OS lists for a command: a recording's first listing, then its second, less those an end ended.</summary>
    public RecordedProcesses Listed { get; set; } = TestFiles.Processes(HostOs.Windows);

    /// <summary>The processes ends ended, by id, in the order they were ended.</summary>
    public List<int> Ended { get; } = [];

    /// <summary>The id of the process that runs the command, none of the recording's when 0.</summary>
    public int ProcessId { get; set; }

    /// <summary>Every fan as the service's fans door answers it, after any message; no door answers when null.</summary>
    public FanView? Fans { get; set; }

    /// <summary>How many messages the fans door answers first as the board still opens, with no fan.</summary>
    public int Opening { get; set; }

    /// <summary>Each message the fans door took, in order.</summary>
    public List<FanMessage> FanMessages { get; } = [];

    /// <summary>Whether the door judges the caller a network logon by its own token, as the service does.</summary>
    public bool DoorReadsOnly { get; set; }

    /// <summary>Whether whoever runs the command gives it no stdin, which reads as closed at once.</summary>
    public bool StdinClosed { get; set; }

    /// <summary>How many lines whoever reads stdout takes before closing it; null reads them all.</summary>
    public int? StdoutLines { get; set; }

    public IAgentEnvironment Environment => new RigEnvironment(this);

    public StartAtSignIn Startup { get; } = new();

    /// <summary>Parses the arguments as a host does, and runs the agent's command they make, stepping the clock until it ends.</summary>
    public async Task<AgentEnd> RunAsync(params string[] args)
    {
        if (AgentCommandLine.Parse(new RootCommand(), [], args, _ => [], _ => null, out var errors) is not AgentRequest request)
        {
            return new AgentEnd(2, "", string.Join('\n', errors));
        }

        await using Stream input = StdinClosed ? new MemoryStream() : new HeldStdin();
        using var closing = StdoutLines is { } lines ? new ClosingStdout(lines) : null;
        await using var memory = new MemoryStream();
        using var handle = closing?.Handle;
        await using var output = handle is null ? memory : AgentRun.Output(request, handle);
        var reading = closing is null ? null : Task.Run(closing.ReadLines);
        await using var error = new StringWriter();
        var run = AgentRun.RunAsync(request, Environment, new AgentConsole(input, output, error), NullLoggerFactory.Instance, Folder.Clock);
        await Folder.StepWhileAsync(run);
        closing?.Ended();
        var written = reading is null ? Encoding.UTF8.GetString(memory.ToArray()) : await reading;
        return new AgentEnd(await run, written, error.ToString());
    }

    private void Loaded(CancellationToken stop)
    {
        lock (Loads)
        {
            var at = Loads.Count;
            Loads.Add((Folder.Clock.GetTimestamp(), null));
            stop.Register(() =>
            {
                lock (Loads)
                {
                    Loads[at] = (Loads[at].Started, Folder.Clock.GetTimestamp());
                }
            });
        }
    }

    /// <summary>
    /// The rig's picture of an overlay: in place of pixels, which each OS's painter makes, what it was asked to paint, and
    /// a size that grows with the overlay's own and the scale, plus <paramref name="margin"/> pixels that do not, as text
    /// does not shrink quite in step with the scale.
    /// </summary>
    public static OverlayPng Painted(ThermiConfig settings, int overlay, Snapshot snapshot, float scale, int margin = 0)
    {
        var size = settings.Overlays[overlay].Size * scale;
        var asked = string.Create(CultureInfo.InvariantCulture, $"overlay {overlay} of {settings.Overlays.Count}, {snapshot.Sensors.Count} sensors, {size}");
        return new OverlayPng(Encoding.UTF8.GetBytes(asked), (int)Math.Round(100 * size) + margin, (int)Math.Round(20 * size) + margin);
    }

    public void Dispose() => Folder.Dispose();

    private FanView? Answered()
    {
        if (Opening <= 0 || Fans is null)
        {
            return Fans;
        }

        Opening--;
        return Fans with { Fans = [], Opening = true };
    }

    /// <summary>The start at sign-in as the OS would hold it, here a switch of the rig's own.</summary>
    internal sealed class StartAtSignIn : IStartAtSignIn
    {
        public bool On { get; private set; }

        /// <summary>Whether the OS refuses every change, as systemctl --user does with no user manager to reach.</summary>
        public bool Refuses { get; set; }

        public Task<bool> OnAsync(CancellationToken cancel) => Task.FromResult(On);

        public Task SetAsync(bool on, CancellationToken cancel)
        {
            On = Refuses ? throw new IOException("systemctl --user enable thermi.service ended with 1.") : on;
            return Task.CompletedTask;
        }
    }

    // What the rig says, read at each call, so a test changes it between commands.
    private sealed class RigEnvironment(AgentRig rig) : IAgentEnvironment
    {
        public string SettingsPath => rig.Folder.File;

        public ILogger Log => rig.Log ?? rig.Folder.Log;

        public IStartAtSignIn Startup => rig.Startup;

        public string FinderRan => Path.Combine(Path.GetDirectoryName(rig.Folder.File)!, "fan-finder-ran.txt");

        public ISensorFeed Sensors() => rig.Sensors();

        public IEcho? Echo => rig.Echo;

        public bool Installed() => rig.Installed;

        public bool PerUser() => rig.PerUser;

        public bool Overlay() => rig.Overlay;

        public bool SensorsOnly() => rig.SensorsOnly;

        public bool Raised() => rig.Raised;

        public bool Remote() => rig.Remote;

        public HostOs Os => rig.Os;

        public NoOverlayCause? OverlayCannotShow() => rig.OverlayCannotShow;

        public bool RunsInstalled() => true;

        public IReadOnlyList<Screen> Screens() => rig.Screens;

        public AgentProblem? WhyNoScreens() => rig.WhyNoScreens;

        public UpdatesSwitch? Updates() => rig.Updates;

        public IReadOnlyList<AppName> RunningApps() => rig.RunningApps;

        public IProcesses Processes() => new RecordedList(rig.Listed, rig.Ended, rig.Administrator);

        public int ProcessId => rig.ProcessId;

        public Task<FanDoorAnswer?> FansAsync(FanMessage message, CancellationToken stop) =>
            RigDoor.AskAsync(rig.Answered(), rig.DoorReadsOnly, rig.FanMessages, rig.Folder.Clock, message, stop);

        public IReadOnlySet<int> AltGrKeys() => new HashSet<int>();

        public void Load(CancellationToken stop) => rig.Loaded(stop);

        // As GDI+ fails when it runs out of memory for a picture.
        public OverlayPng Paint(ThermiConfig settings, int overlay, Snapshot snapshot, float scale) =>
            rig.Unpaintable ? throw new InvalidOperationException("Out of memory.") : Painted(settings, overlay, snapshot, scale, rig.Margin);

        public (int Width, int Height) Measure(ThermiConfig settings, int overlay, Snapshot snapshot, float scale)
        {
            var painted = Painted(settings, overlay, snapshot, scale, rig.Margin);
            return (painted.Width, painted.Height);
        }

        public bool HeldElsewhere(IOException error) => ProcessLock.HeldElsewhere(error);

        public string Here => rig.Here;

        public string UserLogs => rig.UserLogs;

        public string HistoryFolder => rig.HistoryFolder;

        public PcLogFolder? PcLogs => rig.PcLogs is { } folder ? new PcLogFolder(folder, rig.PcLogsUnread) : null;

        public IReadOnlyList<string> AsideDumps => rig.AsideDumps;

        public string? UserSid => rig.UserSid;

        public Task<PersonalFacts> PersonalAsync(CancellationToken stop) => Task.FromResult(rig.Personal);

        // EventLogReader's own exception for a log this logon may not read.
        public IReadOnlyList<string>? Events(DateTimeOffset since) =>
            rig.EventsRefused ? throw new UnauthorizedAccessException("Attempted to perform an unauthorized operation.") : rig.Events;

        public Task<JournalRead?> JournalAsync(DateTimeOffset since, CancellationToken stop) => Task.FromResult(rig.Journal);

        public Task<KeptCores> CoresAsync(CancellationToken stop) => Task.FromResult(rig.Cores);

        // A core is the process's memory, which compresses no better than random bytes do; past its first 16 MB, a large one
        // is the zeros a sparse file holds, which cost no time to write. coredumpctl's is cut where the caller stops reading.
        public async Task CopyCoreAsync(KeptCore core, Stream to, long most, CancellationToken stop)
        {
            var pid = core.Pid!.Value;
            if (rig.CoresRefused.Contains(pid))
            {
                throw new IOException($"coredumpctl dump {pid} ended with 1.");
            }

            rig.CoresSaved.Add(pid);
            var bytes = Math.Min(rig.CoreBytes(pid), most);
            to.SetLength(bytes);
            await to.WriteAsync(RandomNumberGenerator.GetBytes((int)Math.Min(bytes, 16 * 1024 * 1024)), stop);
        }
    }
}
