using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.App.Logging;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Link;
using Thermi.MacOS.Logging;
using Thermi.MacOS.Window;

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

    // How long an overlay launchd runs may take to listen on its link, as one that starts at login with the Mac busy.
    private static readonly TimeSpan Starting = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan Retry = TimeSpan.FromMilliseconds(100);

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
    public static bool Passing => CliLink.Passing(Environment.ProcessPath);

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
                if (await HandedToStartingAsync(time, cancel))
                {
                    log.HandedToStarting();
                    return 0;
                }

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

    // The person's open, for the window, to an overlay launchd runs that does not listen on its link yet, as one starting: Launch
    // Services opens this copy where that one has not told it it runs, which would reopen it, and the open waits for it.
    private static async Task<bool> HandedToStartingAsync(TimeProvider time, CancellationToken cancel)
    {
        if (!await Launchctl.RunsAsync($"{Launchctl.GuiDomain}/{LaunchAgents.OverlayLabel}", cancel))
        {
            return false;
        }

        for (var waited = TimeSpan.Zero; waited < Starting; waited += Retry)
        {
            if (LinkSockets.Hand(LinkSockets.OverlayPath, []))
            {
                return true;
            }

            await Task.Delay(Retry, time, cancel);
        }

        return false;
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
