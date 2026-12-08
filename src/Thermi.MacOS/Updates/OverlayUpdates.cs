using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Overlay;

namespace Thermi.MacOS.Updates;

/// <summary>
/// The overlay's side of an update on a Mac (docs/adr/0036-mac-updates-that-go-back.md): once the service swapped another
/// app in under it, it hands over to that one at the first second no settings window is open and no press on an overlay
/// is under way, with no wait for the person to leave, as the swap stopped nothing and the new overlay shows the same.
/// launchd's agent asks launchd to start its program again, which ends this one as at logout; a shell's overlay, as the
/// tests' and <c>--trace</c>'s, ends and starts the program in place itself.
/// </summary>
internal sealed partial class OverlayUpdates(ILogger log)
{
    // launchd's job name, which it gives the agents it starts.
    private const string LaunchdJob = "XPC_SERVICE_NAME";

    private readonly AppInPlace _app = AppInPlace.OfThisProcess();
    private bool _handedOver;

    // Whether this process starts the program in place as it ends, which launchd does for its agent.
    private bool _startsSuccessor;

    /// <summary>Whether the service swapped another app in under this overlay, which it has not handed over to yet.</summary>
    public bool Waits => !_handedOver && _app.Swapped;

    /// <summary>The menus' Restart to update with no window open: the hand-over now, as the next second's would be.</summary>
    public void HandOverNow() => Tick(windowOpen: false, pressed: false);

    /// <summary>The overlay's second, on AppKit's thread, with whether a settings window or a press holds its hand-over back.</summary>
    public void Tick(bool windowOpen, bool pressed)
    {
        if (_handedOver || windowOpen || pressed || !_app.Swapped)
        {
            return;
        }

        _handedOver = true;
        HandingOver(log);
        HandOver();
    }

    /// <summary>
    /// Starts the program in place with this process's arguments, where this overlay ended to hand over to it, once it let
    /// go of what one overlay holds.
    /// </summary>
    public void StartSuccessor()
    {
        if (!_startsSuccessor)
        {
            return;
        }

        var start = new ProcessStartInfo(_app.Program) { UseShellExecute = false };
        foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
        {
            start.ArgumentList.Add(arg);
        }

        try
        {
            using var successor = Process.Start(start);
        }
        catch (Win32Exception ex)
        {
            NotHandedOver(log, _app.Program, ex.Message);
        }
    }

    /// <summary>
    /// Asks launchd to start the overlay's agent again, from the app in place: it ends the agent's overlay with SIGTERM,
    /// which ends it as Exit thermi does, and starts one where none runs; false where launchd refused.
    /// </summary>
    public static async Task<bool> RestartAgentAsync(ILogger log)
    {
        try
        {
            var (exit, said) = await Launchctl.RunAsync(["kickstart", "-k", $"{Launchctl.GuiDomain}/{LaunchAgents.OverlayLabel}"], CancellationToken.None);
            if (exit != 0)
            {
                NotHandedOver(log, LaunchAgents.OverlayLabel, said.Trim());
            }

            return exit == 0;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            NotHandedOver(log, LaunchAgents.OverlayLabel, ex.Message);
            return false;
        }
    }

    private void HandOver()
    {
        if (Environment.GetEnvironmentVariable(LaunchdJob) == LaunchAgents.OverlayLabel)
        {
            _ = RestartAgentAsync(log);
            return;
        }

        _startsSuccessor = true;
        OverlayHost.Stop();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The service swapped thermi's app: the overlay hands over to it now")]
    private static partial void HandingOver(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "thermi could not hand over to {Program}, and runs on from the app swapped away: {Said}")]
    private static partial void NotHandedOver(ILogger logger, string program, string said);
}
