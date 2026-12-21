using System.CommandLine;

namespace Thermi.Cli.Commands;

/// <summary><c>bar</c>: an overlay as a status bar's line, a line a second, for as long as the bar reads it.</summary>
internal static class BarCommandLine
{
    public static Dictionary<Command, Func<ParseResult, IThermiRequest>> Commands()
    {
        var overlay = new Option<int>("--overlay")
        {
            Description = "The overlay, counted from 0 as config counts it; the first when none, or when there is no such overlay.",
            CustomParser = AgentCommandLine.Whole(0, int.MaxValue),
        };
        var plain = new Option<bool>("--plain") { Description = "Prints the text alone, for a bar that reads plain lines, as polybar or i3blocks." };
        var bar = new Command("bar", "Prints an overlay as it shows now, one line of Waybar's JSON a second, until the bar closes it.") { overlay, plain };
        return new()
        {
            [bar] = it => new AgentRequest(AgentVerb.Bar) { Overlay = it.GetValue(overlay), Plain = it.GetValue(plain) },
        };
    }
}
