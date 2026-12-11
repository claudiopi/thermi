using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using Thermi.Core;
using Thermi.Core.Agents;
using Thermi.Core.Processes;
using Thermi.Core.Sensors;

namespace Thermi.Cli.Commands;

/// <summary>What <c>thermi</c> was asked to do; null from <see cref="AgentCommandLine.Parse"/>, with why, when its arguments make no sense.</summary>
internal interface IThermiRequest;

/// <summary><c>--help</c> or <c>--version</c>, which System.CommandLine answers itself.</summary>
internal sealed record BuiltInRequest(ParseResult Parsed) : IThermiRequest;

/// <summary>The agents' commands (<c>docs/adr/0013-agents-cli-and-mcp.md</c>), each answering one JSON document on stdout.</summary>
internal enum AgentVerb
{
    Status,
    Read,
    Watch,
    Sensors,
    Config,
    Edit,
    Monitors,
    Apps,
    Looks,
    Preview,
    Look,
    FindCpuFan,
    StartWithWindows,
    Report,
    History,
    Games,
    Top,
    End,
    Fans,
    FansFull,

    /// <summary>The tests' listings of the processes, into <see cref="AgentRequest.Out"/>, which no MCP tool serves.</summary>
    RecordProcesses,
    Mcp,
}

internal enum LookAction
{
    Wear,
    Save,
    Rename,
    Delete,
    Export,
    Import,
}

/// <summary>An agent's command with what it was given; an overlay is counted from 0, as the settings and every answer count it.</summary>
internal sealed record AgentRequest(AgentVerb Verb) : IThermiRequest
{
    public IReadOnlyList<string> Ids { get; init; } = [];

    public int Seconds { get; init; } = 1;

    public string? Search { get; init; }

    public IReadOnlyList<SensorKind> Types { get; init; } = [];

    /// <summary>An edit's JSON, a look's name or a look file's text.</summary>
    public string? Text { get; init; }

    /// <summary>A look's new name.</summary>
    public string? To { get; init; }

    public int? Overlay { get; init; }

    /// <summary>A preview's size, times the overlay's own.</summary>
    public float Scale { get; init; } = 1;

    public LookAction Look { get; init; }

    /// <summary>For the finder, whether its fan becomes the CPU fan; for the start at sign-in, on or off, or null to ask.</summary>
    public bool? Switch { get; init; }

    /// <summary>A report's zip or the recorded processes' file, from the current folder when relative; a zip named for the time in it when null.</summary>
    public string? Out { get; init; }

    /// <summary>Whether a report takes the core dumps the user may read, which only Linux lets it.</summary>
    public bool Dumps { get; init; }

    /// <summary>Whether a report keeps the names of the PC, its person and its network, as the person chose.</summary>
    public bool KeepNames { get; init; }

    public HistoryAsk Span { get; init; } = new();

    /// <summary>The CSV the history's points go to, from the current folder when relative; none when null.</summary>
    public string? Csv { get; init; }

    /// <summary>What <c>top</c> sorts the programs by, CPU or memory.</summary>
    public ProgramSort Sort { get; init; }

    public int Count { get; init; } = BusyPrograms.Listed;

    /// <summary>The one process <c>end</c> names by its id, in place of a program's name in <see cref="Text"/>.</summary>
    public int? Pid { get; init; }

    /// <summary>How long <c>fans full</c> holds, or null for the service's default.</summary>
    public int? Minutes { get; init; }

    /// <summary>Whether it may write the settings, a look, the finder's mark of its last run or the start at sign-in.</summary>
    public bool Writes => Verb is AgentVerb.Edit or AgentVerb.FindCpuFan
        || (Verb == AgentVerb.Look && Look != LookAction.Export)
        || (Verb == AgentVerb.StartWithWindows && Switch is not null);
}

internal static class AgentCommandLine
{
    public const int MaxSeconds = 60;

    // A picture grows with the square of its scale: past 8 it is 64 times the overlay's pixels for no reader's gain, and
    // under a quarter its text is a few pixels high.
    public const float MinScale = 0.25f;

    public const float MaxScale = 8;

