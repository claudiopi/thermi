using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Thermi.Core.Install;

namespace Thermi.Core.Privacy;

/// <summary>
/// What counts as personal in a text, one rule for a report and the repo's recordings alike: what <see cref="PersonalFacts"/>
/// gives, and what any text shows by its form, IPv4, IPv6 and MAC addresses, GUIDs as network adapters' ids are, Linux's
/// adapter names made of their MAC, a Windows or Entra account's SID, a user's folder of any name, a PC's default name, and
/// the value of an identity field, as a serial number's or a Wi-Fi's, whatever it is but null, empty or a placeholder. Each
/// becomes a placeholder of its kind, the same wherever it repeats.
/// Loopback and documentation addresses stay, as do a name inside a longer word, a version with a part past 255, as
/// Windows' and drivers' have, and thermi's own; another four-part version whose parts could each be an address's goes, as
/// no rule tells the two apart.
/// </summary>
/// <remarks>
/// The facts are found as plain text, apart from the forms, and both a line at a time, so neither a PC that knows many Wi-Fi
/// networks nor a long log makes one search that runs out of time; each line as written, and as its reader may see it, with URL's and JSON's
/// escapes undone layer after layer (<see cref="EscapedText"/>), so an escape before or inside a value hides it from neither.
/// </remarks>
public sealed class PersonalData
{
    private const string Forms =
        @"(?<sid>\bS-1-(?:5-21|12-1)(?:-\d+){3,4}\b)"
        + @"|(?<guid>(?<![0-9A-F])(?!00000000-0000-4000-8000-)[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}(?![0-9A-F]))"
        + @"|(?<mac>\b(?:[0-9A-F]{2}[:-]){5}[0-9A-F]{2}\b)"
        + @"|(?<nic>\b(?:enx|wlx)[0-9A-F]{12}\b)"
        + @"|(?<ipv4>(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?!\d|\.\d))"
        + @"|(?<ipv6>(?<![\w:.])(?:[0-9A-F]{0,4}:){2,7}(?:\d{1,3}(?:\.\d{1,3}){3}|[0-9A-F]{0,4})(?![\w:]|\.\d))"
        + @"|(?:\b[A-Z]:(?:\\|/)+Users(?:\\|/)+|/home/)(?!(?:Public|Default)\b)(?<home>[^\\/\s""'<>:;,|*?\[\]]+)"
        + @"|(?<pc>\b(?:DESKTOP|LAPTOP)-[A-Z0-9]{7}\b)"
        + @"|""(?<key>(?:machine|computer|host|user)_?name|ssid|serial|serialNumber|serial_number|KEYS)""\s*:\s*"
        + @"(?:""(?!\[[a-z-]+-\d+\]"")(?<value>(?:[^""\\]|\\.)+)""|(?<value>-?\d[\d.eE+-]*))";

    // The most one line may take, which only a text made to stall a search reaches.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly string[] Named = ["sid", "guid", "mac", "nic", "ipv4", "ipv6", "home", "pc", "value"];

    // thermi's own four-part version, every assembly of a build's, as Windows' crash events name the program's.
    private static readonly string Own = BuildVersion.FileOf(typeof(PersonalData).Assembly);

    private static readonly Regex Everywhere = Rule("|pingHost|monitor");

    // A repo's made-up settings name monitors and hosts by the keys alone, so the repo's rule leaves those keys out.
    private static readonly Regex InRepo = Rule("");

    // Declared after what its constructor reads, as static fields start in the order they are written.
    private static readonly PersonalData ByForm = new(PersonalFacts.None, InRepo);

    private readonly Regex _rule;
    private readonly IReadOnlyList<(int Group, string Form)> _forms;
    private readonly IReadOnlyList<Fact> _facts;
    private readonly Dictionary<(string Kind, string Key), string> _placed = [];
    private readonly Dictionary<string, int> _counted = new(StringComparer.Ordinal);

    /// <summary>
    /// The rule for a PC's texts: its facts, every form, and the settings' own keys, the ping's host and a monitor's id,
    /// whose values an older settings file or a log keeps beside the ones the facts name now.
    /// </summary>
    public PersonalData(PersonalFacts facts)
        : this(facts, Everywhere)
    {
    }

    private PersonalData(PersonalFacts facts, Regex rule)
    {
        ArgumentNullException.ThrowIfNull(facts);
        _rule = rule;
        _forms = [.. Named.Select(name => (rule.GroupNumberFromName(name), name))];
        _facts = Facts(facts);
    }

