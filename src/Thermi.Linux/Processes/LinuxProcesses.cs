using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Thermi.App.Processes;
using Thermi.Core.Bridge;
using Thermi.Core.Processes;

namespace Thermi.Linux.Processes;

/// <summary>
/// Linux's processes as <c>top</c> reads them, each from its files under <c>/proc</c> in one pass: its name, parent, start
/// and CPU time from <c>stat</c>, its resident memory and owner from <c>status</c>, and its program from <c>exe</c>, which
/// the kernel shows of the person's own alone; an end as <c>kill -9</c>'s, sent on a pidfd once the process still has the
/// start it was listed with; and each program's title and icon as its desktop entry gives them.
/// </summary>
internal sealed partial class LinuxProcesses : IProcesses
{
    private const string Proc = "/proc/";

    // USER_HZ, the clock ticks stat counts in, which every architecture .NET runs on fixes at 100.
    private const long TicksPerClock = TimeSpan.TicksPerSecond / 100;

    // pidfd_open and pidfd_send_signal, of one number on every architecture since Linux 5.1 gave new calls one table.
    private const long PidfdOpen = 434;
    private const long PidfdSendSignal = 424;
    private const int Kill = 9;
    private const int NoSuchProcess = 3;

    // Room for a process's status, whose lines past its memory thermi does not read.
    private const int Room = 4096;

    // stat's fields after the name's closing parenthesis, from its state, the third.
    private const int ParentAt = 1;
    private const int UserTimeAt = 11;
    private const int SystemTimeAt = 12;
    private const int StartAt = 19;

    // The boot's time, from which stat counts each start, read once: the clock set since would move it, and with it the
    // start of every process already listed.
    private readonly long _boot = Boot();
    private readonly int _person = Owners(Read("self", "status", new byte[Room]) ?? "").Real;
    private readonly Lazy<string?> _monitor = new(SystemMonitors.Find);
    private ProgramEntries _entries = new();

    public HostOs Os => HostOs.Linux;

    public void Forget() => _entries = new();

    public SystemMonitor? Monitor => _monitor.Value is null ? null : SystemMonitor.SystemMonitor;

    public void OpenMonitor()
    {
        if (_monitor.Value is { } program)
        {
            SystemMonitors.Open(program);
        }
    }

    public bool Raised { get; } = Environment.IsPrivilegedProcess;

