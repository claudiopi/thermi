extern alias sensors;

using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using sensors::Thermi.Sensors.Windows.Gpus;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Gpus;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Thermi.Windows.Tests.Sensors.Gpus;

/// <summary>
/// The GPUs a test's GPUs' process reads: the recording's, as one line for each signal its test sends down a pipe of the
/// test's own, which it joins with its process id, and never on a time, so no step depends on the runner's speed. A
/// signal is "line", "ask" for a line that asks for a successor, "slow" for one with slow reads under many names,
/// "report" for one whose slow read tells its own priority, young generation and whether it holds the host's event,
/// "die n" to exit with n, "fault" to fault as a vendor's library does, and "deaf" to write nothing again.
/// </summary>
internal sealed class SignalledGpus : IGpuSource
{
    public const string Gpu = "NVIDIA GeForce RTX 5060 Ti";

    private readonly NamedPipeClientStream _signals;
    private readonly StreamReader _reader;
    private readonly IReadOnlyList<RawSensor> _gpus = [.. GpuTestModes.Recorded.Sensors.Where(GpuTestModes.IsGpu)];

    public SignalledGpus(string signals)
    {
        _signals = new NamedPipeClientStream(".", signals, PipeDirection.InOut);
        _signals.Connect(TimeSpan.FromSeconds(30));
        _reader = new StreamReader(_signals, Encoding.UTF8);
        var joined = Encoding.UTF8.GetBytes(Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "\n");
        _signals.Write(joined);
    }

    public async Task<GpuLine> ReadAsync(CancellationToken stop)
    {
        var signal = await _reader.ReadLineAsync(stop) ?? "deaf";
        switch (signal.Split(' '))
        {
            case ["die", var code]:
#pragma warning disable RS0030 // A GPUs' process that dies, as the test asks.
                Environment.Exit(int.Parse(code, CultureInfo.InvariantCulture));
#pragma warning restore RS0030
                break;
            case ["fault"]:
                Fault();
                break;
            case ["deaf"]:
                await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, stop);
                break;
            default:
                break;
        }

        return Line(signal);
    }

    public void Dispose()
    {
        _reader.Dispose();
        _signals.Dispose();
    }

    // A call into an address no code is at, outside managed code, as a vendor's library faults: .NET cannot catch it.
    private static unsafe void Fault() => ((delegate* unmanaged<void>)1)();

    private GpuLine Line(string signal)
    {
        var now = TimeProvider.System.GetTimestamp();
        return new GpuLine(_gpus)
        {
            Read = _gpus.Select(sensor => GpuLines.DeviceOf(sensor.Id)).Distinct().ToDictionary(id => id, _ => now, StringComparer.Ordinal),
            Successor = signal == "ask",
            Slow = signal switch
            {
                "slow" => [new SlowRead("Not a GPU of the host's", 0.7, null), .. Enumerable.Repeat(new SlowRead(Gpu, 0.7, new string('x', 300)), 15)],
                "report" => [new SlowRead(Report(), 0, null)],
                _ => [],
            },
        };
    }

    private static string Report()
    {
        using var self = Process.GetCurrentProcess();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"priority={self.PriorityClass} gc={Environment.GetEnvironmentVariable("DOTNET_GCgen0size")} held={HoldsTheHostsEvent()}");
    }

    // The host's event, named and its handle's value given: held when that value here is the very event the name opens.
    private static string HoldsTheHostsEvent()
    {
        if (Environment.GetEnvironmentVariable(GpuTestModes.HeldVariable)?.Split(' ') is not [var name, var value])
        {
            return "unknown";
        }

        using var opened = EventWaitHandle.OpenExisting(name);
#pragma warning disable S3869 // CompareObjectHandles takes raw handles; the event's is held while it compares.
        return TestPInvoke.CompareObjectHandles((HANDLE)nint.Parse(value, CultureInfo.InvariantCulture), (HANDLE)opened.SafeWaitHandle.DangerousGetHandle())
            ? "yes"
            : "no";
#pragma warning restore S3869
    }
}