    /// <summary>Each personal value <paramref name="text"/> shows by its form alone, as a repo's file, which knows no PC's facts.</summary>
    public static IReadOnlyList<string> Found(string text) =>
        [.. text.Split('\n').SelectMany(EscapedText.Levels).SelectMany(line => ByForm._rule.Matches(line.Text))
            .Where(match => ByForm.Personal(match) is not null).Select(match => match.Value)];

    /// <summary>
    /// <paramref name="text"/> with each personal value replaced by its placeholder, the one it had in every text before; the
    /// text itself where it has none. A line the forms take longer than a search may to read throws a
    /// <see cref="RegexMatchTimeoutException"/>.
    /// </summary>
    public string Scrub(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var found = new List<Hit>();
        for (var start = 0; start < text.Length;)
        {
            var end = text.IndexOf('\n', start) is var newline and >= 0 ? newline : text.Length;
            foreach (var line in EscapedText.Levels(text[start..end]))
            {
                found.AddRange(HitsIn(line.Text).Select(hit => Placed(hit, line, text, start)));
            }

            start = end + 1;
        }

        return found.Count == 0 ? text : Replaced(text, found);
    }

    // Each fact and form a line holds.
    private IEnumerable<Hit> HitsIn(string line)
    {
        foreach (var fact in FactsIn(line))
        {
            yield return fact;
        }

        for (var match = _rule.Match(line); match.Success; match = match.NextMatch())
        {
            if (Personal(match) is var (part, kind, key))
            {
                var quote = match.Groups["value"].Success && line[part.Index - 1] != '"' ? "\"" : "";
                yield return new Hit(match.Index, match.Length, Known: false, part.Index, part.Length, kind, key, quote);
            }
        }
    }

    // A hit where it was written in the whole text, escapes and all. A number's placeholder is quoted as its key is written,
    // as \" in JSON within a JSON string, so the text stays JSON.
    private static Hit Placed(Hit hit, EscapedText line, string text, int offset)
    {
        var (start, length) = line.Written(hit.Start, hit.Length);
        var (part, partLength) = line.Written(hit.Part, hit.PartLength);
        var quote = hit.Quote.Length == 0 ? "" : text.Substring(offset + start, line.Written(hit.Start, 1).Length);
        return hit with { Start = offset + start, Length = length, Part = offset + part, PartLength = partLength, Quote = quote };
    }

    // Each hit from the left, a fact before a form where both start, and the longer first, as one search would take them. One
    // that starts within another's, as the same value found as written and as read, adds only what reaches past it, its own
    // placeholder for the rest of its value. A number a field held becomes a quoted placeholder, so its JSON stays JSON.
    private string Replaced(string text, List<Hit> found)
    {
        var scrubbed = new StringBuilder(text.Length);
        var at = 0;
        foreach (var hit in found.OrderBy(hit => hit.Start).ThenByDescending(hit => hit.Known).ThenByDescending(hit => hit.Length))
        {
            var end = hit.Start + hit.Length;
            if (end <= at)
            {
                continue;
            }

            var part = Math.Max(at, hit.Part);
            var partEnd = hit.Part + hit.PartLength;
            scrubbed.Append(text, at, part - at);
            if (partEnd > part)
            {
                var placeholder = Placeholder(hit.Kind, hit.Key);
                scrubbed.Append(hit.Quote).Append(placeholder).Append(hit.Quote);
            }

            at = Math.Max(part, partEnd);
            scrubbed.Append(text, at, end - at);
            at = end;
        }

        return scrubbed.Append(text, at, text.Length - at).ToString();
    }

    private List<Hit> FactsIn(string text) =>
        [.. _facts.SelectMany(fact => fact.Spellings.SelectMany(written => Whole(text, written)
            .Select(at => new Hit(at, written.Length, Known: true, at, written.Length, fact.Kind, fact.Key, Quote: ""))))];

