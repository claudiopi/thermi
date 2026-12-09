using System.Diagnostics;
using System.Globalization;

namespace Thermi.MacOS.Tests;

/// <summary>The busiest processes' <see cref="Spinner"/> on a Mac, whose child is the tests' own program, waiting.</summary>
internal static class SpinnerStart
{
    /// <summary>What the tests' own program takes to wait until it is ended, as the spinner's child.</summary>
    public const string Wait = "--busiest-wait";

    /// <summary>The spinner, once it says its child, in the session.</summary>
    public static async Task<Spinner> StartSpinnerAsync(this OwnSession session, CancellationToken cancel)
    {
        var tests = Built.Program("Thermi.MacOS.Tests");
        var copy = Built.Program(Spinner.Program);

        // A new file, as a Mac kills a signed program written over where it ran before.
        File.Delete(copy);
        File.Copy(tests, copy);
        var process = session.Start("/bin/sh", ["-c", $"\"$1\" {Wait} > /dev/null 2>&1 & exec \"$0\" {Spinner.Spin} \"$!\"", copy, tests]);
        var child = Process.GetProcessById(int.Parse(await process.ReadyAsync(cancel).ConfigureAwait(false), CultureInfo.InvariantCulture));
        return new Spinner(process, child);
    }

    /// <summary>The spinner's child, in the tests' own program: it waits until it is ended.</summary>
    public static async Task<int> WaitAsync()
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System).ConfigureAwait(false);
        return 0;
    }
}
