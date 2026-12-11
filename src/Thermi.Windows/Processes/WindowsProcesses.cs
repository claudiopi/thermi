using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Thermi.App.Processes;
using Thermi.Core.Bridge;
using Thermi.Core.Processes;
using Thermi.Windows.Ui;
using Thermi.Windows.Win32;
using Windows.Wdk.System.SystemInformation;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using Windows.Win32.System.WindowsProgramming;

namespace Thermi.Windows.Processes;

/// <summary>
/// Windows' processes as Task Manager reads them: every process's CPU time, working set, parent and start from one call,
/// without opening any, so a service counts too; whether Windows grants this process the right to end each, asked once
/// for each process while the page shows; and an end on one handle, checked by its start first; and each program's icon and
/// title, from its file. Without <c>asksEndRight</c>, it opens no process and lists each as one the person may
/// not end.
/// </summary>
internal sealed class WindowsProcesses(bool asksEndRight = true) : IProcesses
{
    // The start and the CPU times, which SYSTEM_PROCESS_INFORMATION's metadata leaves in its first reserved bytes, where
    // NtQuerySystemInformation's SystemProcessInformation writes them.
    private const int CreateTimeAt = 24;
    private const int UserTimeAt = 32;
    private const int KernelTimeAt = 40;
    private const int FirstSize = 1 << 20;
    private const int IconSize = 64;

    // Grown past this, the list of processes is not what Windows answers: a list of thousands takes a few megabytes.
    private const int LargestSize = 256 << 20;

    // STATUS_INFO_LENGTH_MISMATCH, the one answer a larger buffer mends, as CsWin32 generates no NTSTATUS constant.
    private const int TooSmall = unchecked((int)0xC0000004);

    // Whether Windows grants the right to end each process, by its id and start: asked once, as a game's anti-cheat may
    // note each handle opened on its process with that right.
    private Dictionary<(int Id, long Started), bool> _mayEnd = [];

    // The last list's buffer, a few megabytes on the large object heap, read into again: a critical value's tooltip lists
    // the processes every other second, and a new buffer each time would make that much garbage, and a full collection.
    private byte[] _buffer = [];

    public HostOs Os => HostOs.Windows;

    // An administrator's token, raised by UAC or with UAC off, or SYSTEM's, could end what the person cannot.
    public bool Raised { get; } = Elevation.Raised() || Elevation.Administrator();

    public unsafe ProcessListing List()
    {
        var processes = new List<ListedProcess>(512);
        var known = new Dictionary<(int Id, long Started), bool>(_mayEnd.Count);
        if (Read() is { } buffer)
        {
            fixed (byte* start = buffer)
            {
                var entry = (SYSTEM_PROCESS_INFORMATION*)start;
                processes.Add(Listed(entry, known));
                while (entry->NextEntryOffset != 0)
                {
                    entry = (SYSTEM_PROCESS_INFORMATION*)((byte*)entry + entry->NextEntryOffset);
                    processes.Add(Listed(entry, known));
                }
            }
        }

        _mayEnd = known;
        return new ProcessListing(processes, Environment.ProcessorCount);
    }

    public void Forget() => (_mayEnd, _buffer) = ([], []);

    public SystemMonitor? Monitor => SystemMonitor.TaskManager;

    // Started directly rather than through the shell, whose reading of its manifest would raise it to administrator
    // without asking.
    public void OpenMonitor() =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskmgr.exe")) { UseShellExecute = false })?.Dispose();

    public EndOutcome End(ListedProcess process)
    {
        using var handle = PInvoke.OpenProcess_SafeHandle(
            PROCESS_ACCESS_RIGHTS.PROCESS_TERMINATE | PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_ACCESS_RIGHTS.PROCESS_SYNCHRONIZE,
            false,
            (uint)process.Id);
        if (handle.IsInvalid)
        {
            return (WIN32_ERROR)Marshal.GetLastPInvokeError() == WIN32_ERROR.ERROR_INVALID_PARAMETER ? EndOutcome.Gone : EndOutcome.Refused;
        }

        if (!PInvoke.GetProcessTimes(handle, out var created, out _, out _, out _) || StartOf(created) != process.Started)
        {
            return EndOutcome.Replaced;
        }

        // Windows refuses to end a process that has exited meanwhile, as a parent does once its child is ended.
        return PInvoke.TerminateProcess(handle, 1) ? EndOutcome.Ended
            : PInvoke.WaitForSingleObject(handle, 0) == WAIT_EVENT.WAIT_OBJECT_0 ? EndOutcome.Gone
            : EndOutcome.Refused;
    }

