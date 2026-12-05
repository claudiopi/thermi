using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Thermi.App.Overlay;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Overlay;

namespace Thermi.MacOS.Updates;

/// <summary>
/// The overlay's side of an update on a Mac (docs/adr/0036-mac-updates-that-go-back.md): once the service swapped another
/// app in under it, it hands over to that one at its quiet moment, as spec 004's R14 has it: no settings window and no
/// press on an overlay, and three minutes with no input, the screen locked or every overlay hidden, which the Mac tells a
/// program with no permission. launchd's agent asks launchd to start its program again, which ends this one as at logout;
/// a shell's overlay, as the tests' and <c>--trace</c>'s, ends and starts the program in place itself.
/// </summary>
internal sealed partial class OverlayUpdates
{
    // launchd's job name, which it gives the agents it starts.
    private const string LaunchdJob = "XPC_SERVICE_NAME";

    // kCGAnyInputEventType: the last input of any kind, a key, the pointer or a scroll.
    private const CGEventType AnyInput = (CGEventType)uint.MaxValue;

    private readonly AppInPlace _app;
    private readonly OverlayHandOver _handOver;
    private readonly ILogger _log;

    // Whether this process starts the program in place as it ends, which launchd does for its agent.
    private bool _startsSuccessor;

    public OverlayUpdates(TimeProvider time, ILogger log)
    {
        _app = AppInPlace.OfThisProcess(time);
        _log = log;
        _handOver = new OverlayHandOver(() => _app.SinceSwap, () => (SinceInput(), WindowServer.Locked()), HandOver, log);
    }


    /// <summary>The overlay's second, on AppKit's thread, with what holds its hand-over back.</summary>
    public void Tick(bool windowOpen, bool pressed, bool allHidden) => _handOver.Tick(windowOpen, pressed, allHidden);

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
            NotHandedOver(_log, _app.Program, ex.Message);
        }
    }

    /// <summary>
    /// Asks launchd to start the overlay's agent again, from the app in place: it ends the agent's overlay with SIGTERM,
    /// which ends it as Exit thermi does, and starts one where none runs. Why it could not, or null.
    /// </summary>
    public static async Task<string?> RestartAgentAsync()
    {
        try
        {
            var (exit, said) = await Launchctl.RunAsync(["kickstart", "-k", $"{Launchctl.GuiDomain}/{LaunchAgents.OverlayLabel}"], CancellationToken.None);
            return exit == 0 ? null : said.Trim();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return ex.Message;
        }
    }

    private static TimeSpan SinceInput() =>
        TimeSpan.FromSeconds(CGEventSource.GetSecondsSinceLastEventType(CGEventSourceStateID.HidSystem, AnyInput));

    private void HandOver()
    {
        if (Environment.GetEnvironmentVariable(LaunchdJob) == LaunchAgents.OverlayLabel)
        {
            _ = HandOverAgentAsync();
            return;
        }

        _startsSuccessor = true;
        OverlayHost.Stop();
    }

    private async Task HandOverAgentAsync()
    {
        if (await RestartAgentAsync() is { } why)
        {
            NotHandedOver(_log, LaunchAgents.OverlayLabel, why);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "thermi could not hand over to {Program}, and runs on from the app swapped away: {Said}")]
    private static partial void NotHandedOver(ILogger logger, string program, string said);
}
