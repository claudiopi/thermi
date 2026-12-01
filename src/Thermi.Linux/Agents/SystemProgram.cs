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
        if (Started(program, args) is not { } process)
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

    /// <summary>
    /// The program's exit code, as <see cref="RunAsync"/> waits for it, and what it wrote on stderr, its stdout copied to
    /// <paramref name="to"/> as it comes. Past <paramref name="most"/> bytes it is ended, and counts as done: the rest is not
    /// wanted, and never written.
    /// </summary>
    public static async Task<(int Exit, string Error)> CopyAsync(
        string program, IReadOnlyList<string> args, Stream to, long most, CancellationToken cancel)
    {
        if (Started(program, args) is not { } process)
        {
            return (-1, "");
        }

        using (process)
        {
            var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
            long copied;
            try
            {
                copied = await CopiedAsync(process.StandardOutput.BaseStream, to, most, cancel);
                if (copied >= most)
                {
                    process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync(cancel);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                await error;
                throw;
            }

            return (copied >= most ? 0 : process.ExitCode, await error);
        }
    }

    private static async Task<long> CopiedAsync(Stream from, Stream to, long most, CancellationToken cancel)
    {
        var buffer = new byte[81920];
        long copied = 0;
        while (copied < most && await from.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, most - copied)), cancel) is > 0 and var read)
        {
            await to.WriteAsync(buffer.AsMemory(0, read), cancel);
            copied += read;
        }

        return copied;
    }

    private static Process? Started(string program, IReadOnlyList<string> args)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(program, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
        }
        catch (Win32Exception)
        {
            return null;
        }
    }
}