    // Each place a fact is in the text as written, in any case, and not inside a longer word.
    private static IEnumerable<int> Whole(string text, string written)
    {
        for (var at = text.IndexOf(written, StringComparison.OrdinalIgnoreCase);
             at >= 0;
             at = text.IndexOf(written, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if ((at == 0 || !Wordy(text[at - 1])) && (at + written.Length == text.Length || !Wordy(text[at + written.Length])))
            {
                yield return at;
            }
        }
    }

    // The part of a match that is personal, its kind and the key its placeholder is kept by; null for one that stays.
    private (Group Part, string Kind, string Key)? Personal(Match match)
    {
        var (number, form) = _forms.First(each => match.Groups[each.Group].Success);
        var part = match.Groups[number];
        var kind = form switch
        {
            "ipv4" => part.Value != Own && Address(part.Value, AddressFamily.InterNetwork) ? "ipv4" : null,
            "ipv6" => Address(part.Value, AddressFamily.InterNetworkV6) ? "ipv6" : null,
            "home" => "user",
            "value" => KindOf(match.Groups["key"].Value),
            _ => form,
        };
        return kind is null ? null : (part, kind, part.Value.ToLowerInvariant());
    }

    private string Placeholder(string kind, string key)
    {
        if (!_placed.TryGetValue((kind, key), out var placeholder))
        {
            var count = _counted.GetValueOrDefault(kind) + 1;
            _counted[kind] = count;
            placeholder = string.Create(CultureInfo.InvariantCulture, $"[{kind}-{count}]");
            _placed[(kind, key)] = placeholder;
        }

        return placeholder;
    }

    // An address that names a PC or a network: loopback, the unspecified one and the documentation ranges name none, and
    // four numbers with one past 255 are a version, not an address.
    private static bool Address(string text, AddressFamily family)
    {
        if (family == AddressFamily.InterNetwork && text.Split('.').Any(part => int.Parse(part, CultureInfo.InvariantCulture) > 255))
        {
            return false;
        }

        if (!IPAddress.TryParse(text, out var address) || address.AddressFamily != family || IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.Any))
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        return family == AddressFamily.InterNetwork
            ? !(bytes is [192, 0, 2, _] or [198, 51, 100, _] or [203, 0, 113, _])
            : !(bytes is [0x20, 0x01, 0x0d, 0xb8, ..]);
    }

    private static string KindOf(string key) => key.ToLowerInvariant() switch
    {
        "ssid" => "wifi",
        "pinghost" => "ping-host",
        "monitor" => "monitor",
        var serial when serial.StartsWith("serial", StringComparison.Ordinal) => "serial",
        var user when user.StartsWith("user", StringComparison.Ordinal) => "user",
        _ => "pc",
    };

    // Each fact by its kind and the key its placeholder is kept by, the person's folder by its first path's, as its full path
    // and its short form are one folder.
    private static List<Fact> Facts(PersonalFacts facts)
    {
        var folder = facts.Folders.FirstOrDefault(each => !string.IsNullOrWhiteSpace(each))?.ToLowerInvariant() ?? "";
        IEnumerable<(string? Text, string Kind, string? Key)> all =
        [
            .. facts.Folders.Select(each => (each, "folder", folder)),
            (facts.Pc, "pc", null), (facts.User, "user", null),
            .. facts.Hosts.Select(each => (each, "pc", (string?)null)),
            .. facts.PingHosts.Select(each => (each, "ping-host", (string?)null)),
            .. facts.WiFi.Select(each => (each, "wifi", (string?)null)),
            .. facts.Monitors.Select(each => (each, "monitor", (string?)null)),
        ];
        return [.. all.Where(fact => !string.IsNullOrWhiteSpace(fact.Text))
            .DistinctBy(fact => fact.Text!.ToLowerInvariant())
            .Select(fact => new Fact(Written(fact.Text!), fact.Kind, fact.Key ?? fact.Text!.ToLowerInvariant()))];
    }

    // A fact as a text holds it: a path's separators each a backslash, two as JSON writes one, or a slash.
    private static string[] Written(string text) =>
        text.AsSpan().IndexOfAny('\\', '/') < 0
            ? [text]
            : [.. new[] { @"\", @"\\", "/" }
                .Select(separator => text.Replace("\\", separator, StringComparison.Ordinal).Replace("/", separator, StringComparison.Ordinal))
                .Distinct()];

    // Letters, digits and the underscore, which a short name may sit among and stay.
    private static bool Wordy(char each) => each == '_' || char.IsLetter(each) || char.IsNumber(each);

    private static Regex Rule(string settingsKeys) => new(
        Forms.Replace("|KEYS", settingsKeys, StringComparison.Ordinal),
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture | RegexOptions.Compiled,
        Patience);

    private sealed record Fact(IReadOnlyList<string> Spellings, string Kind, string Key);

    // Where a value starts and how long it is, the part a placeholder takes, the whole of a fact and a form's value, and the
    // quote a number's placeholder takes on each side, as its key's is written.
    private sealed record Hit(int Start, int Length, bool Known, int Part, int PartLength, string Kind, string Key, string Quote);
}
