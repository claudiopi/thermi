using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Thermi.Core.Privacy;

/// <summary>
/// What counts as personal in a text, one rule for a report and the repo's recordings alike: what <see cref="PersonalFacts"/>
/// gives, and what any text shows by its form, IPv4, IPv6 and MAC addresses, GUIDs as network adapters' ids are, Linux's
/// adapter names made of their MAC, a Windows or Entra account's SID, a user's folder of any name, a PC's default name, and
/// the value of an identity field, as a serial number's or a Wi-Fi's, whatever it is but null, empty or a placeholder. Each
/// becomes a placeholder of its kind, the same wherever it repeats.
/// Loopback and documentation addresses stay, as do a name inside a longer word and a version with a part past 255, as
/// Windows' and drivers' have; a four-part version whose parts could each be an address's goes, as no rule tells the two apart.
/// </summary>
public sealed class PersonalData
{
    // A fact, as the facts' groups come first, wins where a form matches too: the person's folder over any user's.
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

    // Words a short name may sit inside and stay: letters, digits and the underscore.
    private const string NotAWord = @"[\p{L}\p{N}_]";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly string[] Named = ["sid", "guid", "mac", "nic", "ipv4", "ipv6", "home", "pc", "value"];

    // Declared after what its constructor reads, as static fields start in the order they are written.
    private static readonly PersonalData ByForm = new(PersonalFacts.None, "");

    private readonly Regex _rule;
    private readonly IReadOnlyList<(int Group, string Kind, string Key)> _facts;
    private readonly IReadOnlyList<(int Group, string Kind)> _forms;
    private readonly Dictionary<(string Kind, string Key), string> _placed = [];
    private readonly Dictionary<string, int> _counted = new(StringComparer.Ordinal);

    /// <summary>
    /// The rule for a PC's texts: its facts, every form, and the settings' own keys, the ping's host and a monitor's id,
    /// whose values an older settings file or a log keeps beside the ones the facts name now.
    /// </summary>
    public PersonalData(PersonalFacts facts)
        : this(facts, "|pingHost|monitor")
    {
    }

    // A repo's made-up settings name monitors and hosts by the keys alone, so the repo's rule leaves those keys out.
    private PersonalData(PersonalFacts facts, string settingsKeys)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var known = Facts(facts);
        var forms = Forms.Replace("|KEYS", settingsKeys, StringComparison.Ordinal);
        var pattern = string.Concat(known.Select((fact, at) => $"(?<f{at}>{Literal(fact.Text)})|")) + forms;
        _rule = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, Patience);
        _facts = [.. known.Select((fact, at) => (_rule.GroupNumberFromName($"f{at}"), fact.Kind, fact.Key))];
        _forms = [.. Named.Select(name => (_rule.GroupNumberFromName(name), name))];
    }

    /// <summary>Each personal value <paramref name="text"/> shows by its form alone, as a repo's file, which knows no PC's facts.</summary>
    public static IReadOnlyList<string> Found(string text) =>
        [.. ByForm._rule.Matches(text).Where(match => ByForm.Personal(match) is not null).Select(match => match.Value)];

    /// <summary><paramref name="text"/> with each personal value replaced by its placeholder, the one it had in every text before.</summary>
    public string Scrub(string text) => _rule.Replace(text, match => Personal(match) is var (part, kind, key)
        ? string.Concat(match.Value.AsSpan(0, part.Index - match.Index), Placeholder(kind, key), match.Value.AsSpan(part.Index - match.Index + part.Length))
        : match.Value);

    // The part of a match that is personal, its kind and the key its placeholder is kept by; null for one that stays.
    private (Group Part, string Kind, string Key)? Personal(Match match)
    {
        foreach (var fact in _facts)
        {
            if (match.Groups[fact.Group].Success)
            {
                return (match.Groups[fact.Group], fact.Kind, fact.Key);
            }
        }

        var (number, form) = _forms.First(each => match.Groups[each.Group].Success);
        var part = match.Groups[number];
        var kind = form switch
        {
            "ipv4" => Address(part.Value, AddressFamily.InterNetwork) ? "ipv4" : null,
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

    // Each fact by its kind and the key its placeholder is kept by, the longest first, so a PC named for its person is the PC's.
    private static List<(string Text, string Kind, string Key)> Facts(PersonalFacts facts)
    {
        var folder = facts.Folders.FirstOrDefault(each => !string.IsNullOrWhiteSpace(each))?.ToLowerInvariant() ?? "";
        IEnumerable<(string? Text, string Kind, string? Key)> all =
        [
            .. facts.Folders.Select(each => (each, "folder", folder)),
            (facts.Pc, "pc", null), (facts.User, "user", null), (facts.PingHost, "ping-host", null),
            .. facts.Hosts.Select(each => (each, "pc", (string?)null)),
            .. facts.WiFi.Select(each => (each, "wifi", (string?)null)),
            .. facts.Monitors.Select(each => (each, "monitor", (string?)null)),
        ];
        return [.. all.Where(fact => !string.IsNullOrWhiteSpace(fact.Text))
            .Select(fact => (fact.Text!, fact.Kind, fact.Key ?? fact.Text!.ToLowerInvariant()))
            .DistinctBy(fact => fact.Item1.ToLowerInvariant())
            .OrderByDescending(fact => fact.Item1.Length)];
    }

    // A fact as a text holds it: whole, not inside a longer word, any case, and a path's each separator as one or two
    // backslashes, as JSON writes one, or a slash.
    private static string Literal(string text)
    {
        var pattern = new StringBuilder($"(?<!{NotAWord})");
        foreach (var each in text)
        {
            pattern.Append(each is '\\' or '/' ? @"(?:\\{1,2}|/)" : Regex.Escape(each.ToString()));
        }

        return pattern.Append($"(?!{NotAWord})").ToString();
    }
}
