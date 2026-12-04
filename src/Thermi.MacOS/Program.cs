using System.CommandLine;
using Thermi.App.Finder;
using Thermi.App.Gestures;
using Thermi.Cli.Commands;
using Thermi.MacOS.Agents;
using Thermi.MacOS.Cli.Native;
using Thermi.MacOS.Commands;
using Thermi.MacOS.Desktop;
using Thermi.MacOS.Link;
using Thermi.MacOS.Overlay;
using Thermi.MacOS.Window;

namespace Thermi.MacOS;

/// <summary>
/// <c>thermi</c> on macOS: the overlay, <c>thermi settings</c>, <c>thermi preview</c> and <c>thermi cpu-load</c>; and
/// <c>thermi register</c> and <c>thermi unregister</c>, which load and take out its agents before AppKit starts, so the
/// cask runs them over SSH too, where there is no window server; the app opened from the Finder registers as they do,
/// then leaves the overlay to its agent, but from the <c>.dmg</c> runs the overlay itself; opened while an overlay runs, it
/// asks it for the window. The agents' commands are <c>thermi-cli</c>'s, which loads no AppKit. Arguments that make no
/// sense, a start as root, and the overlay or the window over SSH or where no window server answers, say why on stderr and
/// exit with 2, before anything else runs.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var code = await RunAsync(args);
#if THERMI_MEASURED
        // In the tests' measured build alone (scripts/macos-coverage.ps1): .NET for macOS's host ends the process as Main
        // returns without ending the runtime, so coverlet, which writes what ran as the runtime ends, would write nothing.
#pragma warning disable RS0030 // Main's work is done and AppKit's loop has ended: what it banned this for is released.
        Environment.Exit(code);
#pragma warning restore RS0030
#endif
        return code;
    }

    private static async Task<int> RunAsync(string[] args)
    {
        var time = new MacClock();
        // Before anything writes a file: as root, as under sudo, each would be one the person can no longer change.
        if (User.Id == 0)
        {
            return await RefusedAsync("thermi: run it as yourself, without sudo: it never runs as root.");
        }

        if (await Registration.RunAsync(args, Console.Error, time, CancellationToken.None) is { } registered)
        {
            return registered;
        }

        var request = ThermiCommandLine.Parse(args, new Dictionary<Command, Func<ParseResult, IThermiRequest>>(), _ => [], door: false, out var errors);
        if (request is null)
        {
            foreach (var error in errors)
            {
                await Console.Error.WriteLineAsync(error);
            }

            return 2;
        }

        return request switch
        {
            BuiltInRequest builtIn => await builtIn.Parsed.InvokeAsync(),
            CpuLoadRequest cpu => await CpuLoad.RunAsync(cpu.Seconds, time),
            AgentRequest => await RefusedAsync("thermi: the agents' commands are thermi-cli's on a Mac."),
            PreviewRequest preview => await Preview.RunAsync(preview, time),
            OverlayRequest or SettingsRequest when NoScreen() =>
                await RefusedAsync("thermi: it starts only at the Mac's own screen, never over SSH: thermi-cli answers here."),
            // The app opened from the Finder while an overlay runs does what a plain start does while one runs.
            OverlayRequest when FirstStart.OpenedAsApp && LinkSockets.Hand(LinkSockets.OverlayPath, []) => 0,
            // thermi show and hide go to the overlay that runs; where none runs, nothing shows to hide, and hiding starts none.
            OverlayRequest { Ask: LaunchAsk.Show or LaunchAsk.Hide } when LinkSockets.Hand(LinkSockets.OverlayPath, args) => 0,
            OverlayRequest { Ask: LaunchAsk.Hide } => 0,
            OverlayRequest when FirstStart.OpenedAsApp && !FirstStart.Passing =>
                await FirstStart.LeaveToAgentAsync(time, CancellationToken.None),
            // AppKit's main thread runs the overlay and the window from here, before anything is awaited, which would leave it.
            OverlayRequest overlay => await OverlayStart.RunAsync(overlay, time),
            SettingsRequest settings => await WindowStart.RunAsync(settings, args, time),
            _ => throw new InvalidOperationException($"No arm runs {request.GetType().Name}."),
        };
    }

    // Over SSH, which names the connection for what it starts: the window server may answer it all the same while the user is
    // signed in at the screen, and the overlay would show there, raised by a remote shell. Or no window server answers at all.
    private static bool NoScreen() => Environment.GetEnvironmentVariable("SSH_CONNECTION") is { Length: > 0 } || !WindowServer.Reachable();

    private static async Task<int> RefusedAsync(string why)
    {
        await Console.Error.WriteLineAsync(why);
        return 2;
    }
}
