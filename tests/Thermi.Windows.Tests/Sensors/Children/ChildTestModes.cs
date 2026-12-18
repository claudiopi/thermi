extern alias sensors;

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using sensors::Thermi.Sensors.Windows.Children;
using sensors::Thermi.Sensors.Windows.Logging;
using sensors::Thermi.Sensors.Windows.Service;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Windows.Win32;
using Windows.Win32.Foundation;
using Thermi.Windows.Tests.Logging;

namespace Thermi.Windows.Tests.Sensors.Children;

/// <summary>
/// The test assembly started again as a sensor host or as one of its children, for spec 011's and 013's tests, before xunit
/// starts. As a host (<see cref="HostVariable"/>) it runs <c>thermi-sensors</c>' own <c>--console</c> or <c>--user</c> above
/// normal, as the service runs, on a recording's devices but those its children read (<see cref="ChildrenVariable"/>), and
/// starts its children through the real starter: this assembly again, with <see cref="ChildArgument"/> and the kind. As one
/// of those it runs a child's own startup and writes the recording's devices of its kind only as its test signals
/// (<see cref="SignalledChild"/>). As a driver it starts a child alone, shows its lines and closes its pipe when told, for a
/// test that looks at that process from outside; as "library" it reads the host's own library once and shows what it read.
/// </summary>
internal static class ChildTestModes
{
    public const string HostVariable = "THERMI_TEST_CHILD_HOST";

    public const string PeriodsVariable = "THERMI_TEST_CHILD_PERIODS";

    public const string LogVariable = "THERMI_TEST_CHILD_LOG";

    public const string SignalsVariable = "THERMI_TEST_CHILD_SIGNALS";

    /// <summary>The kinds of children a test's host starts, "gpus" or "cpu gpus"; the host reads the others' devices itself.</summary>
    public const string ChildrenVariable = "THERMI_TEST_CHILDREN";

    /// <summary>The recording the host and its children replay, as <see cref="TestRecordings"/> names it.</summary>
    public const string RecordingVariable = "THERMI_TEST_CHILD_RECORDING";

    /// <summary>
    /// The signals each kind of child takes as it starts, before any its test sends, "gpus:free cpu:line", or only the nth
    /// child of a kind, "gpus.2:hush+4", a "+" for a signal's space.
    /// </summary>
    public const string FirstVariable = "THERMI_TEST_CHILD_FIRST";

    public const string ChildArgument = "--thermi-test-child";

    /// <summary>The name of an inheritable event the driver holds, and its handle's value, which no child may inherit.</summary>
    public const string HeldVariable = "THERMI_TEST_CHILD_HELD";

    private const string ClockId = "/test/clock";

    public static string Exe => Path.Combine(AppContext.BaseDirectory, "Thermi.Windows.Tests.exe");

    /// <summary>The recording this process replays.</summary>
    public static Snapshot Recorded =>
        TestRecordings.Read(Environment.GetEnvironmentVariable(RecordingVariable) is { Length: > 0 } name ? name : TestRecordings.Admin);

    public static bool IsGpu(RawSensor sensor) => sensor.HardwareType.StartsWith("Gpu", StringComparison.Ordinal);

    public static bool IsCpu(RawSensor sensor) => sensor.HardwareType == "Cpu";

    /// <summary>Whether a sensor is a device of <paramref name="kind"/>, "cpu" or "gpus".</summary>
    public static bool Of(string kind, RawSensor sensor) => kind == "cpu" ? IsCpu(sensor) : IsGpu(sensor);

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
    private static bool InDefaultContext() => AssemblyLoadContext.GetLoadContext(typeof(ChildTestModes).Assembly) == AssemblyLoadContext.Default;

    // Run from a second copy of this assembly: while the initializer runs, any other thread that enters this assembly's code
    // waits for it to end, and a host's and a child's reads, timers and pipes call back on threads of their own. The copy's
    // context loads every other assembly from the default one, so it shares thermi's types.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int InCopy(string mode)
    {
        var copy = new AssemblyLoadContext("thermi's test modes").LoadFromAssemblyPath(typeof(ChildTestModes).Assembly.Location);
        var run = copy.GetType(typeof(ChildTestModes).FullName!, throwOnError: true)!.GetMethod(mode, BindingFlags.NonPublic | BindingFlags.Static)!;
        return (int)run.Invoke(null, [])!;
    }

