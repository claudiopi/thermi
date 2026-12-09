using System.CommandLine;
using Thermi.Core.Fans;

namespace Thermi.Cli.Commands;

/// <summary>
/// <c>fans</c>, which reads every fan as the sensor service holds it, and <c>fans full</c>, all an agent may ask of them
/// (<c>docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md</c>), whose range Core's
/// <see cref="FanMessage"/> holds, as the MCP server's tool checks it too.
/// </summary>
internal static class FanCommandLine
{
    public static Dictionary<Command, Func<ParseResult, IThermiRequest>> Commands()
    {
        var minutes = new Option<int?>("--minutes")
        {
            Description = $"How long, 1 to {FanMessage.MostMinutes} minutes; {FanMessage.DefaultMinutes} when none.",
            CustomParser = result => AgentCommandLine.Whole(result, "--minutes", 1, FanMessage.MostMinutes),
        };
        var full = new Command("full", "Runs every fan thermi holds at 100 % for some minutes, then each goes back to its choice.") { minutes };
        var fans = new Command("fans", "Lists every fan, whether thermi controls the fans, and how it runs each.") { full };
        return new()
        {
            [fans] = _ => new AgentRequest(AgentVerb.Fans),
            [full] = it => new AgentRequest(AgentVerb.FansFull) { Minutes = it.GetValue(minutes) },
        };
    }
}
