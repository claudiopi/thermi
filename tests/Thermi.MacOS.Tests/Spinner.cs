using System.Diagnostics;
using System.Globalization;

namespace Thermi.MacOS.Tests;

/// <summary>
/// A program of the test's own that spins one core and runs a child, for the busiest processes: the tests' own program
/// copied as <see cref="Program"/>, a program no other on the Mac is. A shell of the session's starts the child, the tests'
/// own program waiting, and then becomes the spinner, which is so the child's parent. Each "spin" it reads, it answers once
/// it has used one more second of CPU.
/// </summary>
internal sealed class Spinner : IDisposable
{
    /// <summary>Its program's name, as a row of the busiest names it.</summary>
    public const string Program = "busiest-spinner";

    /// <summary>What the tests' own program takes to spin, with its child's id, which it says first.</summary>
    public const string Spin = "--busiest-spin";

    /// <summary>What the tests' own program takes to wait until it is ended, as the spinner's child.</summary>
    public const string Wait = "--busiest-wait";

    private readonly SessionProcess _process;
    private readonly Process _child;

    private Spinner(SessionProcess process, Process child)
    {
        _process = process;
        _child = child;
    }

    public int Id => _process.Id;

    /// <summary>The process it started, which waits as long as it runs.</summary>
    public int Child => _child.Id;

    public static async Task<Spinner> StartAsync(OwnSession session, CancellationToken cancel)
    {
        var tests = Built.Program("Thermi.MacOS.Tests");
        var copy = Built.Program(Program);

        // A new file, as a Mac kills a signed program written over where it ran before.
        File.Delete(copy);
        File.Copy(tests, copy);
        var process = session.Start("/bin/sh", ["-c", $"\"$1\" {Wait} > /dev/null 2>&1 & exec \"$0\" {Spin} \"$!\"", copy, tests]);
        var child = Process.GetProcessById(int.Parse(await process.ReadyAsync(cancel).ConfigureAwait(false), CultureInfo.InvariantCulture));
        return new Spinner(process, child);
    }

    /// <summary>Returns once the spinner has used a second of CPU more than when it was asked, however long that takes.</summary>
    public async Task SpinASecondAsync(CancellationToken cancel)
    {
        await _process.Input.WriteLineAsync("spin".AsMemory(), cancel).ConfigureAwait(false);
        _ = await _process.Out.ReadLineAsync(cancel).ConfigureAwait(false) ?? throw new InvalidOperationException("The spinner ended.");
    }

    /// <summary>It and its child ended, bounded.</summary>
    public async Task EndedAsync(CancellationToken cancel)
    {
        await _process.WaitForExitAsync(cancel).ConfigureAwait(false);
        await _child.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel).ConfigureAwait(false);
    }

    // The child no longer is the session's once the spinner ended without it, so the session would leave it running.
    public void Dispose()
    {
        if (!_child.HasExited)
        {
            _child.Kill();
        }

        _child.Dispose();
    }

    /// <summary>The spinner, in the tests' own program: it says its child's id, then spins a second for each line it reads.</summary>
    public static async Task<int> SpinAsync(string child)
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
        await Console.Out.WriteLineAsync(child).ConfigureAwait(false);
        while (await Console.In.ReadLineAsync().ConfigureAwait(false) is not null)
        {
            Interlocked.Exchange(ref until, (Environment.CpuUsage.TotalTime + TimeSpan.FromSeconds(1)).Ticks);
            await spun.WaitAsync().ConfigureAwait(false);
            await Console.Out.WriteLineAsync("spun").ConfigureAwait(false);
        }

        Volatile.Write(ref spinning, false);
        core.Join();
        return 0;
    }

    /// <summary>The spinner's child, in the tests' own program: it waits until it is ended.</summary>
    public static async Task<int> WaitAsync()
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System).ConfigureAwait(false);
        return 0;
    }
}
