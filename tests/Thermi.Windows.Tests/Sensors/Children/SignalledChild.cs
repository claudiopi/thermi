extern alias sensors;

using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using sensors::Thermi.Sensors.Windows.Children;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Console;

namespace Thermi.Windows.Tests.Sensors.Children;

/// <summary>
/// The devices a test's child reads, "cpu" or "gpus": the recording's of its kind, as one line for each signal it was
/// given as it started (<see cref="ChildTestModes.FirstVariable"/>), then for each its test sends down a pipe of the
/// test's own, which it joins with its kind and process id while it writes on, and never on a time unless told "free"
/// or "hush n", on the child's own clock, so no step depends on the runner's speed. A signal is "line", "ask" for a
/// line that asks for a successor, "slow" for one with slow reads under many names whose devices were read longer ago
/// than a value lives, as a loaded runner can hold a new child's first line back, "failed" for one with a failed read
/// under the CPU's name and the GPU's, "refused" for one whose pinned thread was refused MMCSS's class, "long" for one
/// past the CPU's cap, "report" for one whose slow read tells its own priority, young generation and whether it holds
/// the host's event, "die n" to exit with n, "fault" to fault as a vendor's library does, "hush n" to write nothing for
/// n seconds, on its own clock, as a game starves it for less than its host's silence, "deaf" to write on as "free"
/// until its pipe to the host closes and nothing after, never exiting on its own, as a child stuck in a driver's call
/// once its host is done with it, and "free" to write a line each second from then on, as a device would, taking each
/// later signal as it comes: a test's process a loaded runner holds back then holds back no line.
/// </summary>
internal sealed class SignalledChild : IChildSource
{
    public const string Gpu = "NVIDIA GeForce RTX 5060 Ti";

    private readonly NamedPipeClientStream _signals;
    private readonly Task _joined;
    private readonly Queue<string> _first;
    private readonly IReadOnlyList<RawSensor> _devices;
    private StreamReader? _reader;
    private Task<string?>? _heard;
    private bool _free;
    private bool _deaf;

    public SignalledChild(string signals, string kind)
    {
        _devices = [.. ChildTestModes.Recorded.Sensors.Where(sensor => ChildTestModes.Of(kind, sensor))];
        var given = (Environment.GetEnvironmentVariable(ChildTestModes.FirstVariable) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(each => each.Split(':', 2))
            .ToList();
        var own = given.Exists(each => each[0].StartsWith(kind + ".", StringComparison.Ordinal)) ? $"{kind}.{Claim(signals, kind)}" : kind;
        _first = new Queue<string>(given.Where(each => each[0] == kind || each[0] == own).Select(each => each[1].Replace('+', ' ')));
        _signals = new NamedPipeClientStream(".", signals, PipeDirection.InOut, PipeOptions.Asynchronous);
        _joined = JoinAsync(kind);
    }

    public async Task<ChildLine> ReadAsync(CancellationToken stop)
    {
        _heard ??= Hear(stop);
        var signal = "line";
        if (_first.TryDequeue(out var first))
        {
            signal = first;
        }
        else if (!_free || _heard.IsCompleted)
        {
            signal = await _heard ?? "hang";
            _heard = Hear(stop);
        }

        if (signal is "free" or "deaf")
        {
            _deaf |= signal == "deaf";
            (_free, signal) = (true, "line");
        }

        if (_deaf && HostLeft())
        {
            signal = "hang";
        }

        if (signal == "fault" || signal.StartsWith("die ", StringComparison.Ordinal))
        {
            // A child that ends as told joined first, or the rig would take the next one for it.
#pragma warning disable VSTHRD003 // The join this child started, which ends on the test's pipe alone.
            await _joined;
#pragma warning restore VSTHRD003
        }

        switch (signal.Split(' '))
        {
            case ["die", var code]:
#pragma warning disable RS0030 // A child that dies, as the test asks.
                Environment.Exit(int.Parse(code, CultureInfo.InvariantCulture));
#pragma warning restore RS0030
                break;
            case ["fault"]:
                Fault();
                break;
            case ["hush", var seconds]:
                await Task.Delay(TimeSpan.FromSeconds(int.Parse(seconds, CultureInfo.InvariantCulture)), TimeProvider.System, stop);
                break;
            case ["hang"]:
                await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, stop);
                break;
            default:
                break;
        }

        return Line(signal);
    }

