using System.Buffers;
using Microsoft.Win32.SafeHandles;
using Thermi.Core.Sensors.Gpus;
using Windows.Win32;
using Windows.Win32.System.Console;
using Windows.Win32.System.ErrorReporting;
using Windows.Win32.System.LibraryLoader;

namespace Thermi.Sensors.Windows.Gpus;

/// <summary>
/// <c>thermi-sensors --gpus</c>, the GPUs' process its host starts (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md):
/// each second it writes a line of its GPUs to its standard output, the pipe its host reads, and never reads from it; it
/// exits once the host closes the pipe, or the host ends it.
/// </summary>
internal static class GpuChild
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
    /// Reads the GPUs of <paramref name="open"/> each second, from its start: a fault in a vendor's library ends the process
    /// with no dialog, under the user's host too, once Windows wrote its report and the event that names the faulting module.
    /// </summary>
    public static async Task<int> RunAsync(Func<IGpuSource> open, TimeProvider time, CancellationToken stop)
    {
        _ = SensorPInvoke.WerSetFlags((WER_FAULT_REPORTING)SensorPInvoke.WER_FAULT_REPORTING_NO_UI);
        using var source = open();

        // The console's own stream drops what a broken pipe refuses; a file's on the same handle says so.
        using var handle = new SafeFileHandle(SensorPInvoke.GetStdHandle(STD_HANDLE.STD_OUTPUT_HANDLE), ownsHandle: false);
        await using var output = new FileStream(handle, FileAccess.Write, 1);
        return await WriteAsync(source, output, time, stop);
    }

    /// <summary>Writes a line each second to <paramref name="output"/> until it breaks.</summary>
    public static async Task<int> WriteAsync(IGpuSource source, Stream output, TimeProvider time, CancellationToken stop)
    {
        using var tick = new PeriodicTimer(Every, time);
        var line = new ArrayBufferWriter<byte>();
        try
        {
            do
            {
                line.ResetWrittenCount();
                GpuLines.WriteLine(await source.ReadAsync(stop), line);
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
}