    // Apart, so that compiling the initializer loads no thermi type: coverlet leaves out every assembly the test
    // process has loaded before it instruments them, and would measure none of thermi.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Child()
    {
        ChildRun.LoadLibrariesSafely();
        var signals = Environment.GetEnvironmentVariable(SignalsVariable)!;
        var kind = Environment.GetCommandLineArgs().SkipWhile(arg => arg != ChildArgument).Skip(1).First();
        IChildSource Open()
        {
            return new SignalledChild(signals, kind);
        }

        var mode = kind == "cpu" ? "--cpu" : "--gpus";
        return Wait(sensors::Thermi.Sensors.Windows.Program.RunAsync([mode], Setup(false) with { OpenGpus = Open, OpenCpu = Open }, CancellationToken.None));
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

        if (mode == "library")
        {
            return Wait(ChildTestLibrary.ReadAsync());
        }

        var (args, pipe) = mode.Split(' ') is [var kind, var name]
            ? (kind == "user" ? "--user" : "--console", name)
            : throw new InvalidOperationException($"No test host mode {mode}.");
        var children = (Environment.GetEnvironmentVariable(ChildrenVariable) ?? "gpus").Split(' ');
        var periods = Environment.GetEnvironmentVariable(PeriodsVariable) ?? "";
        var environment = Setup(children.Contains("cpu")) with
        {
            PipeName = pipe,
            UserLog = Environment.GetEnvironmentVariable(LogVariable) ?? "",
            Gpus = Command(ChildCommand.Gpus, "gpus", periods),
            Cpu = children.Contains("cpu") ? Command(ChildCommand.Cpu, "cpu", periods) : null,
        };
        return Wait(sensors::Thermi.Sensors.Windows.Program.RunAsync([args], environment, CancellationToken.None));
    }

    // A child started alone, "<kind> <exe>", its lines shown as they come and its exit once its pipe closed, as standard
    // input says.
    private static int Drive(string given)
    {
        var (kind, exe) = given.Split(' ', 2) is [var named, var path] ? (named, path) : throw new InvalidOperationException($"No driven child {given}.");
        using var held = Held();
        string[] arguments = exe == Exe ? [ChildArgument, kind] : [kind == "cpu" ? "--cpu" : "--gpus"];
        var start = ChildProcess.Starter(exe, arguments, kind == "cpu" ? ChildKind.Cpu : ChildKind.Gpus);
        using var child = start((_, line) => Console.WriteLine(LineText(line)), _ => Console.WriteLine("dropped"));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"child {child.Id}"));
        if (Console.ReadLine() == "close")
        {
            child.Close();
            SpinWait.SpinUntil(() => child.Exit is not null, TimeSpan.FromSeconds(30));

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"exit {child.Exit}"));
        }

        return 0;
    }

    public static string LineText(ChildLine line)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        ChildLines.WriteLine(line, buffer);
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

    // The host reads the recording's devices but those of the kinds its children read.
    private static SensorHostEnvironment Setup(bool cpuChild) =>
        new(
            (_, _, _, all) => new RecordedDevices(all, cpuChild, TimeProvider.System),
            TimeProvider.System,
            Console.Out,
            Console.Out,
            new TerminalLog(Console.Out))
        {
            Machine = LogPc.Nowhere,
        };

    // "firstWait=2;cpu.quiet=10;...", in seconds, each a period of ChildPeriods, the GPUs' bare and the CPU's after "cpu.";
    // the rest as shipped.
    private static ChildCommand Command(ChildCommand shipped, string kind, string given)
    {
        var prefix = kind == "cpu" ? "cpu." : "";
        var periods = given.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(each => each.Split('='))
            .Where(each => kind == "cpu" ? each[0].StartsWith(prefix, StringComparison.Ordinal) : !each[0].Contains('.', StringComparison.Ordinal))
            .ToDictionary(
                each => each[0][prefix.Length..], each => TimeSpan.FromSeconds(double.Parse(each[1], CultureInfo.InvariantCulture)), StringComparer.Ordinal);
        var own = shipped.Periods;
        return new ChildCommand(shipped.Kind, shipped.Name, Exe, [ChildArgument, kind])
        {
            Periods = own with
            {
                FirstWait = periods.GetValueOrDefault("firstWait", own.FirstWait),
                FirstLine = periods.GetValueOrDefault("firstLine", own.FirstLine),
                Quiet = periods.GetValueOrDefault("quiet", own.Quiet),
                Rest = periods.GetValueOrDefault("rest", own.Rest),
                Linger = periods.GetValueOrDefault("linger", own.Linger),
                Rescan = periods.TryGetValue("rescan", out var rescan) ? rescan : own.Rescan,
                Retire = periods.GetValueOrDefault("retire", own.Retire),
                StillThere = periods.GetValueOrDefault("stillThere", own.StillThere),
                Tick = periods.GetValueOrDefault("tick", own.Tick),
            },
        };
    }

#pragma warning disable VSTHRD002 // A module initializer cannot await, and the process ends right after.
    private static int Wait(Task<int> run) => run.GetAwaiter().GetResult();
#pragma warning restore VSTHRD002

    /// <summary>
    /// The recording's devices, each read the same but for <see cref="ReadAt"/>: its CPU and GPUs only when the host opens
    /// them itself, as a dump does, or, for its CPU, when it starts no CPU's child.
    /// </summary>
    private sealed class RecordedDevices(bool all, bool cpuChild, TimeProvider time) : ISensorSource
    {
        private readonly RawSensor[] _own = [.. Recorded.Sensors.Where(sensor => all || !(IsGpu(sensor) || (cpuChild && IsCpu(sensor))))];

        public Task<Snapshot> ReadAsync(CancellationToken stop) =>
            Task.FromResult(new Snapshot([.. _own, new RawSensor(ClockId, "Test", "Host", "Clock", "Read at", time.GetTimestamp())]));

        public void Dispose()
        {
        }
    }
}
