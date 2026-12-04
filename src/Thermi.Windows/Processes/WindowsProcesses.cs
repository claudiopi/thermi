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
/// without opening any, so a service counts too; whether Windows grants this process the right to end each; and an end on
/// one handle, checked by its start first; and each program's icon and title, from its file.
/// </summary>
internal sealed class WindowsProcesses : IProcesses
{
    // The start and the CPU times, which SYSTEM_PROCESS_INFORMATION's metadata leaves in its first reserved bytes, where
    // NtQuerySystemInformation's SystemProcessInformation writes them.
    private const int CreateTimeAt = 24;
    private const int UserTimeAt = 32;
    private const int KernelTimeAt = 40;
    private const int FirstSize = 1 << 20;
    private const int IconSize = 64;

    public HostOs Os => HostOs.Windows;

    public bool Raised { get; } = Elevation.Raised();

    public unsafe ProcessListing List()
    {
        var buffer = Read();
        var processes = new List<ListedProcess>(512);
        fixed (byte* start = buffer)
        {
            var entry = (SYSTEM_PROCESS_INFORMATION*)start;
            processes.Add(Listed(entry));
            while (entry->NextEntryOffset != 0)
            {
                entry = (SYSTEM_PROCESS_INFORMATION*)((byte*)entry + entry->NextEntryOffset);
                processes.Add(Listed(entry));
            }
        }

        return new ProcessListing(processes, Environment.ProcessorCount);
    }

    public EndOutcome End(ListedProcess process)
    {
        using var handle = PInvoke.OpenProcess_SafeHandle(
            PROCESS_ACCESS_RIGHTS.PROCESS_TERMINATE | PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)process.Id);
        if (handle.IsInvalid)
        {
            return (WIN32_ERROR)Marshal.GetLastPInvokeError() == WIN32_ERROR.ERROR_INVALID_PARAMETER ? EndOutcome.Gone : EndOutcome.Refused;
        }

        if (!PInvoke.GetProcessTimes(handle, out var created, out _, out _, out _) || StartOf(created) != process.Started)
        {
            return EndOutcome.Replaced;
        }

        return PInvoke.TerminateProcess(handle, 1) ? EndOutcome.Ended : EndOutcome.Refused;
    }

    public ProgramFile? FileOf(ListedProcess process)
    {
        if (HiddenWindow.PathOf((uint)process.Id) is not { } path)
        {
            return null;
        }

        return new ProgramFile(IconOf(path), FileVersionInfo.GetVersionInfo(path).FileDescription);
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

    // The whole list, in a buffer grown until it fits, as processes start while it is read.
    private static unsafe byte[] Read()
    {
        var size = FirstSize;
        while (true)
        {
            var buffer = new byte[size];
            uint needed = 0;
            NTSTATUS status;
            fixed (byte* at = buffer)
            {
                status = global::Windows.Wdk.PInvoke.NtQuerySystemInformation(SYSTEM_INFORMATION_CLASS.SystemProcessInformation, at, (uint)size, ref needed);
            }

            if (status.SeverityCode == NTSTATUS.Severity.Success)
            {
                return buffer;
            }

            size = Math.Max(size * 2, (int)needed + (64 * 1024));
        }
    }

    private static unsafe ListedProcess Listed(SYSTEM_PROCESS_INFORMATION* entry)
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
        return new ListedProcess(id, parent, started, name, null, cpu, (long)entry->WorkingSetSize, MayEnd(id) ? EndRight.Yours : EndRight.NotYours);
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
