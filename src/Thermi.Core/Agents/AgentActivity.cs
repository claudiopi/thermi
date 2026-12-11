using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Thermi.Core.Editing;
using Thermi.Core.Look;
using Thermi.Core.Sensors;
using Thermi.Core.Settings;
using Thermi.Core.Translations;

namespace Thermi.Core.Agents;

/// <summary>What an agent changed, as <c>thermi-cli</c> logs it and the AI agents section names it.</summary>
[Translated]
public enum AgentDid
{
    Edit,
    Look,
    FindCpuFan,
    StartWithWindows,
    Undo,
    Redo,
    End,
    FansFull,
}

public sealed record AgentChange(DateTimeOffset At, AgentDid Did, string What);

/// <summary>The AI agents section: how to add thermi to an agent, and the last changes agents made, newest first.</summary>
public sealed record AgentsView(string Command, string File, IReadOnlyList<AgentChangeView> Changes);

/// <summary>A change as the section shows it: its time, its kind and what it changed, in the window's words.</summary>
public sealed record AgentChangeView(string When, string Did, string What);

/// <summary>
/// The agents' changes read back from their log, <c>thermi-agents.log</c>, whose message <c>thermi-cli</c> writes with
/// <see cref="Message"/>, so a change in its words cannot leave the window reading nothing. An edit, an undo or a redo
/// logs the step it took in no language, which the window says in its own, as its Undo button does.
/// </summary>
public static partial class AgentActivity
{
    public const int Shown = 5;

    /// <summary>The message of each change an agent made, with its <see cref="AgentDid"/> and what it changed.</summary>
    public const string Message = Opening + "{Did}" + Between + "{What}";

    private const string Opening = "An agent's ";

    private const string Between = " changed: ";

    private const string Stamp = "yyyy-MM-dd HH:mm:ss.fff zzz";

    // A name keeps its letters, as the person reading the log wrote them.
    private static readonly JsonSerializerOptions OneLine = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>What an agent's <paramref name="edit"/> changed, from <paramref name="before"/> to <paramref name="after"/>, for the log.</summary>
    public static string Edited(string edit, ThermiConfig before, ThermiConfig after)
    {
        var operations = ConfigDiff.Between(before, after);
        return Logged(new JsonObject { ["edit"] = JsonNode.Parse(edit) }, operations.Count > 0 ? StepNames.Of(operations) : null);
    }

    /// <summary>What an agent's undo or redo took, for the log.</summary>
    public static string Stepped(StepName step) => Logged([], step);

    /// <summary>The last <see cref="Shown"/> changes, newest first, of the log's <paramref name="lines"/> as they come, oldest first.</summary>
    public static IReadOnlyList<AgentChange> Changes(IEnumerable<string> lines) =>
        [.. lines.Select(Of).OfType<AgentChange>().Reverse().Take(Shown)];

    public static AgentsView View(string command, IReadOnlyList<AgentChange> changes, ValueFormat format, TimeZoneInfo zone) =>
        new(
            AgentSetup.ClaudeCode(command),
            AgentSetup.File(command),
            [.. changes.Select(change => new AgentChangeView(
                TimeZoneInfo.ConvertTime(change.At, zone).ToString("g", format.Numbers),
                format.Texts.Of(change.Did),
                Said(change.What, format)))]);

    private static string Logged(JsonObject what, StepName? step)
    {
        if (step is not null)
        {
            what["step"] = new JsonObject
            {
                ["field"] = step.Field.ToString(),
                ["kind"] = step.Kind?.ToString(),
                ["before"] = Written(step.Before),
                ["after"] = Written(step.After),
            };
        }

        return what.ToJsonString(OneLine);
    }