    /// <summary>The answers' schema an agent asks for; today's is the only one.</summary>
    public static Option<int> Schema { get; } = new("--schema")
    {
        Recursive = true,
        Description = "The schema of the answers, 1 today.",
        DefaultValueFactory = _ => AgentSchema.Current,
        CustomParser = SchemaOf,
    };

    /// <summary>
    /// The options of <c>preview</c>, the agents' picture of an overlay now. A host whose own <c>preview</c> paints a saved
    /// snapshot takes them on that command, so the two are one, and answers <see cref="Previewed"/> when it names none.
    /// </summary>
    public static Option<int?> PreviewOverlay { get; } =
        new("--overlay") { Description = "The overlay, counted from 0 as config counts it; the first when none." };

    public static Option<float> PreviewScale { get; } = new("--scale")
    {
        Description = string.Create(CultureInfo.InvariantCulture, $"Its size times this, {MinScale} to {MaxScale}."),
        DefaultValueFactory = _ => 1,
        CustomParser = Scale,
    };

    public static AgentRequest Previewed(ParseResult parsed) =>
        new(AgentVerb.Preview) { Overlay = parsed.GetValue(PreviewOverlay), Scale = parsed.GetValue(PreviewScale) };

    /// <summary>
    /// A host's command line, its own commands and the agents': the request <paramref name="args"/> make, help or the version,
    /// <paramref name="none"/>'s with no command, or null with <paramref name="errors"/> saying why they make no sense, as
    /// System.CommandLine or <paramref name="refused"/> finds.
    /// </summary>
    public static IThermiRequest? Parse(
        RootCommand root,
        Dictionary<Command, Func<ParseResult, IThermiRequest>> requests,
        IReadOnlyList<string> args,
        Func<ParseResult, IEnumerable<string>> refused,
        Func<ParseResult, IThermiRequest?> none,
        out IReadOnlyList<string> errors)
    {
        // A root with commands and no action of its own must be given one of them; a host's runs what none gives.
        root.SetAction(_ => 0);
        Add(root, requests);
        var parsed = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        errors = [.. parsed.Errors.Select(error => error.Message), .. refused(parsed)];
        return errors.Count > 0 ? null
            : parsed.Action is not null && parsed.Action != root.Action ? new BuiltInRequest(parsed)
            : requests.TryGetValue(parsed.CommandResult.Command, out var request) ? request(parsed) : none(parsed);
    }

    private static void Add(RootCommand root, Dictionary<Command, Func<ParseResult, IThermiRequest>> requests)
    {
        root.Options.Add(Schema);
        var looks = LookCommands(out var look);
        root.Subcommands.Add(look);
        var all = Reads().Concat(Pictures()).Concat(Changes()).Concat(Reports()).Concat(Histories()).Concat(ProcessCommandLine.Commands())
            .Concat(FanCommandLine.Commands()).Concat(looks).ToList();
        foreach (var (command, request) in all)
        {
            // A host's own top-level command of the name is the one parsed, as Windows' preview, which paints a saved snapshot too.
            var top = !look.Subcommands.Contains(command) && !all.Any(parent => parent.Key.Subcommands.Contains(command));
            if (top && root.Subcommands.Any(own => own.Name == command.Name))
            {
                continue;
            }

            requests[command] = request;

            // A command that is one too, as fans is with fans full under it, runs as the root does rather than asking for one.
            if (command.Subcommands.Count > 0)
            {
                command.Action = root.Action;
            }

            if (top)
            {
                root.Subcommands.Add(command);
            }
        }
    }

