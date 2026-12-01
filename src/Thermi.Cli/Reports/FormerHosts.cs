using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Thermi.Cli.Reports;

/// <summary>
/// The hosts the ping had before, which only thermi's logs keep: each line the ping writes when what it gets back changes,
/// <c>Ping {Host}: {Outcome}</c> or <c>Ping {Host} failed</c>, and each edit of <c>pingHost</c> an agent made, which the
/// agents' log keeps as the agent wrote it.
/// </summary>
internal static partial class FormerHosts
{
    private const string Changed = " changed: ";

    /// <summary>Each host <paramref name="lines"/> name, in the order they name them.</summary>
    public static IEnumerable<string> In(IEnumerable<string> lines) => lines.SelectMany(Hosts);

    private static IEnumerable<string> Hosts(string line)
    {
        if (Ping().Match(line) is { Success: true } ping)
        {
            return [ping.Groups["host"].Value];
        }

        var at = line.IndexOf(Changed, StringComparison.Ordinal);
        return at >= 0 && line.Contains("\"pingHost\"", StringComparison.Ordinal) ? Edited(line[(at + Changed.Length)..]) : [];
    }

    // An edit, or a list of them, as the agent wrote it, its fields in any order.
    private static IEnumerable<string> Edited(string edit)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(edit);
        }
        catch (JsonException)
        {
            return [];
        }

        IEnumerable<JsonNode?> edits = node is JsonArray many ? many : [node];
        return edits.OfType<JsonObject>()
            .Where(each => each["field"] is JsonValue { } field && field.TryGetValue<string>(out var named) && named == "pingHost")
            .Select(each => each["value"] is JsonValue { } value && value.TryGetValue<string>(out var host) ? host : null)
            .OfType<string>();
    }

    // As AppLog writes the ping's lines through thermi's log line: its time, counter, process, level and source first.
    [GeneratedRegex(@"\b(?:INF|WRN) \S+: Ping (?<host>\S+)(?:: \S+| failed)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Ping();
}