    public ProgramFile? FileOf(ListedProcess process)
    {
        if (HiddenWindow.PathOf((uint)process.Id) is not { } path)
        {
            return null;
        }

        // A program's file can be gone or locked while it runs, as when an update replaced it: it then shows its name alone.
        try
        {
            return new ProgramFile(IconOf(path), FileVersionInfo.GetVersionInfo(path).FileDescription);
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException or ExternalException or ArgumentException)
        {
            return null;
        }
    }

    // The icon Explorer shows for the file, at 64 pixels so it stays sharp on a scaled screen, none for a file without one.
    private static byte[]? IconOf(string path)
    {
        using var icon = Icon.ExtractIcon(path, 0, IconSize);
        if (icon is null)
        {
            return null;
        }

        using var bitmap = icon.ToBitmap();
        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        return png.ToArray();
    }

    // The whole list, in a buffer grown until it fits, as processes start while it is read; none where Windows answers no list.
    private unsafe byte[]? Read()
    {
        var size = Math.Max(FirstSize, _buffer.Length);
        while (true)
        {
            if (_buffer.Length != size)
            {
                _buffer = new byte[size];
            }

            uint needed = 0;
            NTSTATUS status;
            fixed (byte* at = _buffer)
            {
                status = global::Windows.Wdk.PInvoke.NtQuerySystemInformation(SYSTEM_INFORMATION_CLASS.SystemProcessInformation, at, (uint)size, ref needed);
            }

            if (status.SeverityCode == NTSTATUS.Severity.Success)
            {
                return _buffer;
            }

            if (status.Value != TooSmall || size >= LargestSize)
            {
                return null;
            }

            size = Math.Min(LargestSize, Math.Max(size * 2, (int)needed + (64 * 1024)));
        }
    }

    private unsafe ListedProcess Listed(SYSTEM_PROCESS_INFORMATION* entry, Dictionary<(int Id, long Started), bool> known)
    {
        var reserved = (byte*)&entry->Reserved1;
        var id = (int)(nint)entry->UniqueProcessId.Value;
        var parent = (int)(nint)entry->InheritedFromUniqueProcessId.Value;
        var created = *(long*)(reserved + CreateTimeAt);
        var cpu = TimeSpan.FromTicks(*(long*)(reserved + UserTimeAt) + *(long*)(reserved + KernelTimeAt));
        var image = entry->ImageName.Buffer.Value is null
            ? (id == 0 ? "Idle" : "System")
            : new string(entry->ImageName.Buffer.Value, 0, entry->ImageName.Length / 2);
        var name = image.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? image[..^".exe".Length] : image;
        var started = created == 0 ? 0 : DateTime.FromFileTimeUtc(created).Ticks;
        var may = asksEndRight && (_mayEnd.TryGetValue((id, started), out var asked) ? asked : MayEnd(id));
        known[(id, started)] = may;
        return new ListedProcess(id, parent, started, name, null, cpu, (long)entry->WorkingSetSize, may ? EndRight.Yours : EndRight.NotYours);
    }

    private static long StartOf(System.Runtime.InteropServices.ComTypes.FILETIME time) =>
        DateTime.FromFileTimeUtc(((long)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime).Ticks;

    // Windows' own rule: whether it grants this process the right to end the other, as it would at the end.
    private static bool MayEnd(int id)
    {
        if (id is 0 or 4)
        {
            return false;
        }

        using var handle = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_TERMINATE, false, (uint)id);
        return !handle.IsInvalid;
    }
}
