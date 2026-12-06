using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Thermi.App.Processes;
using Thermi.Core.Bridge;
using Thermi.Core.Processes;
using Thermi.MacOS.Cli.Native;

namespace Thermi.MacOS.Cli.Processes;

/// <summary>
/// A Mac's processes as libproc tells them, which .NET reads one process at a time with more calls: each one's parent,
/// start, CPU time and resident memory in one call, and its program's path in another. A Mac tells this of the person's own
/// processes alone, without root, so others' are left out (<c>docs/adr/0039-processes-are-measured-and-ended-as-the-person.md</c>).
/// An end checks the start right before it, as a Mac gives no handle that holds a process.
/// </summary>
internal sealed partial class MacProcesses : IProcesses
{
    private const string Library = "/usr/lib/libSystem.B.dylib";

    // proc_pidinfo's flavors: PROC_PIDTASKALLINFO, a proc_bsdinfo and a proc_taskinfo; and PROC_PIDTBSDINFO, the first alone,
    // which a Mac tells of any process, and of one ended that its parent has not reaped.
    private const int TaskAllInfo = 2;
    private const int BsdInfo = 3;
    private const int BsdSize = 136;
    private const int TaskAllSize = BsdSize + 96;

    // proc_bsdinfo's fields, and proc_taskinfo's after it.
    private const int StatusAt = 4;
    private const int ParentAt = 16;
    private const int RealUserAt = 28;
    private const int SavedUserAt = 36;
    private const int CommandAt = 48;
    private const int CommandLength = 16;
    private const int NameAt = 64;
    private const int NameLength = 32;
    private const int StartSecondsAt = 120;
    private const int StartMicrosecondsAt = 128;
    private const int ResidentAt = BsdSize + 8;
    private const int UserTimeAt = BsdSize + 16;
    private const int SystemTimeAt = BsdSize + 24;

    // pbi_status of a process that ended and waits for its parent to reap it.
    private const uint Zombie = 5;

    // PROC_PIDPATHINFO_MAXSIZE; errno's ESRCH, and SIGKILL.
    private const int LongestPath = 4096;
    private const int NoSuchProcess = 3;
    private const int Kill = 9;

    // libproc counts CPU time in Mach's ticks, which on Apple silicon are not nanoseconds.
    private static readonly (uint Numerator, uint Denominator) Timebase = ReadTimebase();

    public HostOs Os => HostOs.MacOS;

    public SystemMonitor? Monitor => OpensMonitor is null ? null : SystemMonitor.ActivityMonitor;

    public void OpenMonitor() => OpensMonitor?.Invoke();

    public bool Raised { get; } = User.Id == 0;

    /// <summary>The icon and title of a process's program, which only AppKit reads; none where it is not set.</summary>
    public Func<ListedProcess, ProgramFile?> Files { get; init; } = _ => null;

    /// <summary>Opens Activity Monitor, which only AppKit does; none where it is not set.</summary>
    public Action? OpensMonitor { get; init; }

    public ProcessListing List()
    {
        var me = User.Id;
        var processes = new List<ListedProcess>(1024);
        var info = new byte[TaskAllSize];
        var path = new byte[LongestPath];
        foreach (var id in Ids())
        {
            if (id != 0 && PidInfo(id, TaskAllInfo, 0, info, TaskAllSize) == TaskAllSize)
            {
                processes.Add(Listed(id, info, PathOf(id, path), me));
            }
        }

        return new ProcessListing(processes, Environment.ProcessorCount);
    }

    public EndOutcome End(ListedProcess process)
    {
        var info = new byte[BsdSize];
        if (PidInfo(process.Id, BsdInfo, 0, info, BsdSize) != BsdSize)
        {
            return Marshal.GetLastPInvokeError() == NoSuchProcess ? EndOutcome.Gone : EndOutcome.Refused;
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(StatusAt)) == Zombie)
        {
            return EndOutcome.Gone;
        }

