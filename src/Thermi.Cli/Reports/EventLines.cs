using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Thermi.Cli.Reports;

/// <summary>
/// thermi's events among the event log's, as lines a person reads: each of its own source, and each of Windows' crash
/// events that names a process of thermi's, an event a block of its time, level, source and id, then its data, one a line.
/// What names the PC in an event's header, its computer and its user's SID, is left out.
/// </summary>
internal static partial class EventLines
{
    /// <summary>thermi's one source in the Application log.</summary>
    public const string Source = "thermi-sensors";

    /// <summary>The sources of Windows' events of a process that crashed, which a report keeps only where they name thermi's.</summary>
    public static IReadOnlyList<string> Crashes { get; } = ["Application Error", ".NET Runtime", "Windows Error Reporting"];

    private static readonly XNamespace Event = "http://schemas.microsoft.com/win/2004/08/events/event";

    /// <summary>thermi's events among <paramref name="events"/>, each one's XML, from <paramref name="since"/> on, oldest first.</summary>
    public static string Of(IEnumerable<string> events, DateTimeOffset since)
    {
        var text = new StringBuilder();
        foreach (var each in events.Select(Read).OfType<LoggedEvent>().Where(each => each.At >= since && Thermis(each)).OrderBy(each => each.At))
        {
            text.Append(CultureInfo.InvariantCulture, $"{each.At:yyyy-MM-ddTHH:mm:ss.fffZ} {each.Severity} {each.Provider} {each.Id}\n");
            foreach (var (name, value) in each.Data)
            {
                var lines = value.ReplaceLineEndings("\n").Trim('\n').Replace("\n", "\n    ", StringComparison.Ordinal);
                text.Append(name is null ? $"  {lines}\n" : $"  {name}: {lines}\n");
            }
        }

        return text.ToString();
    }

    private static bool Thermis(LoggedEvent each) =>
        each.Provider == Source || (Crashes.Contains(each.Provider) && each.Data.Any(data => ThermiProcess().IsMatch(data.Value)));

    // One that is no event, as a line cut short, is left out rather than failing the rest.
    private static LoggedEvent? Read(string xml)
    {
        try
        {
            var root = XElement.Parse(xml);
            var system = root.Element(Event + "System");
            var at = (string?)system?.Element(Event + "TimeCreated")?.Attribute("SystemTime");
            if (system is null || !DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time))
            {
                return null;
            }

            var data = root.Element(Event + "EventData")?.Elements(Event + "Data")
                .Select(each => ((string?)each.Attribute("Name"), each.Value)).ToList() ?? [];
            return new LoggedEvent(
                time.ToUniversalTime(),
                Level((string?)system.Element(Event + "Level")),
                (string?)system.Element(Event + "Provider")?.Attribute("Name") ?? "",
                (string?)system.Element(Event + "EventID") ?? "",
                data);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static string Level(string? level) => level switch
    {
        "1" => "Critical",
        "2" => "Error",
        "3" => "Warning",
        "5" => "Verbose",
        _ => "Information",
    };

    // thermi.exe, thermi-cli.exe or thermi-sensors.exe, by itself or ending a path, never inside another program's name.
    [GeneratedRegex(@"(?<![\w.-])thermi(-cli|-sensors)?\.exe\b", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ThermiProcess();

    private sealed record LoggedEvent(DateTimeOffset At, string Severity, string Provider, string Id, IReadOnlyList<(string? Name, string Value)> Data);
}