    private static Dictionary<Command, Func<ParseResult, IThermiRequest>> Reads()
    {
        var ids = new Argument<string[]>("ids")
        {
            Arity = ArgumentArity.ZeroOrMore,
            Description =
                $"Metrics as cpu.temperature, sensor ids, or items as {AgentReads.ItemPrefix}<id>; every metric and item but network addresses when none.",
        };
        var seconds = new Option<int>("--seconds")
        {
            Description = "Samples once a second for this long, 1 to 60.",
            DefaultValueFactory = _ => 1,
            CustomParser = Seconds,
        };
        var watched = new Argument<string[]>("ids") { Arity = ArgumentArity.ZeroOrMore, Description = ids.Description };
        var search = new Option<string?>("--search") { Description = "Finds sensors as the settings window's search does." };
        var types = new Option<SensorKind[]>("--type") { Description = "Only sensors of these types.", AllowMultipleArgumentsPerToken = true };
        return new()
        {
            [new Command("status", "Says whether the sensors read, an overlay runs, and what a person must fix.")] = _ => new AgentRequest(AgentVerb.Status),
            [new Command("read", "Reads metrics, sensors and items now, or their minimum, maximum and average.") { ids, seconds }] = it =>
                new AgentRequest(AgentVerb.Read) { Ids = it.GetValue(ids) ?? [], Seconds = it.GetValue(seconds) },
            [new Command("watch", "Reads as read does, one line a second, until stdin closes.") { watched }] = it =>
                new AgentRequest(AgentVerb.Watch) { Ids = it.GetValue(watched) ?? [] },
            [new Command("sensors", "Lists every sensor the service reads, by device.") { search, types }] = it =>
                new AgentRequest(AgentVerb.Sensors) { Search = it.GetValue(search), Types = it.GetValue(types) ?? [] },
            [new Command("config", "Gives the settings as thermi reads them.")] = _ => new AgentRequest(AgentVerb.Config),
            [new Command("monitors", "Lists the monitors, their bounds and taskbars, in Windows' pixels.")] = _ => new AgentRequest(AgentVerb.Monitors),
            [new Command("apps", "Lists the apps running with a window, whether each is a game thermi knows, and whether it is marked.")] =
                _ => new AgentRequest(AgentVerb.Apps),
            [new Command("looks", "Lists the saved looks.")] = _ => new AgentRequest(AgentVerb.Looks),
        };
    }

    private static Dictionary<Command, Func<ParseResult, IThermiRequest>> Pictures() => new()
    {
        [new Command("preview", "Paints an overlay as it draws the readings now, as a PNG in base64.") { PreviewOverlay, PreviewScale }] = Previewed,
    };

    private static Dictionary<Command, Func<ParseResult, IThermiRequest>> Changes()
    {
        var edit = new Argument<string>("edit") { Description = "One edit, as JSON, with its kind." };
        var use = new Option<bool>("--use") { Description = "Makes the fan found the first overlay's CPU fan." };
        var on = new Argument<string?>("on-or-off") { Arity = ArgumentArity.ZeroOrOne };
        on.AcceptOnlyFromAmong("on", "off");
        return new()
        {
            [new Command("edit", "Makes one change of the settings, by the settings window's rules.") { edit }] = it =>
                new AgentRequest(AgentVerb.Edit) { Text = it.GetValue(edit) },
            [new Command("find-cpu-fan", "Loads the CPU for up to 30 s, at most once in 2 minutes, and finds the fan that answers.") { use }] = it =>
                new AgentRequest(AgentVerb.FindCpuFan) { Switch = it.GetValue(use) },
            [new Command("start-with-windows", "Says or sets whether the overlay starts at sign-in.") { on }] = it =>
                new AgentRequest(AgentVerb.StartWithWindows) { Switch = it.GetValue(on) is { } said ? said == "on" : null },
            [new Command("mcp", "Serves these commands as an MCP server on stdio.")] = _ => new AgentRequest(AgentVerb.Mcp),
        };
    }

    private static Dictionary<Command, Func<ParseResult, IThermiRequest>> Reports()
    {
        var output = new Option<string?>("--out") { Description = "The zip to write, which must not exist; thermi-report-<time>.zip here when none." };
        var dumps = new Option<bool>("--dumps") { Description = "On Linux, adds the core dumps of thermi's you may read, which hold its memory." };
        var keep = new Option<bool>("--keep-names") { Description = "Keeps the names of the PC, its user and its network, which are replaced otherwise." };
        return new()
        {
            [new Command("report", "Gathers thermi's logs, status, a snapshot and the settings into one zip for a bug report.") { output, dumps, keep }] =
                it => new AgentRequest(AgentVerb.Report) { Out = it.GetValue(output), Dumps = it.GetValue(dumps), KeepNames = it.GetValue(keep) },
        };
    }