    // A value as StepTexts names it; a choice by its text's key, which every language has.
    private static JsonNode? Written(object? value) => value switch
    {
        bool on => JsonValue.Create(on),
        double number => JsonValue.Create(number),
        // A count, which a reading's unit never follows.
        int count => new JsonObject { ["count"] = count },
        string text => JsonValue.Create(text),
        Enum choice => new JsonObject { ["choice"] = string.Concat(choice.GetType().Name, ".", choice.ToString()) },
        // What names it, which the window names by the sensors it knows as it shows the line.
        UnnamedItem { Item: var item } => new JsonObject
        {
            ["unnamed"] = new JsonObject
            {
                ["id"] = item.Id,
                ["metric"] = item.Metric ?? item.Auto,
                ["sensor"] = item.Sensor ?? (item.Sensors is [var first, ..] ? first : null),
            },
        },
        _ => null,
    };

    // A step in the window's words; an edit logged before steps were, or one that changed nothing, says no more than its
    // kind; any other change says what it logged.
    private static string Said(string what, ValueFormat format)
    {
        if (!what.StartsWith('{'))
        {
            return what;
        }

        try
        {
            return JsonNode.Parse(what) is JsonObject logged && StepOf(logged["step"]) is { } step ? StepTexts.Of(Switched(step), format) : "";
        }
        catch (JsonException)
        {
            return what;
        }
    }

    // A switch says where it went, which its Undo button leaves to the switch beside it; hiding an overlay is its button's act.
    private static StepName Switched(StepName step) =>
        step is { Before: bool before, After: bool after } && step.Field != ChangedField.Hidden
            ? step with { Before = OnOrOff(before), After = OnOrOff(after) }
            : step;

    private static ChoiceKey OnOrOff(bool on) => new(Texts.Key(on ? UndoText.On : UndoText.Off));

    private static StepName? StepOf(JsonNode? step) =>
        step is JsonObject found && Enum.TryParse<ChangedField>(Text(found["field"]), out var field) && Enum.IsDefined(field)
            ? new StepName(field, Read(found["before"]), Read(found["after"]), KindOf(found["kind"]))
            : null;

    private static SensorKind? KindOf(JsonNode? kind) => Enum.TryParse<SensorKind>(Text(kind), out var found) && Enum.IsDefined(found) ? found : null;

    private static object? Read(JsonNode? value) => value switch
    {
        JsonObject count when count["count"] is JsonValue number && number.GetValueKind() == JsonValueKind.Number => number.GetValue<int>(),
        JsonObject named when named["unnamed"] is JsonObject item => new UnnamedItem(
            new ItemConfig { Id = Text(item["id"]) ?? "", Metric = Text(item["metric"]), Sensor = Text(item["sensor"]) }),
        JsonObject choice => Text(choice["choice"]) is { } key ? new ChoiceKey(key) : null,
        JsonValue one when one.GetValueKind() is JsonValueKind.True or JsonValueKind.False => one.GetValue<bool>(),
        JsonValue one when one.GetValueKind() == JsonValueKind.Number => one.GetValue<double>(),
        _ => Text(value),
    };

    private static string? Text(JsonNode? value) => value is JsonValue one && one.GetValueKind() == JsonValueKind.String ? one.GetValue<string>() : null;

    private static AgentChange? Of(string line)
    {
        var match = Line().Match(line);
        return match.Success
            && Enum.TryParse<AgentDid>(match.Groups["did"].Value, out var did)
            && DateTimeOffset.TryParseExact(match.Groups["at"].Value, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                ? new AgentChange(at, did, match.Groups["what"].Value.TrimEnd())
                : null;
    }

    // A line as thermi's logs write it: the time, the counter, the process, the level and the source, then the message,
    // whose kind Serilog quotes as it quotes any value that is not text.
    [GeneratedRegex(
        @"^(?<at>[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3} [+-][0-9]{2}:[0-9]{2}) \S+ [0-9]+ INF \S+: "
            + Opening + @"""?(?<did>[A-Za-z]+)""?" + Between + "(?<what>.*)$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex Line();
}
