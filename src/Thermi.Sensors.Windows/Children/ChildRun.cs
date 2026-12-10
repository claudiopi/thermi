using System.Buffers;
using Microsoft.Win32.SafeHandles;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Gpus;
using Windows.Win32;
using Windows.Win32.System.Console;
using Windows.Win32.System.ErrorReporting;
using Windows.Win32.System.LibraryLoader;

namespace Thermi.Sensors.Windows.Children;

/// <summary>What a child reads a line from each second: the library's devices of its kind, or in tests a recording's.</summary>
internal interface IChildSource : IDisposable
{
    Task<ChildLine> ReadAsync(CancellationToken stop);

    /// <summary>
    /// What sets the coolers the host writes on the child's own pipe, which <paramref name="end"/> ends with them back; none
    /// for a child that sets none. A give-back child's ends once its first line from the host handed its coolers back.
    /// </summary>
    GpuCoolers? Coolers(TimeProvider time, Action<int> end, bool givesBack) => null;
}

/// <summary>
/// A child its host starts, <c>thermi-sensors --gpus</c> or <c>--cpu</c>
/// (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md, docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md):
/// each second it writes a line of its devices to its standard output, the pipe its host reads; the GPUs' child reads the
/// coolers' duties from its standard input, a pipe of its own. It exits once the host closes the pipe, or the host ends it.
/// </summary>
internal static class ChildRun
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    /// <summary>
    /// What every process of <c>thermi-sensors</c> does first: a library named bare, as the vendors' <c>nvml.dll</c>,
    /// <c>nvapi64.dll</c>, <c>atiadlxx.dll</c> and <c>ControlLib.dll</c> are, loads from System32 or this folder alone,
    /// never from the working folder or the PATH.
    /// </summary>
    public static void LoadLibrariesSafely() =>
        SensorPInvoke.SetDefaultDllDirectories(LOAD_LIBRARY_FLAGS.LOAD_LIBRARY_SEARCH_SYSTEM32 | LOAD_LIBRARY_FLAGS.LOAD_LIBRARY_SEARCH_APPLICATION_DIR);

    /// <summary>
    /// Reads the devices of <paramref name="open"/> each second, from its start: a fault in a driver's or a vendor's library
    /// ends the process with no dialog, under the user's host too, once Windows wrote its report and the event that names
    /// the faulting module.
    /// </summary>
    public static async Task<int> RunAsync(Func<IChildSource> open, TimeProvider time, CancellationToken stop, bool givesBack = false)
    {
        _ = SensorPInvoke.WerSetFlags((WER_FAULT_REPORTING)SensorPInvoke.WER_FAULT_REPORTING_NO_UI);
        using var source = open();
        using var coolers = source.Coolers(time, EndNow, givesBack);
        if (coolers is not null)
        {
            Listen(coolers);
        }

        // The console's own stream drops what a broken pipe refuses; a file's on the same handle says so.
        using var handle = new SafeFileHandle(SensorPInvoke.GetStdHandle(STD_HANDLE.STD_OUTPUT_HANDLE), ownsHandle: false);
        await using var output = new FileStream(handle, FileAccess.Write, 1);
        try
        {
            return await WriteAsync(source, output, time, stop);
        }
        finally
        {
            // The library is never closed, so nothing gives a cooler back as the process ends but this.
            coolers?.GiveBack();
        }
    }

    // The host's lines come on the child's standard input, which its host made the read end of the coolers' pipe.
    private static void Listen(GpuCoolers coolers) =>
        new Thread(() =>
        {
            using var handle = new SafeFileHandle(SensorPInvoke.GetStdHandle(STD_HANDLE.STD_INPUT_HANDLE), ownsHandle: false);
            if (handle.IsInvalid)
            {
                return;
            }

            using var input = new FileStream(handle, FileAccess.Read, 1);
            coolers.Listen(input);
        })
        { IsBackground = true, Name = "thermi coolers' lines" }.Start();

    public static async Task<int> WriteAsync(IChildSource source, Stream output, TimeProvider time, CancellationToken stop)
    {
        using var tick = new PeriodicTimer(Every, time);
        var line = new ArrayBufferWriter<byte>();
        try
        {
            do
            {
                line.ResetWrittenCount();
                ChildLines.WriteLine(await source.ReadAsync(stop), line);
                await output.WriteAsync(line.WrittenMemory, stop);
                await output.FlushAsync(stop);
            }
            while (await tick.WaitForNextTickAsync(stop));
        }
        catch (IOException)
        {
            // The host closed its end: it reads another process now, or none.
        }

        return 0;
    }

    /// <summary>
    /// Ends this process with <paramref name="code"/> at once: not a crash, so it leaves no dump, and not
    /// <c>Environment.Exit</c>, whose handlers could wait on the collection a stuck thread holds back.
    /// </summary>
    public static void EndNow(int code)
    {
        using var self = SensorPInvoke.GetCurrentProcess_SafeHandle();
        _ = SensorPInvoke.TerminateProcess(self, unchecked((uint)code));
    }
}
