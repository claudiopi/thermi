using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Thermi.Windows.Tests.Processes;

/// <summary>
/// A program of the test's own that spins one core and runs a child, for the busiest processes: the test assembly copied
/// as <see cref="Program"/>, a program no other on the PC is, started unelevated on a desktop of its own; with
/// <see cref="DesktopVariable"/> set it starts Windows' <c>sort</c> there, which waits on its input until its parent is
/// gone, and spins a thread before xunit starts. Each "spin" it reads, it answers once it has used one more second of CPU.
/// </summary>
internal sealed class Spinner : IDisposable
{
    /// <summary>Its program's name, as a row of the busiest names it.</summary>
    public const string Program = "busiest-spinner";

    private const string DesktopVariable = "THERMI_TEST_SPINNER_DESKTOP";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly SafeHandle _desktop;
    private readonly DesktopProcess _process;
    private readonly Process _child;

    public Spinner()
    {
        var desktop = "thermi-test-" + Guid.NewGuid().ToString("N");
        _desktop = TestWindows.NewDesktop(desktop);
        var exe = Path.Combine(AppContext.BaseDirectory, Program + ".exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Thermi.Windows.Tests.exe"), exe, overwrite: true);
        var variables = new Dictionary<string, string>(StringComparer.Ordinal) { [DesktopVariable] = desktop };
        _process = DesktopProcess.Start(exe, [], variables, desktop, talks: true, unelevated: true);
        Child = int.Parse(Answer("its child's id"), CultureInfo.InvariantCulture);

        // Its handle held from now, so the child's end is waited on, never another process given its id since.
        _child = Process.GetProcessById(Child);
        _ = _child.SafeHandle;
    }

    public int Id => _process.Id;

    /// <summary>The process it started, which waits as long as it runs.</summary>
    public int Child { get; }

    /// <summary>Returns once the spinner has used a second of CPU more than when it was asked, however long that takes.</summary>
    public void SpinASecond()
    {
        _process.Input.WriteLine("spin");
        _ = Answer("a second spun");
    }

    /// <summary>Whether it and its child both ended within <paramref name="patience"/>, on the real clock, which only bounds a hang.</summary>
    public bool Ended(TimeSpan patience) => _process.WaitForExit(patience) && _child.WaitForExit(patience);

    public void Dispose()
    {
        _process.Input.Close();
        _process.WaitForExit(Patience);
        _process.Dispose();
        _child.Dispose();
        _desktop.Dispose();
    }

    // A plain read; a line that never comes ends the spinner, and the read with it.
    private string Answer(string what)
    {
        var late = false;
        using (TimeProvider.System.CreateTimer(_ => { late = true; _process.Kill(); }, null, Patience, Timeout.InfiniteTimeSpan))
        {
            if (_process.Output.ReadLine() is { } line)
            {
                return line;
            }
        }

        throw late
            ? new TimeoutException($"The spinner gave no {what} in {Patience.TotalSeconds:n0} s.")
            : new InvalidOperationException("The spinner ended.");
    }

#pragma warning disable CA2255 // The one way to run before xunit's entry point, in the test assembly's own process only.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void SpinIfAsked()
    {
        if (Environment.GetEnvironmentVariable(DesktopVariable) is not { } desktop)
        {
            return;
        }

        Spin(desktop);
#pragma warning disable RS0030 // Ends the spinner before xunit's entry point would run the tests in it.
        Environment.Exit(0);
#pragma warning restore RS0030
    }

    // Apart, so that compiling the initializer loads no thermi type: coverlet leaves out every assembly the test
    // process has loaded before it instruments them, and would measure none of thermi.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Spin(string desktop)
    {
        using var child = DesktopProcess.Start(Path.Combine(Environment.SystemDirectory, "sort.exe"), [], desktop: desktop);
        using var spun = new SemaphoreSlim(0);
        var until = long.MaxValue;
        var spinning = true;
        var core = new Thread(() =>
        {
            while (Volatile.Read(ref spinning))
            {
                Thread.SpinWait(1000);
                if (Environment.CpuUsage.TotalTime.Ticks >= Interlocked.Read(ref until))
                {
                    Interlocked.Exchange(ref until, long.MaxValue);
                    spun.Release();
                }
            }
        })
        { IsBackground = true };
        core.Start();
        Console.WriteLine(child.Id.ToString(CultureInfo.InvariantCulture));
        while (Console.ReadLine() is not null)
        {
            Interlocked.Exchange(ref until, (Environment.CpuUsage.TotalTime + TimeSpan.FromSeconds(1)).Ticks);
            spun.Wait();
            Console.WriteLine("spun");
        }

        Volatile.Write(ref spinning, false);
        core.Join();
    }
}
