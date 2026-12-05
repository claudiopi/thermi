using System.Diagnostics;
using Thermi.Linux.Tests.Acceptance;

namespace Thermi.Linux.Tests.Processes;

/// <summary>
/// A program of the test's own that spins one core and runs a child, for the busiest processes: the tests' program copied
/// as <see cref="Program"/>, a program no other on the PC is, started in a session by a shell that first starts
/// <c>sleep</c>, which runs until it is ended, and then becomes the spinner, whose child it is. Each "spin" it reads, it
/// answers once it has used one more second of CPU.
/// </summary>
internal sealed class Spinner : IDisposable
{
    /// <summary>Its program's name, as a row of the busiest names it.</summary>
    public const string Program = "busiest-spinner";

    /// <summary>The tests' program, started with it, spins (<see cref="Run"/>).</summary>
    public const string Spin = "--spin";

    private readonly SessionProcess _process;

    // Held from its start, so its end is waited on, never another process given its id since.
    private readonly Process _child;

    private Spinner(SessionProcess process, Process child)
    {
        _process = process;
        _child = child;
    }

    public int Id => _process.Id;

    /// <summary>The process it started, which waits as long as it runs.</summary>
    public int Child => _child.Id;

    /// <summary>The spinner, once it spins, with its child.</summary>
    public static async Task<Spinner> StartAsync(OwnSession session, CancellationToken cancel)
    {
        var copy = Path.Combine(AppContext.BaseDirectory, Program);
        File.Copy(Built.Program("Thermi.Linux.Tests"), copy, overwrite: true);
        var shell = $"sleep infinity </dev/null >/dev/null 2>&1 & exec \"$0\" {Spin}";
        var process = await session.StartAsync("sh", ["-c", shell, copy], cancel: cancel);
        _ = await process.ReadyAsync(cancel);
        return new Spinner(process, Process.GetProcessById(ProcessTree.Under(process.Id).Single()));
    }

    /// <summary>Returns once the spinner has used a second of CPU more than when it was asked, however long that takes.</summary>
    public async Task SpinASecondAsync(CancellationToken cancel)
    {
        await _process.Input.WriteLineAsync("spin".AsMemory(), cancel);
        await _process.Input.FlushAsync(cancel);
        _ = await _process.Out.ReadLineAsync(cancel) ?? throw new InvalidOperationException("The spinner ended.");
    }

    /// <summary>Returns once it and its child both ended.</summary>
    public async Task EndedAsync(CancellationToken cancel)
    {
        await _process.WaitForExitAsync(cancel);
        try
        {
            await _child.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel);
        }
        catch (TimeoutException late)
        {
            throw new TimeoutException($"The spinner's child did not end in {Bound.End.TotalSeconds:0} s.", late);
        }
    }

    public void Dispose() => _child.Dispose();

    /// <summary>The tests' program as the spinner: it says it spins, then answers each line it reads once it spun a second more.</summary>
    public static int Run()
    {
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
        Console.WriteLine("spinning");
        while (Console.ReadLine() is not null)
        {
            Interlocked.Exchange(ref until, (Environment.CpuUsage.TotalTime + TimeSpan.FromSeconds(1)).Ticks);
            spun.Wait();
            Console.WriteLine("spun");
        }

        Volatile.Write(ref spinning, false);
        core.Join();
        return 0;
    }
}
