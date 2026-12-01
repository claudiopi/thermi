using System.ComponentModel;
using System.Diagnostics;

namespace Thermi.Linux.Agents;

/// <summary>
/// A program of the system's, run by its full path, never one found on the PATH, and waited for: its exit code, or -1 for
/// one that is not there; one still running as <c>cancel</c> fires is ended, and the wait cancelled. What it writes is read
/// as it comes, or one that writes more than a pipe holds would wait on thermi, and thermi on it, forever.
/// </summary>
internal static class SystemProgram
{
    public static async Task<int> RunAsync(string program, IReadOnlyList<string> args, CancellationToken cancel) =>
        (await ReadAsync(program, args, cancel)).Exit;

    /// <summary>The program's exit code, as <see cref="RunAsync"/> waits for it, and what it wrote on stdout and on stderr.</summary>
    public static async Task<(int Exit, string Out, string Error)> ReadAsync(string program, IReadOnlyList<string> args, CancellationToken cancel)
    {
        Process? process;
        try
        {
            process = Process.Start(new ProcessStartInfo(program, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
        }
        catch (Win32Exception)
        {
            return (-1, "", "");
        }

        if (process is null)
        {
            return (-1, "", "");
        }

        using (process)
        {
            var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
            var read = Task.WhenAll(output, error);
            try
            {
                await process.WaitForExitAsync(cancel);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                await read;
                throw;
            }

            await read;
            return (process.ExitCode, await output, await error);
        }
    }
}
