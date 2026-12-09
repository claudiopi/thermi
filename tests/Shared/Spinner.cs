using System.Diagnostics;

namespace Thermi.Tests.Shared;

/// <summary>
/// A program of the test's own that spins one core and runs a child, for the busiest processes on Linux and a Mac: the
/// tests' own program copied as <see cref="Program"/>, a program no other on the PC is, which a shell of the session's
/// starts after its child, becoming the spinner, so the child's parent. Each OS's tests start it their own way. Each
/// "spin" it reads, it answers once it has used one more second of CPU. Its child is held from its start, so its end is
/// waited on, never another process given its id since.
/// </summary>
internal sealed class Spinner(SessionProcess process, Process child) : IDisposable
{
    /// <summary>Its program's name, as a row of the busiest names it.</summary>
    public const string Program = "busiest-spinner";

    /// <summary>What the tests' own program takes to spin, with its child's id, which it says first.</summary>
    public const string Spin = "--busiest-spin";

    private readonly SessionProcess _process = process;
    private readonly Process _child = child;

    public int Id => _process.Id;

    /// <summary>The process it started, which waits as long as it runs.</summary>
    public int Child => _child.Id;

    /// <summary>Returns once the spinner has used a second of CPU more than when it was asked, however long that takes.</summary>
    public async Task SpinASecondAsync(CancellationToken cancel)
    {
        await _process.Input.WriteLineAsync("spin".AsMemory(), cancel).ConfigureAwait(false);
        await _process.Input.FlushAsync(cancel).ConfigureAwait(false);
        _ = await _process.Out.ReadLineAsync(cancel).ConfigureAwait(false) ?? throw new InvalidOperationException("The spinner ended.");
    }

    /// <summary>It and its child ended, bounded, failing with which did not.</summary>
    public async Task EndedAsync(CancellationToken cancel)
    {
        await _process.WaitForExitAsync(cancel).ConfigureAwait(false);
        try
        {
            await _child.WaitForExitAsync(cancel).WaitAsync(Bound.End, TimeProvider.System, cancel).ConfigureAwait(false);
        }
        catch (TimeoutException late)
        {
            throw new TimeoutException($"The spinner's child, of pid {_child.Id}, did not end in {Bound.End.TotalSeconds:0} s.", late);
        }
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
    public static int Run(string child)
    {
        Console.WriteLine(child);
        SpinLoop.Run(Console.In, Console.Out);
        return 0;
    }
}
