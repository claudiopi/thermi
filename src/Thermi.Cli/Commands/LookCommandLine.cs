using System.CommandLine;

namespace Thermi.Cli.Commands;

internal enum LookAction
{
    Wear,
    Save,
    Rename,
    Delete,
    Export,
    Import,
}

/// <summary><c>look</c> and what it does to a saved look, each a command of its own under it.</summary>
internal static class LookCommandLine
{
    public static Dictionary<Command, Func<ParseResult, IThermiRequest>> Commands(out Command look)
    {
        var name = new Argument<string>("name") { Description = "The saved look's name." };
        var to = new Argument<string>("to") { Description = "Its new name." };
        var text = new Argument<string>("text") { Description = "A look file's text." };
        var exported = new Argument<string?>("name") { Arity = ArgumentArity.ZeroOrOne, Description = "A saved look, or the overlay's own when none." };
        var overlay = new Option<int?>("--overlay") { Description = "The overlay, counted from 0; every overlay when a look is worn without one." };
        var parts = new Dictionary<LookAction, Command>
        {
            [LookAction.Wear] = new("wear", "Wears a saved look.") { name, overlay },
            [LookAction.Save] = new("save", "Saves an overlay's look under a name.") { name, overlay },
            [LookAction.Rename] = new("rename", "Renames a saved look.") { name, to },
            [LookAction.Delete] = new("delete", "Deletes a saved look.") { name },
            [LookAction.Export] = new("export", "Gives a look's file as text.") { exported, overlay },
            [LookAction.Import] = new("import", "Wears the look of a look file's text.") { text, overlay },
        };
        look = new Command("look", "Wears, saves, renames, deletes, exports or imports a look.");
        foreach (var part in parts.Values)
        {
            look.Subcommands.Add(part);
        }

        return parts.ToDictionary(
            part => part.Value,
            part => (Func<ParseResult, IThermiRequest>)(it => new AgentRequest(AgentVerb.Look)
            {
                Look = part.Key,
                Text = part.Key switch
                {
                    LookAction.Import => it.GetValue(text),
                    LookAction.Export => it.GetValue(exported),
                    LookAction.Wear or LookAction.Save or LookAction.Rename or LookAction.Delete => it.GetValue(name),
                    _ => throw new InvalidOperationException($"Unknown look action {part.Key}."),
                },
                To = part.Key == LookAction.Rename ? it.GetValue(to) : null,
                Overlay = part.Key is LookAction.Rename or LookAction.Delete ? null : it.GetValue(overlay),
            }));
    }
}