        if (StartOf(info) != process.Started)
        {
            return EndOutcome.Replaced;
        }

        return Signal(process.Id, Kill) == 0 ? EndOutcome.Ended
            : Marshal.GetLastPInvokeError() == NoSuchProcess ? EndOutcome.Gone
            : EndOutcome.Refused;
    }

    public ProgramFile? FileOf(ListedProcess process) => Files(process);

    // Every process's id, in a buffer with room for those that start while it is read.
    private static int[] Ids()
    {
        var ids = new int[Math.Max(ListAllPids(null, 0), 0) + 64];
        var count = ListAllPids(ids, ids.Length * sizeof(int));
        return count <= 0 ? [] : ids[..Math.Min(count, ids.Length)];
    }

    private static ListedProcess Listed(int id, byte[] info, string? path, uint me)
    {
        var fields = info.AsSpan();
        var user = BinaryPrimitives.ReadUInt32LittleEndian(fields[RealUserAt..]);
        var saved = BinaryPrimitives.ReadUInt32LittleEndian(fields[SavedUserAt..]);
        var ticks = BinaryPrimitives.ReadUInt64LittleEndian(fields[UserTimeAt..]) + BinaryPrimitives.ReadUInt64LittleEndian(fields[SystemTimeAt..]);
        var cpu = TimeSpan.FromTicks((long)(ticks * Timebase.Numerator / Timebase.Denominator / 100));
        var memory = (long)BinaryPrimitives.ReadUInt64LittleEndian(fields[ResidentAt..]);
        var name = path is not null ? Path.GetFileName(path)
            : Text(fields.Slice(NameAt, NameLength)) is { Length: > 0 } named ? named
            : Text(fields.Slice(CommandAt, CommandLength));
        var right = user == me || saved == me ? EndRight.Yours : EndRight.NotYours;
        return new ListedProcess(id, (int)BinaryPrimitives.ReadUInt32LittleEndian(fields[ParentAt..]), StartOf(info), name, path, cpu, memory, right);
    }

    // The start in UTC ticks, from the seconds and microseconds since 1970 the kernel keeps.
    private static long StartOf(byte[] info)
    {
        var seconds = (long)BinaryPrimitives.ReadUInt64LittleEndian(info.AsSpan(StartSecondsAt));
        var microseconds = (long)BinaryPrimitives.ReadUInt64LittleEndian(info.AsSpan(StartMicrosecondsAt));
        return seconds == 0 ? 0 : DateTime.UnixEpoch.Ticks + (seconds * TimeSpan.TicksPerSecond) + (microseconds * TimeSpan.TicksPerMicrosecond);
    }

    private static string? PathOf(int id, byte[] buffer)
    {
        var length = ProcessPath(id, buffer, buffer.Length);
        return length > 0 ? Encoding.UTF8.GetString(buffer, 0, length) : null;
    }

    private static string Text(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? field : field[..end]);
    }

    private static (uint, uint) ReadTimebase()
    {
        var timebase = new uint[2];
        return MachTimebase(timebase) == 0 && timebase[1] != 0 ? (timebase[0], timebase[1]) : (1, 1);
    }

    [LibraryImport(Library, EntryPoint = "proc_listallpids")]
    private static partial int ListAllPids([Out] int[]? buffer, int size);

    [LibraryImport(Library, EntryPoint = "proc_pidinfo", SetLastError = true)]
    private static partial int PidInfo(int id, int flavor, ulong argument, [Out] byte[] buffer, int size);

    [LibraryImport(Library, EntryPoint = "proc_pidpath")]
    private static partial int ProcessPath(int id, [Out] byte[] buffer, int size);

    [LibraryImport(Library, EntryPoint = "kill", SetLastError = true)]
    private static partial int Signal(int id, int signal);

    [LibraryImport(Library, EntryPoint = "mach_timebase_info")]
    private static partial int MachTimebase([Out] uint[] timebase);
}
