extern alias sensors;

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using sensors::Thermi.Sensors.Windows.Gpus;
using sensors::Thermi.Sensors.Windows.Logging;
using sensors::Thermi.Sensors.Windows.Service;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Gpus;
using Windows.Win32;
using Windows.Win32.Foundation;
using Thermi.Windows.Tests.Logging;

namespace Thermi.Windows.Tests.Sensors.Gpus;

/// <summary>
/// The test assembly started again as a sensor host or as its GPUs' process, for spec 011's tests, before xunit starts. As
/// a host (<see cref="HostVariable"/>) it runs <c>thermi-sensors</c>' own <c>--console</c> or <c>--user</c> above normal,
/// as the service runs, on the recording's devices but its GPUs, and starts its GPUs' processes through the real starter:
/// this assembly again, with <see cref="ChildArgument"/>. As one of those it runs <c>--gpus</c>' own startup and writes the
/// recording's GPUs only as its test signals (<see cref="SignalledGpus"/>). As a driver it starts a GPUs' process alone,
/// shows its lines and closes its pipe when told, for a test that looks at that process from outside.
/// </summary>
internal static class GpuTestModes
{
    public const string HostVariable = "THERMI_TEST_GPU_HOST";

    public const string PeriodsVariable = "THERMI_TEST_GPU_PERIODS";

    public const string LogVariable = "THERMI_TEST_GPU_LOG";

    public const string ChildVariable = "THERMI_TEST_GPU_CHILD";

    public const string ChildArgument = "--thermi-test-gpu-child";

    /// <summary>The name of an inheritable event the driver holds, and its handle's value, which no child may inherit.</summary>
    public const string HeldVariable = "THERMI_TEST_GPU_HELD";

    private const string ClockId = "/test/clock";

    public static string Exe => Path.Combine(AppContext.BaseDirectory, "Thermi.Windows.Tests.exe");

    /// <summary>The recording's sensors, the GPUs' apart.</summary>
    public static Snapshot Recorded => TestRecordings.Read(TestRecordings.Admin);

    public static bool IsGpu(RawSensor sensor) => sensor.HardwareType.StartsWith("Gpu", StringComparison.Ordinal);

