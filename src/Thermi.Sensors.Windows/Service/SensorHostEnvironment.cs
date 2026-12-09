using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;
using Thermi.Core.Sensors;
using Thermi.Core.Pipe;
using Thermi.Sensors.Windows.Frames;
using Thermi.Sensors.Windows.Children;
using Thermi.Sensors.Windows.Cpu;
using Thermi.Sensors.Windows.Gpus;
using Thermi.Sensors.Windows.Install;
using Thermi.Sensors.Windows.Reading;
using Thermi.Sensors.Windows.Updates;
using Thermi.Trust;

namespace Thermi.Sensors.Windows.Service;

/// <summary>What the sensors read now: LibreHardwareMonitor's, or in tests a recording's.</summary>
internal interface ISensorSource : IDisposable
{
    Task<Snapshot> ReadAsync(CancellationToken stop);
}

/// <summary>
/// A source whose library holds the board's chips, which the fans set
/// (docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md).
/// </summary>
internal interface IBoardSource
{
    /// <summary>
    /// The board's device, opened alone where nothing is open yet, or its group opened again; null on a PC whose board the
    /// library does not read. The caller holds the board's bus, as the library finds its chips only if it takes the bus
    /// within 100 ms, on the same thread.
    /// </summary>
    IHardware? Board(bool again);

    /// <summary>Keeps the library from being closed in this process, as its close would restore a crashed run's duties.</summary>
    void LeaveOpen();
}

/// <summary>
/// What <c>thermi-sensors</c> reaches outside its own code, which tests replace with their own: the sensors, opened only
/// once the arguments make sense, told where to say what a device's read leaves out and a device that updates slowly or fails, how long to wait for each
/// device and whether to read every device, as a dump does, the clock, the terminal it answers in, the event log its
/// services write to, the folders they keep their logs and dumps in, the pipe it serves, the traces of presents, and the
/// children a host starts and what each of them reads.
/// </summary>
internal sealed record SensorHostEnvironment(
    Func<Action<string>, Action<string, TimeSpan, Exception?>, TimeSpan, bool, ISensorSource> Open,
    TimeProvider Time,
    TextWriter Out,
    TextWriter Error,
    ILogger Events)
{
    public static SensorHostEnvironment Default { get; } = new(
        (say, slow, patience, all) => new LhmSensorSource(TimeProvider.System, say, slow, patience, all),
        TimeProvider.System,
        Console.Out,
        Console.Error,
        new EventLogger(SensorService.Name))
    {
        Machine = new(MachineFolders.Root, FolderAccess.Admins, new WindowsSetup()),
        Trace = () => new PresentTrace(TimeProvider.System),
        Recording = () => new PresentTrace(TimeProvider.System, PresentTrace.RecordingName),
        SessionEnds = User.SessionEnd.Watch,
        Gpus = ChildCommand.Gpus,
        Cpu = ChildCommand.Cpu,
        OpenGpus = () => ChildReads.Gpus(TimeProvider.System, LhmGpus.OfThisPc(TimeProvider.System), SnapshotBroadcast.End),
        OpenCpu = () => ChildReads.Cpu(TimeProvider.System, new LhmCpu(), ChildRun.EndNow),
    };

    /// <summary>
    /// The GPUs' processes a host reads its GPUs through (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md);
    /// without them, a host reads no GPU.
    /// </summary>
    public ChildCommand? Gpus { get; init; }

    /// <summary>
    /// The CPU's processes a host reads its CPU through (docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md); without
    /// them, a host reads no CPU.
    /// </summary>
    public ChildCommand? Cpu { get; init; }

    /// <summary>What <c>--gpus</c> reads: the library's GPUs, or in tests a recording's; without it, <c>--gpus</c> exits with 2.</summary>
    public Func<IChildSource>? OpenGpus { get; init; }

    /// <summary>What <c>--cpu</c> reads: the library's CPU, or in tests a recording's; without it, <c>--cpu</c> exits with 2.</summary>
    public Func<IChildSource>? OpenCpu { get; init; }

    /// <summary>What tells the service of the presents games make, for their FPS; without it, the service serves no frames.</summary>
    public Func<IPresentTrace>? Trace { get; init; }

    /// <summary>What tells <c>--frames</c> of them, in a session of its own; without it, <see cref="Trace"/>.</summary>
    public Func<IPresentTrace>? Recording { get; init; }

    public string PipeName { get; init; } = SnapshotJson.PipeName;

    /// <summary><c>%ProgramData%\thermi</c> and what sets it up; a test's own folder and fakes.</summary>
    public required MachineSetup Machine { get; init; }

    /// <summary>Whether this process runs as an administrator or SYSTEM, which alone may set up <see cref="Machine"/>.</summary>
    public bool Raised { get; init; } = Environment.IsPrivilegedProcess;

    /// <summary>
    /// Tells the user's host the session ends, through a hidden window, and where to say the window could not be made; none
    /// in tests, which show no window.
    /// </summary>
    public Func<Action, Action<string>, IDisposable>? SessionEnds { get; init; }

    /// <summary>
    /// Where the user's host logs, and its watchdog beside it, never the Application log, whose source a standard user
    /// cannot register (docs/adr/0016-admin-on-demand.md).
    /// </summary>
    public string UserLog { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "thermi", "thermi-sensors.log");
}

/// <summary>Windows' Application log's source of the sensor service, which the installer registers and removes here.</summary>
internal static class ApplicationLog
{
    /// <summary>Registers <paramref name="source"/> in the log, or removes it: only an administrator or SYSTEM may.</summary>
    public static void Register(string source, bool registered)
    {
        if (registered && !EventLog.SourceExists(source))
        {
            EventLog.CreateEventSource(source, "Application");
        }
        else if (!registered && EventLog.SourceExists(source))
        {
            EventLog.DeleteEventSource(source);
        }
    }
}

/// <summary>The folder the processes that run for the PC log in, how its folders are checked and made, and what keeps the dumps.</summary>
internal sealed record MachineSetup(string Root, FolderAccess Access, ISystemSetup System);