    // Its texts are checked as the MCP tool's are, by Core, so a bad one ends both with the same words.
    private static Dictionary<Command, Func<ParseResult, IThermiRequest>> Histories()
    {
        var ids = new Argument<string[]>("ids")
        {
            Arity = ArgumentArity.ZeroOrMore,
            Description = $"Metrics as cpu.temperature, sensor ids, or items as {AgentReads.ItemPrefix}<id>; every metric when none.",
        };
        var last = new Option<string?>("--last") { Description = "The span up to now, or to --to, as 90m, 6h or 7d; the last hour when none." };
        var from = new Option<string?>("--from") { Description = "Its start, in ISO 8601, as 2026-11-22T15:30; the PC's time when it has no offset." };
        var to = new Option<string?>("--to") { Description = "Its end, as --from; now when none." };
        var step = new Option<string?>("--step") { Description = "Adds each series' points, one each 5m or 1h as asked, or more apart for 1000 at most." };
        var csv = new Option<string?>("--csv") { Description = "Writes the points to this CSV file, which must not exist." };
        var history = new Command("history", "Reads the history on disk: each series' lowest, average and highest over a span, and its points.")
        {
            ids, last, from, to, step, csv,
        };
        var name = new Argument<string?>("name") { Arity = ArgumentArity.ZeroOrOne, Description = "A part of the game's or program's name, as cyber." };
        var gamesLast = new Option<string?>("--last") { Description = "The span up to now, or to --to, as 12h or 7d; the last 30 days when none." };
        var games = new Command("games", "Reads the summary of each game session kept beside the history: its game, time, FPS, 1 % low, longest frame and the PC's heat and power.")
        {
            name, gamesLast, from, to,
        };
        return new()
        {
            [history] = it => new AgentRequest(AgentVerb.History)
            {
                Ids = it.GetValue(ids) ?? [],
                Span = new HistoryAsk(it.GetValue(last), it.GetValue(from), it.GetValue(to), it.GetValue(step)),
                Csv = it.GetValue(csv),
            },
            [games] = it => new AgentRequest(AgentVerb.Games)
            {
                Search = it.GetValue(name),
                Span = new HistoryAsk(it.GetValue(gamesLast), it.GetValue(from), it.GetValue(to), null),
            },
        };
    }

    private static Dictionary<Command, Func<ParseResult, IThermiRequest>> LookCommands(out Command look)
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

    /// <summary>A parser of a whole number from <paramref name="min"/> to <paramref name="max"/>, saying the range when it is not one.</summary>
    public static Func<ArgumentResult, int> Whole(int min, int max) => result => Whole(result, result.Argument.Name, min, max) ?? 0;

    /// <summary>The whole number <paramref name="result"/> holds, as Core's <see cref="WholeNumber"/> reads one, or null, saying why.</summary>
    public static int? Whole(ArgumentResult result, string name, int min, int max)
    {
        var value = WholeNumber.Parse(result.Tokens.SingleOrDefault()?.Value, min, max);
        if (value is null)
        {
            result.AddError(max == int.MaxValue ? WholeNumber.Expected(name, min) : WholeNumber.Expected(name, min, max));
        }

        return value;
    }

    private static int SchemaOf(ArgumentResult result)
    {
        if (result.Tokens is [{ Value: var value }] && value == AgentSchema.Current.ToString(CultureInfo.InvariantCulture))
        {
            return AgentSchema.Current;
        }

        result.AddError(string.Create(CultureInfo.InvariantCulture, $"--schema takes {AgentSchema.Current}, the only schema thermi answers in."));
        return AgentSchema.Current;
    }

    /// <summary>A picture's scale, read in the invariant culture, so 1.5 means the same in every language.</summary>
    public static float Scale(ArgumentResult result)
    {
        if (result.Tokens is [])
        {
            return 1;
        }

        // The range also leaves out NaN and the infinities, which every comparison with them refuses.
        if (result.Tokens is [var token]
            && float.TryParse(token.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && value >= MinScale
            && value <= MaxScale)
        {
            return value;
        }

        result.AddError(string.Create(CultureInfo.InvariantCulture, $"scale takes a number from {MinScale} to {MaxScale}, such as 1.5."));
        return 1;
    }

    private static int Seconds(ArgumentResult result) => Whole(result, "--seconds", 1, MaxSeconds) ?? 1;
}