    /// <summary>
    /// When the host read its own devices for this snapshot, on its own clock: a test that measures the host's seconds by when
    /// they reach it would count its own process's delays on a loaded runner as the host's.
    /// </summary>
    public static long ReadAt(Snapshot snapshot) => (long)snapshot.Sensors.Single(sensor => sensor.Id == ClockId).Value!.Value;

#pragma warning disable CA2255 // The one way to run before xunit's entry point, in the test assembly's own process only.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void RunIfAsked()
    {
        var child = Environment.GetCommandLineArgs().Contains(ChildArgument);
        if ((!child && Environment.GetEnvironmentVariable(HostVariable) is null) || !InDefaultContext())
        {
            return;
        }

        var code = InCopy(child ? nameof(Child) : nameof(Host));
#pragma warning disable RS0030 // Ends the helper before xunit's entry point would run the tests in it.
        Environment.Exit(code);
#pragma warning restore RS0030
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool InDefaultContext() => AssemblyLoadContext.GetLoadContext(typeof(GpuTestModes).Assembly) == AssemblyLoadContext.Default;

    // Run from a second copy of this assembly: while the initializer runs, any other thread that enters this assembly's code
    // waits for it to end, and a host's and a child's reads, timers and pipes call back on threads of their own. The copy's
    // context loads every other assembly from the default one, so it shares thermi's types.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int InCopy(string mode)
    {
        var copy = new AssemblyLoadContext("thermi's test modes").LoadFromAssemblyPath(typeof(GpuTestModes).Assembly.Location);
        var run = copy.GetType(typeof(GpuTestModes).FullName!, throwOnError: true)!.GetMethod(mode, BindingFlags.NonPublic | BindingFlags.Static)!;
        return (int)run.Invoke(null, [])!;
    }

    // Apart, so that compiling the initializer loads no thermi type: coverlet leaves out every assembly the test
    // process has loaded before it instruments them, and would measure none of thermi.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Child()
    {
        GpuChild.LoadLibrariesSafely();
        var signals = Environment.GetEnvironmentVariable(ChildVariable)!;
        return Wait(sensors::Thermi.Sensors.Windows.Program.RunAsync(
            ["--gpus"], Setup() with { OpenGpus = () => new SignalledGpus(signals) }, CancellationToken.None));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Host()
    {
        var mode = Environment.GetEnvironmentVariable(HostVariable)!;
        using (var self = Process.GetCurrentProcess())
        {
            self.PriorityClass = ProcessPriorityClass.AboveNormal;
        }

        if (mode.StartsWith("driver ", StringComparison.Ordinal))
        {
            return Drive(mode["driver ".Length..]);
        }

        var (args, pipe) = mode.Split(' ') is [var kind, var name]
            ? (kind == "user" ? "--user" : "--console", name)
            : throw new InvalidOperationException($"No test host mode {mode}.");
        var periods = Periods(Environment.GetEnvironmentVariable(PeriodsVariable) ?? "");
        var environment = Setup() with
        {
            PipeName = pipe,
            UserLog = Environment.GetEnvironmentVariable(LogVariable) ?? "",
            Gpus = new GpuChildren(Exe, [ChildArgument]) { Periods = periods },
        };
        return Wait(sensors::Thermi.Sensors.Windows.Program.RunAsync([args], environment, CancellationToken.None));
    }

    // A GPUs' process started alone, its lines shown as they come and its exit once its pipe closed, as standard input says.
    private static int Drive(string exe)
    {
        using var held = Held();
        var start = GpuProcess.Starter(exe, exe == Exe ? [ChildArgument] : ["--gpus"]);
        using var child = start((_, line) => Console.WriteLine(GpuLinesText(line)));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"child {child.Id}"));
        if (Console.ReadLine() == "close")
        {
            child.Close();
            SpinWait.SpinUntil(() => child.Exit is not null, TimeSpan.FromSeconds(30));

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"exit {child.Exit}"));
        }

        return 0;
    }

    private static string GpuLinesText(GpuLine line)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        GpuLines.WriteLine(line, buffer);
        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan).TrimEnd('\n');
    }

    // An inheritable event of the host's, named for a child to find: the starter must not hand it down.
    private static EventWaitHandle Held()
    {
        var name = "thermi-test-held-" + Guid.NewGuid().ToString("N");
        var held = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        if (!TestPInvoke.SetHandleInformation(held.SafeWaitHandle, (uint)HANDLE_FLAGS.HANDLE_FLAG_INHERIT, HANDLE_FLAGS.HANDLE_FLAG_INHERIT))
        {
            throw new System.ComponentModel.Win32Exception();
        }

#pragma warning disable S3869 // Its value alone, for the child to look for; the event holds the handle.
        Environment.SetEnvironmentVariable(HeldVariable, string.Create(CultureInfo.InvariantCulture, $"{name} {held.SafeWaitHandle.DangerousGetHandle()}"));
#pragma warning restore S3869
        return held;
    }

    private static SensorHostEnvironment Setup() =>
        new((_, _, gpus) => new RecordedDevices(gpus, TimeProvider.System), TimeProvider.System, Console.Out, Console.Out, new TerminalLog(Console.Out))
        {
            Machine = LogPc.Nowhere,
        };

    // "firstWait=2;quiet=10;...", in seconds, each a period of GpuPeriods; the rest as shipped.
    private static GpuPeriods Periods(string given)
    {
        var periods = given.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(each => each.Split('='))
            .ToDictionary(each => each[0], each => TimeSpan.FromSeconds(double.Parse(each[1], CultureInfo.InvariantCulture)), StringComparer.Ordinal);
        var shipped = new GpuPeriods();
        return new GpuPeriods
        {
            FirstWait = periods.GetValueOrDefault("firstWait", shipped.FirstWait),
            FirstLine = periods.GetValueOrDefault("firstLine", shipped.FirstLine),
            Quiet = periods.GetValueOrDefault("quiet", shipped.Quiet),
            Rest = periods.GetValueOrDefault("rest", shipped.Rest),
            Linger = periods.GetValueOrDefault("linger", shipped.Linger),
            Rescan = periods.GetValueOrDefault("rescan", shipped.Rescan),
            Retire = periods.GetValueOrDefault("retire", shipped.Retire),
        };
    }

#pragma warning disable VSTHRD002 // A module initializer cannot await, and the process ends right after.
    private static int Wait(Task<int> run) => run.GetAwaiter().GetResult();
#pragma warning restore VSTHRD002

    /// <summary>
    /// The recording's devices, each read the same but for <see cref="ReadAt"/>: its GPUs only when the host opens them itself.
    /// </summary>
    private sealed class RecordedDevices(bool gpus, TimeProvider time) : ISensorSource
    {
        private readonly RawSensor[] _own = [.. Recorded.Sensors.Where(sensor => gpus || !IsGpu(sensor))];

        public Task<Snapshot> ReadAsync(CancellationToken stop) =>
            Task.FromResult(new Snapshot([.. _own, new RawSensor(ClockId, "Test", "Host", "Clock", "Read at", time.GetTimestamp())]));

        public void Dispose()
        {
        }
    }
}
