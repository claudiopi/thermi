using System.ComponentModel;
using System.Diagnostics;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>What a program the updater ran answered: its exit code, -1 when it did not start or ran too long, and its last lines.</summary>
internal sealed record Ran(int Exit, string Out, string Error)
{
    /// <summary>Whether it gave no verdict, which running it again may change.</summary>
    public bool Unanswered => Exit < 0;

    /// <summary>Its last line on stdout, or else on stderr, where every release's <c>thermi-cli</c> up to 0.10.0 says its version.</summary>
    public string Answer => Out.Length > 0 ? Out : Error;
}

/// <summary>A program the updater runs and waits for, bounded so none holds the service, and ended with it.</summary>
internal static class Programs
{
    public static async Task<Ran> RunAsync(string program, IEnumerable<string> arguments, TimeSpan bound, TimeProvider time, CancellationToken stop)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var timeout = new CancellationTokenSource(bound, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, stop);
        Process? process;
        try
        {
            process = Process.Start(start);
        }
        catch (Win32Exception ex)
        {
            return new Ran(-1, "", ex.Message);
        }

        using (process)
        {
            if (process is null)
            {
                return new Ran(-1, "", $"{program} did not start");
            }

            var output = process.StandardOutput.ReadToEndAsync(either.Token);
            var error = process.StandardError.ReadToEndAsync(either.Token);
            try
            {
                await process.WaitForExitAsync(either.Token);
                return new Ran(process.ExitCode, LastLine(await output), LastLine(await error));
            }
            catch (OperationCanceledException)
            {
                return Ended(process, program, stop);
            }
        }
    }

    // Stopped or past its bound, it ends with the check, so none writes into a stage the check deletes.
    private static Ran Ended(Process process, string program, CancellationToken stop)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
        {
            // It ended on its own meanwhile, or cannot be ended, which the check cannot change.
        }

        stop.ThrowIfCancellationRequested();
        return new Ran(-1, "", $"{program} ran too long");
    }

    private static string LastLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";
}
