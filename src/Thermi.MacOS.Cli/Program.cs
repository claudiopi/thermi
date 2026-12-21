using System.CommandLine;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Thermi.App.Finder;
using Thermi.App.Logging;
using Thermi.Cli.Agents;
using Thermi.Cli.Commands;
using Thermi.MacOS.Cli.Agents;
using Thermi.MacOS.Cli.Native;

[assembly: SupportedOSPlatform("macos")]

namespace Thermi.MacOS.Cli;

/// <summary>
/// <c>thermi-cli</c> on macOS: the agents' commands and the MCP server, over the person's service's socket, and the fan
/// finder's load. Its standard output carries JSON alone, but for its version, so its help goes to stderr; arguments that make no
/// sense say why there and exit with 2, as a command only <c>thermi</c> runs does.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var request = ThermiCommandLine.Parse(args, new Dictionary<Command, Func<ParseResult, IThermiRequest>>(), _ => [], door: true, out var errors);
        foreach (var error in errors)
        {
            await Console.Error.WriteLineAsync(error);
        }

        var time = new MacClock();
        return request switch
        {
            AgentRequest agent => await RunAgentAsync(agent, time),
            BuiltInRequest builtIn => await builtIn.Parsed.InvokeAsync(new InvocationConfiguration { Output = OutputOf(builtIn.Parsed) }),
            CpuLoadRequest cpu => await CpuLoad.RunAsync(cpu.Seconds, time),
            null => 2,
            _ => await ThermiAloneAsync(),
        };
    }

    // The version goes to stdout, the one stream the updater of every release up to 0.10.0 reads of a new app's thermi-cli.
    private static TextWriter OutputOf(ParseResult parsed) =>
        parsed.RootCommandResult.Command.Options.OfType<VersionOption>().Any(option => parsed.GetResult(option) is not null) ? Console.Out : Console.Error;

    private static async Task<int> RunAgentAsync(AgentRequest request, TimeProvider time)
    {
        using var logs = ThermiLog.Create(ThermiLog.AgentsPath, time, trace: false);
        var environment = new MacAgentEnvironment(logs.CreateLogger("Thermi.Agents"), time);
        await using var input = Console.OpenStandardInput();
        using var stdout = new SafeFileHandle(1, ownsHandle: false);
        await using var output = AgentRun.Output(request, stdout);
        return await ThermiLog.RunLoggedAsync(
            environment.Log,
            () => AgentRun.RunAsync(request, environment, new AgentConsole(input, output, Console.Error), logs, time));
    }

    private static async Task<int> ThermiAloneAsync()
    {
        await Console.Error.WriteLineAsync("thermi-cli runs the agents' commands; thermi runs the overlay, its window and its preview.");
        return 2;
    }
}
