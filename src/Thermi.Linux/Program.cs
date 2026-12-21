using System.CommandLine;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Thermi.App.Finder;
using Thermi.App.Gestures;
using Thermi.App.Logging;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.Linux.Agents;
using Thermi.Linux.Commands;
using Thermi.Linux.Desktop;
using Thermi.Linux.Overlay;
using Thermi.Linux.Window;

[assembly: SupportedOSPlatform("linux")]

namespace Thermi.Linux;

/// <summary>
/// <c>thermi</c> on Linux: the overlay, <c>thermi settings</c>, <c>thermi preview</c>, <c>thermi cpu-load</c>, the agents'
/// commands and <c>thermi sign-in</c>; and <c>thermi-cli</c>, the same program under another name, which runs the agents'
/// commands alone. Arguments that make no sense say why on stderr and exit with 2, before anything else runs.
/// </summary>
internal static class Program
{
    /// <summary>The name of the apphost that runs the agents' commands alone, beside <c>thermi</c>.</summary>
    public const string ConsoleDoor = "thermi-cli";

    private static async Task<int> Main(string[] args)
    {
        MallocArenas.Cap();
        var door = Path.GetFileName(Environment.ProcessPath) == ConsoleDoor;
        var request = Parse(args, door, out var errors);
        if (request is null)
        {
            foreach (var error in errors)
            {
                await Console.Error.WriteLineAsync(error);
            }

            return 2;
        }

        var time = TimeProvider.System;
        return request switch
        {
            AgentRequest agent => await RunAgentAsync(agent, time),
            // The console door's stdout carries JSON alone, so its help and version go to stderr.
            BuiltInRequest builtIn => await builtIn.Parsed.InvokeAsync(new InvocationConfiguration { Output = door ? Console.Error : Console.Out }),
            // The fan finder's load, which the sensors' package alone runs through thermi-cli, as it has no thermi.
            CpuLoadRequest cpu => await CpuLoad.RunAsync(cpu.Seconds, time),
            // The door paints no saved snapshot either, as it paints no agent's picture, and says why as the agents' preview does.
            PreviewRequest when door => await UnpaintedAsync(),
            _ when door => await HelpAsync(),
            PreviewRequest preview => await Preview.RunAsync(Painted(preview), time),
            // Where no overlay runs, nothing shows to hide, and hiding starts none.
            OverlayRequest { Ask: LaunchAsk.Hide } when !OverlayStart.Runs() => 0,
            OverlayRequest overlay => await OverlayStart.RunAsync(overlay, time),
            SettingsRequest settings => await Window.WindowProcess.RunAsync(Painted(settings), args, time),
            SignInRequest => await SignIn.RunAsync(time),
            _ => throw new InvalidOperationException($"No arm runs {request.GetType().Name}."),
        };
    }

    // Linux's own command, which the sign-in alone runs, beside every OS's.
    private static IThermiRequest? Parse(IReadOnlyList<string> args, bool door, out IReadOnlyList<string> errors)
    {
        var signIn = new Command(SignIn.Command, "Starts the overlay at sign-in where the desktop starts no graphical session for systemd.")
        {
            Hidden = true,
        };
        var own = new Dictionary<Command, Func<ParseResult, IThermiRequest>> { [signIn] = _ => new SignInRequest() };
        return ThermiCommandLine.Parse(args, own, _ => [], door, out errors);
    }

    // GirCore binds each library when its module starts, and nothing of theirs runs before; only what paints loads them,
    // so the agents' commands run on a server with none.
    private static T Painted<T>(T request)
    {
        DesktopSession.Paints();
        return request;
    }

    private static async Task<int> RunAgentAsync(AgentRequest request, TimeProvider time)
    {
        using var logs = ThermiLog.Create(ThermiLog.AgentsPath, time, trace: false);
        var environment = new LinuxAgentEnvironment(logs.CreateLogger("Thermi.Agents"), time);
        await using var input = Console.OpenStandardInput();
        using var stdout = new SafeFileHandle(1, ownsHandle: false);
        await using var output = AgentRun.Output(request, stdout);
        return await ThermiLog.RunLoggedAsync(
            environment.Log,
            () => AgentRun.RunAsync(request, environment, new AgentConsole(input, output, Console.Error), logs, time));
    }

    private static async Task<int> UnpaintedAsync()
    {
        await Console.Error.WriteLineAsync($"The overlay could not be painted: {LinuxAgentEnvironment.NoPainter}");
        return 1;
    }

    // The console door runs no overlay: with no command, it says what it does, as a mistyped command does, and exits with 2.
    private static async Task<int> HelpAsync()
    {
        if (Parse(["--help"], door: true, out _) is BuiltInRequest help)
        {
            await help.Parsed.InvokeAsync(new InvocationConfiguration { Output = Console.Error });
        }

        return 2;
    }
}