    // The next signal, read while the child writes on: one read at a time, started as soon as the last was taken.
    private async Task<string?> Hear(CancellationToken stop)
    {
#pragma warning disable VSTHRD003 // The join this child started, which ends on the test's pipe alone.
        await _joined;
#pragma warning restore VSTHRD003
        return await _reader!.ReadLineAsync(stop);
    }

    public void Dispose()
    {
        _reader?.Dispose();
        _signals.Dispose();
    }

    private async Task JoinAsync(string kind)
    {
        await _signals.ConnectAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        _reader = new StreamReader(_signals, Encoding.UTF8);
        await _signals.WriteAsync(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{kind} {Environment.ProcessId}\n")));
    }

    // A write of nothing fails once the host closed its end, and puts nothing in the host's lines while it reads.
    private static unsafe bool HostLeft()
    {
        uint written;
        return !TestPInvoke.WriteFile(TestPInvoke.GetStdHandle(STD_HANDLE.STD_OUTPUT_HANDLE), null, 0, &written, null);
    }

    // A call into an address no code is at, outside managed code, as a vendor's library faults: .NET cannot catch it.
    private static unsafe void Fault() => ((delegate* unmanaged<void>)1)();

    private ChildLine Line(string signal)
    {
        var now = TimeProvider.System.GetTimestamp()
            - (signal == "slow" ? (long)((LatestSnapshot.MaxAge.TotalSeconds + 1) * TimeProvider.System.TimestampFrequency) : 0);
        IReadOnlyList<RawSensor> sensors = signal == "long"
            ? [.. _devices, .. Enumerable.Range(0, 600).Select(index => _devices[0] with { Name = new string('x', 500), Id = $"{_devices[0].Id}/{index}" })]
            : _devices;
        return new ChildLine(sensors)
        {
            Read = _devices.Select(SensorMap.DeviceIdOf).Distinct().ToDictionary(id => id, _ => now, StringComparer.Ordinal),
            Successor = signal == "ask",
            Joined = signal == "refused" ? MmcssJoin.Refused : MmcssJoin.Critical,
            Slow = signal switch
            {
                "slow" => [new SlowRead("Not a device of the host's", 0.7, null), .. Enumerable.Repeat(new SlowRead(Gpu, 0.7, new string('x', 300)), 15)],
                "failed" => [.. new[] { "12th Gen Intel Core i9-12900K", "NVIDIA GeForce RTX 5050" }
                    .Select(name => new SlowRead(name, 0.2, "IOException: It failed."))],
                "report" => [new SlowRead(Report(), 0, null)],
                _ => [],
            },
        };
    }

    // Which child of its kind its host started, from 1: each takes the first number no earlier one took, in a file only one
    // process can create, so no step of the test's tells it.
    private static int Claim(string signals, string kind)
    {
        var number = 1;
        while (!Took(Path.Combine(AppContext.BaseDirectory, "dumps", $"{signals}.{kind}.{number}")))
        {
            number++;
        }

        return number;
    }

    private static bool Took(string claim)
    {
        try
        {
            using var taken = new FileStream(claim, FileMode.CreateNew, FileAccess.Write);
            return true;
        }
        catch (IOException) when (File.Exists(claim))
        {
            return false;
        }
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
        if (Environment.GetEnvironmentVariable(ChildTestModes.HeldVariable)?.Split(' ') is not [var name, var value])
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
