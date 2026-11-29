using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Logging;

namespace Thermi.MacOS.Agents;

/// <summary>
/// thermi's app opened from the Finder, the Dock, Launchpad, Spotlight or <c>open</c>: it registers as <c>thermi register</c>
/// does where its agents are missing, unloaded or written for another copy, has launchd start the overlay's agent and ends.
/// The overlay is always the agent's, which launchd starts again after a crash (docs/adr/0021-macos.md): one of this
/// process's own would leave the agent's to find the lock held and end with 0, which launchd takes for Exit thermi. It runs
/// before AppKit starts, so it needs no window server.
/// </summary>
internal static class FirstStart
{
    // launchd's job name: an agent's label, or "application." and the bundle id for an app Launch Services opened.
    private const string LaunchdJob = "XPC_SERVICE_NAME";

    /// <summary>
    /// Whether Launch Services opened thermi's app; a shell's <c>thermi</c>, as the tests' and <c>--trace</c> runs, runs the
    /// overlay itself.
    /// </summary>
    public static bool OpenedAsApp =>
        Environment.GetEnvironmentVariable(LaunchdJob) is { } job
        && job.StartsWith($"application.{NSBundle.MainBundle.BundleIdentifier}.", StringComparison.Ordinal);

    /// <summary>
    /// Whether the app runs from where it will not stay: the mounted <c>.dmg</c>, or the copy Gatekeeper translocates a
    /// quarantined app to where it was downloaded. Agents written for it would start nothing once it is gone, so it registers
    /// none and runs the overlay itself.
    /// </summary>
    public static bool Passing =>
        Environment.ProcessPath is { } path
        && (path.StartsWith("/Volumes/", StringComparison.Ordinal) || path.Contains("/AppTranslocation/", StringComparison.Ordinal));

    /// <summary>
    /// 0 where the agent's overlay started or was running. Where launchd starts no agent (Login Items turned off) or the agents
    /// cannot be written, thermi starts again as a program of its own and this process waits for it, so Launch Services' job
    /// ends with it.
    /// </summary>
    public static async Task<int> LeaveToAgentAsync(TimeProvider time, CancellationToken cancel)
    {
        using var logs = ThermiLog.Create(ThermiLog.OverlayPath, time, trace: false);
        var log = logs.CreateLogger("thermi");
        return await ThermiLog.RunLoggedAsync(log, async () =>
        {
            string said;
            try
            {
                await RegisterWhereNeededAsync(log, time, cancel);
                int started;
                (started, said) = await Launchctl.RunAsync(["kickstart", $"{Launchctl.GuiDomain}/{LaunchAgents.OverlayLabel}"], cancel);
                if (started == 0)
                {
                    return 0;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                said = ex.Message;
            }

            var why = said.Trim();
            log.RunsAlone(why);
            return await RunAloneAsync(cancel);
        });
    }

    // launchd holds an agent for each plist at login, but not after a bootout by hand or a load it refused.
    private static async Task RegisterWhereNeededAsync(ILogger log, TimeProvider time, CancellationToken cancel)
    {
        if (LaunchAgents.Current
            && await Launchctl.HoldsAsync($"{Launchctl.UserDomain}/{LaunchAgents.ServiceLabel}", cancel)
            && await Launchctl.HoldsAsync($"{Launchctl.GuiDomain}/{LaunchAgents.OverlayLabel}", cancel))
        {
            return;
        }

        using var said = new StringWriter(CultureInfo.InvariantCulture);
        var registered = await Registration.RegisterAsync(Registration.KeptOpenAtLogin, said, time, cancel);
        var answered = said.ToString().Trim();
        log.Registered(Environment.ProcessPath ?? "", registered, answered);
    }

    // thermi again with no job's name, so it takes itself for a shell's, which runs the overlay.
    private static async Task<int> RunAloneAsync(CancellationToken cancel)
    {
        var alone = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        alone.Environment.Remove(LaunchdJob);
        using var overlay = Process.Start(alone) ?? throw new InvalidOperationException("thermi did not start again.");
        await overlay.WaitForExitAsync(cancel);
        return overlay.ExitCode;
    }
}
