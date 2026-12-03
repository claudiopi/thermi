using System.Diagnostics;
using System.Globalization;
using Thermi.MacOS.Cli.Native;

namespace Thermi.MacOS.Cli.Agents;

/// <summary>
/// The person's <c>launchctl</c>, by its full path and never one found on the PATH. <c>thermi-cli</c> only asks it;
/// <c>thermi register</c> also loads the agents with it.
/// </summary>
internal static class Launchctl
{
    private const string Tool = "/bin/launchctl";

    /// <summary>The person's graphical session's domain, the overlay's, which exists only while they are signed in at the screen.</summary>
    public static string GuiDomain => string.Create(CultureInfo.InvariantCulture, $"gui/{User.Id}");

    /// <summary>The domain the person's SSH sessions share with their desktop, the service's.</summary>
    public static string UserDomain => string.Create(CultureInfo.InvariantCulture, $"user/{User.Id}");

    public static async Task<bool> HoldsAsync(string target, CancellationToken cancel) => (await RunAsync(["print", target], cancel)).Exit == 0;

    /// <summary>Whether launchd runs a process for <paramref name="target"/> now, as <c>launchctl print</c> says its pid.</summary>
    public static async Task<bool> RunsAsync(string target, CancellationToken cancel) =>
        await RunAsync(["print", target], cancel) is (0, var printed)
        && printed.Split('\n').Any(line => line.TrimStart().StartsWith("pid = ", StringComparison.Ordinal));

    /// <summary>Its exit code, and what it said on both streams together.</summary>
    public static async Task<(int Exit, string Said)> RunAsync(IEnumerable<string> args, CancellationToken cancel)
    {
        // Its input is none of thermi-cli's, which the MCP server reads its requests from.
        var start = new ProcessStartInfo(Tool)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var launchctl = Process.Start(start) ?? throw new InvalidOperationException("launchctl did not start.");
        launchctl.StandardInput.Close();
        var output = launchctl.StandardOutput.ReadToEndAsync(cancel);
        var error = launchctl.StandardError.ReadToEndAsync(cancel);
        try
        {
            await launchctl.WaitForExitAsync(cancel);
            return (launchctl.ExitCode, await output + await error);
        }
        catch (OperationCanceledException)
        {
            // A launchctl left running would outlive thermi-cli.
            launchctl.Kill();
            throw;
        }
    }
}