    public ProcessListing List()
    {
        var buffer = new byte[Room];
        var processes = new List<ListedProcess>(512);
        foreach (var folder in Directory.EnumerateDirectories(Proc))
        {
            if (int.TryParse(Path.GetFileName(folder), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Listed(id, buffer) is { } process)
            {
                processes.Add(process);
            }
        }

        return new ProcessListing(processes, Environment.ProcessorCount);
    }

    public EndOutcome End(ListedProcess process)
    {
        var fd = Syscall(PidfdOpen, process.Id, 0, 0, 0);
        if (fd < 0)
        {
            return Marshal.GetLastPInvokeError() == NoSuchProcess ? EndOutcome.Gone : EndOutcome.Refused;
        }

        using var pidfd = new SafeFileHandle((nint)fd, ownsHandle: true);

        // The listed process held its id from its start to this read, past the pidfd's open, so a start that matches proves
        // the pidfd is its own; another start is a process given the id since.
        if (Read(Id(process.Id), "stat", new byte[Room]) is not { } stat || Stat(stat) is not { } now)
        {
            return EndOutcome.Gone;
        }

        if (_boot + (now.Start * TicksPerClock) != process.Started)
        {
            return EndOutcome.Replaced;
        }

        return Syscall(PidfdSendSignal, fd, Kill, 0, 0) == 0 ? EndOutcome.Ended
            : Marshal.GetLastPInvokeError() == NoSuchProcess ? EndOutcome.Gone
            : EndOutcome.Refused;
    }

    public ProgramFile? FileOf(ListedProcess process) => _entries.FileOf(BusyPrograms.ProgramOf(process, HostOs.Linux), process.Path);

    // A process gone between its folder's listing and its files' read is left out, as the next listing would.
    private ListedProcess? Listed(int id, byte[] buffer)
    {
        var folder = Id(id);
        if (Read(folder, "stat", buffer) is not { } text || Stat(text) is not { } stat || Read(folder, "status", buffer) is not { } status)
        {
            return null;
        }

        // kill(2)'s rule: a signal reaches a process whose real or saved owner is the sender's real one.
        var (real, saved, resident) = Owners(status);
        var yours = Raised || real == _person || saved == _person;
        var started = _boot + (stat.Start * TicksPerClock);
        var cpu = TimeSpan.FromTicks(stat.Cpu * TicksPerClock);
        var right = yours ? EndRight.Yours : EndRight.NotYours;
        return new ListedProcess(id, stat.Parent, started, stat.Name, yours ? Program(folder) : null, cpu, resident, right);
    }

    // The name, cut by the kernel to 15 bytes, between the first parenthesis and the last, as a name may hold either.
    private static (string Name, int Parent, long Cpu, long Start)? Stat(string text)
    {
        var (open, close) = (text.IndexOf('(', StringComparison.Ordinal), text.LastIndexOf(')'));
        if (open < 0 || close < open || close + 2 > text.Length)
        {
            return null;
        }

        var fields = text[(close + 2)..].Split(' ');
        return fields.Length > StartAt
            && int.TryParse(fields[ParentAt], CultureInfo.InvariantCulture, out var parent)
            && long.TryParse(fields[UserTimeAt], CultureInfo.InvariantCulture, out var user)
            && long.TryParse(fields[SystemTimeAt], CultureInfo.InvariantCulture, out var system)
            && long.TryParse(fields[StartAt], CultureInfo.InvariantCulture, out var start)
            ? (text[(open + 1)..close], parent, user + system, start)
            : null;
    }

    // The real and saved owners, and the resident memory in bytes, none for a kernel's thread.
    private static (int Real, int Saved, long Resident) Owners(string status)
    {
        var (real, saved, resident) = (-1, -1, 0L);
        foreach (var line in status.AsSpan().EnumerateLines())
        {
            if (line.StartsWith("Uid:"))
            {
                var ids = line["Uid:".Length..].ToString().Split('\t', StringSplitOptions.RemoveEmptyEntries);
                real = ids.Length > 0 && int.TryParse(ids[0], CultureInfo.InvariantCulture, out var first) ? first : -1;
                saved = ids.Length > 2 && int.TryParse(ids[2], CultureInfo.InvariantCulture, out var third) ? third : -1;
            }
            else if (line.StartsWith("VmRSS:") && long.TryParse(line["VmRSS:".Length..].Trim().TrimEnd("kB").Trim(), CultureInfo.InvariantCulture, out var kb))
            {
                resident = kb * 1024;
            }
        }

        return (real, saved, resident);
    }

    // The program's path, " (deleted)" after it where a package replaced it; null where the kernel keeps it, as for a
    // program that made itself undumpable.
    private static string? Program(string folder)
    {
        try
        {
            return new FileInfo(Path.Combine(Proc, folder, "exe")).LinkTarget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? Read(string folder, string file, byte[] buffer)
    {
        try
        {
            using var handle = File.OpenHandle(Path.Combine(Proc, folder, file));
            var read = RandomAccess.Read(handle, buffer, 0);
            return Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long Boot()
    {
        var line = File.ReadLines(Path.Combine(Proc, "stat")).FirstOrDefault(each => each.StartsWith("btime ", StringComparison.Ordinal));
        return line is not null && long.TryParse(line["btime ".Length..], CultureInfo.InvariantCulture, out var seconds)
            ? DateTime.UnixEpoch.AddSeconds(seconds).Ticks
            : DateTime.UnixEpoch.Ticks;
    }

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    // libc's syscall: glibc gives the pidfd calls a function of their own only from 2.36, past what Ubuntu 22.04 ships.
    [LibraryImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static partial long Syscall(long number, long first, long second, long third, long fourth);
}
