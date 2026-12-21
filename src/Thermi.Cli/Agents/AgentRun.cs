using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Thermi.Cli.Commands;
using Thermi.Core.Agents;

namespace Thermi.Cli.Agents;

/// <summary>A command's standard streams: its JSON goes to <see cref="Out"/>, why it did not finish to <see cref="Error"/>.</summary>
internal sealed record AgentConsole(Stream In, Stream Out, TextWriter Error);

/// <summary>
/// An agent's command as a process runs it: one JSON document on stdout, or a line each second for watch, or the MCP
/// server on stdin and stdout; why it did not finish on stderr; and its <see cref="AgentExit"/> as the exit code.
/// </summary>
internal static partial class AgentRun
{
    /// <summary>
    /// The stream a command's stdout goes to. Console's own drops a write once its reader is gone, so a bar, which ends only
    /// then, writes to <paramref name="stdout"/>, the handle itself, where that write fails.
    /// </summary>
    public static Stream Output(AgentRequest request, SafeFileHandle stdout) =>
        request.Verb == AgentVerb.Bar && !stdout.IsInvalid ? new FileStream(stdout, FileAccess.Write, 1) : Console.OpenStandardOutput();

    public static async Task<int> RunAsync(AgentRequest request, IAgentEnvironment environment, AgentConsole console, ILoggerFactory logs, TimeProvider time)
    {
        using var commands = new AgentCommands(environment, time);
        using var stop = new CancellationTokenSource();
        if (request.Verb == AgentVerb.Mcp)
        {
            // The MCP transport closes stdout as the client leaves, so nothing may flush it after: on Unix that throws.
            return await McpTools.ServeAsync(commands, console.In, console.Out, logs, stop.Token);
        }

        if (request.Verb == AgentVerb.Bar)
        {
            return await BarAsync(commands, request, console.Out, stop.Token);
        }

        var output = new StreamWriter(console.Out, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        await using (output)
        {
            var reply = request.Verb == AgentVerb.Watch ? await WatchAsync(commands, request, console.In, output, stop)
                : await commands.RunAsync(request, stop.Token);
            if (reply.Json is { } json)
            {
                await output.WriteLineAsync(json);
            }

            if (reply.Error is { } error)
            {
                await console.Error.WriteLineAsync(error);
                await console.Error.FlushAsync();
            }

            // An end and a fans full log their own refusals, as they do from the MCP server.
            if (reply.Exit != AgentExit.Done && !(request.Verb is AgentVerb.End or AgentVerb.FansFull && reply.Exit == AgentExit.Refused))
            {
                Ended(environment.Log, request.Verb, reply.Exit, reply.Error);
            }

            return (int)reply.Exit;
        }
    }

    // A watch ends when whoever reads it closes its stdin, as an agent's tool does when it stops listening. One that ends
    // by itself, as when the service goes quiet, does not wait for stdin: Windows cannot cancel a read of it once begun.
    private static Task<AgentReply> WatchAsync(
        AgentCommands commands, AgentRequest request, Stream input, StreamWriter output, CancellationTokenSource stop)
    {
        var token = stop.Token;
        _ = Task.Run(
            async () =>
            {
                await input.CopyToAsync(Stream.Null, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                try
                {
                    await stop.CancelAsync();
                }
                catch (ObjectDisposedException)
                {
                    // The watch ended first, and the process with it.
                }
            },
            CancellationToken.None);
        return commands.WatchAsync(request.Ids, output.WriteLineAsync, token);
    }

    // A bar quits by closing its stdout, which fails the line being written; each line is flushed by itself, so nothing is left to flush then.
    private static async Task<int> BarAsync(AgentCommands commands, AgentRequest request, Stream output, CancellationToken stop)
    {
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var reply = await commands.BarAsync(
            request,
            async line =>
            {
                try
                {
                    await output.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), stop);
                    await output.FlushAsync(stop);
                }
                catch (IOException)
                {
                    await gone.CancelAsync();
                }
            },
            gone.Token);
        return (int)reply.Exit;
    }

    /// <summary>Logs a change an agent made, in the words the settings window reads back (<see cref="AgentActivity"/>).</summary>
    [LoggerMessage(Level = LogLevel.Information, Message = AgentActivity.Message)]
    public static partial void Changed(ILogger log, AgentDid did, string what);

    [LoggerMessage(Level = LogLevel.Information, Message = "An agent's {Verb} ended with {Exit}: {Error}")]
    private static partial void Ended(ILogger log, AgentVerb verb, AgentExit exit, string? error);
}
