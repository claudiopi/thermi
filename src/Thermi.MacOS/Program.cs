using System.CommandLine;
using Thermi.App.Finder;
using Thermi.Cli.Commands;
using Thermi.MacOS.Agents;
using Thermi.MacOS.Commands;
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
/// sense say why on stderr and exit with 2, before anything else runs.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var time = TimeProvider.System;
        if (await Registration.RunAsync(args, Console.Error, time, CancellationToken.None) is { } registered)
        {
            return registered;
        }

        var request = ThermiCommandLine.Parse(args, new Dictionary<Command, Func<ParseResult, IThermiRequest>>(), _ => [], out var errors);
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
            // The app opened from the Finder while an overlay runs opens the window, which the overlay brings in front.
            OverlayRequest when FirstStart.OpenedAsApp && LinkSockets.Hand(LinkSockets.OverlayPath, ["settings"]) => 0,
            OverlayRequest when FirstStart.OpenedAsApp && !FirstStart.Passing =>
                await FirstStart.LeaveToAgentAsync(time, CancellationToken.None),
            // AppKit's main thread runs the overlay and the window from here, before anything is awaited, which would leave it.
            OverlayRequest overlay => await OverlayStart.RunAsync(overlay, time),
            SettingsRequest settings => await WindowStart.RunAsync(settings, args, time),
            _ => throw new InvalidOperationException($"No arm runs {request.GetType().Name}."),
        };
    }

    private static async Task<int> RefusedAsync(string why)
    {
        await Console.Error.WriteLineAsync(why);
        return 2;
    }
}
