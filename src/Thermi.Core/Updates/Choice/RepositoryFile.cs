namespace Thermi.Core.Updates.Choice;

public enum RepositoryKind
{
    /// <summary>apt's deb822 sources, <see cref="RepositoryFile.AptPath"/>.</summary>
    Apt,

    /// <summary>dnf's repo file, <see cref="RepositoryFile.DnfPath"/>.</summary>
    Dnf,
}

public sealed record Repository(RepositoryKind Kind, string Text);

/// <summary>
/// A repository file's text after a change, and what becomes of Debian's and Ubuntu's drop-in for unattended-upgrades:
/// written, deleted, or, for dnf's, left alone (null).
/// </summary>
public sealed record RepositoryEdit(string Text, bool? DropIn);

/// <summary>
/// The Linux switch's and channel's choice, kept in thermi's repository file: on is the repository enabled, the channel
/// its suite or the end of its address. A change rewrites one line alone, so every other line, a person's own and their
/// comments, and the file's line endings, stay as they were.
/// </summary>
public static class RepositoryFile
{
    public const string AptPath = "/etc/apt/sources.list.d/thermi.sources";

    public const string DnfPath = "/etc/yum.repos.d/thermi.repo";

    /// <summary>The drop-in that lets unattended-upgrades install thermi's versions as it does the system's.</summary>
    public const string DropInPath = "/etc/apt/apt.conf.d/52thermi-unattended";

    public const string DropIn = "Unattended-Upgrade::Origins-Pattern { \"origin=thermi\"; };\n";

    private const string AptEnabled = "Enabled";

    private const string DnfEnabled = "enabled";

    /// <summary>The repository from its files as read, null where missing: apt's where both are, as the channel's read.</summary>
    public static Repository? Of(string? aptSources, string? dnfRepo) =>
        aptSources is not null ? new(RepositoryKind.Apt, aptSources) : dnfRepo is not null ? new(RepositoryKind.Dnf, dnfRepo) : null;

    /// <summary>
    /// The channel the repository follows: beta where apt's <c>Suites</c>, or the last part of dnf's <c>baseurl</c>, says
    /// beta, else stable, as the packages add.
    /// </summary>
    public static string Channel(RepositoryKind kind, string text)
    {
        var named = Lines(text).Where(line => Named(kind, line, ChannelKey(kind))).Select(line => Field(kind, line.Content)!.Value).FirstOrDefault();
        return named?.TrimEnd('/').EndsWith(Manifest.Beta, StringComparison.Ordinal) == true ? Manifest.Beta : Manifest.Stable;
    }

    /// <summary>Whether the repository is enabled: apt's unless an <c>Enabled</c> line says no, dnf's unless <c>enabled</c> says 0.</summary>
    public static bool IsOn(RepositoryKind kind, string text) =>
        !Lines(text).Any(line => Named(kind, line, EnabledKey(kind)) && SaysNo(kind, Field(kind, line.Content)!.Value));

    /// <summary>
    /// The file turned on or off: apt's on drops its <c>Enabled</c> lines and off says <c>Enabled: no</c>; dnf's says
    /// <c>enabled=1</c> or <c>enabled=0</c>. A file already so is kept as it is.
    /// </summary>
    public static RepositoryEdit Turn(RepositoryKind kind, string text, bool on)
    {
        var dropIn = kind == RepositoryKind.Apt ? on : (bool?)null;
        if (IsOn(kind, text) == on)
        {
            return new(text, dropIn);
        }

        var lines = Lines(text);
        var enabled = Enumerable.Range(0, lines.Count).Where(at => Named(kind, lines[at], EnabledKey(kind))).ToList();
        if (kind == RepositoryKind.Apt && on)
        {
            enabled.AsEnumerable().Reverse().ToList().ForEach(lines.RemoveAt);
        }
        else if (enabled.Count > 0)
        {
            var value = kind == RepositoryKind.Apt ? "no" : on ? "1" : "0";
            enabled.ForEach(at => lines[at] = Replaced(kind, lines[at], value));
        }
        else
        {
            Insert(lines, kind, kind == RepositoryKind.Apt ? $"{AptEnabled}: no" : $"{DnfEnabled}=0");
        }

        return new(Join(lines), dropIn);
    }

    /// <summary>The file moved to the beta or the stable channel: apt's <c>Suites</c>, or the last part of dnf's <c>baseurl</c>.</summary>
    public static string Move(RepositoryKind kind, string text, bool beta)
    {
        var channel = beta ? Manifest.Beta : Manifest.Stable;
        var lines = Lines(text);
        var at = lines.FindIndex(line => Named(kind, line, ChannelKey(kind)));
        if (at < 0)
        {
            return text;
        }

        var value = Field(kind, lines[at].Content)!.Value;
        lines[at] = Replaced(kind, lines[at], kind == RepositoryKind.Apt ? channel : LastPart(value, channel));
        return Join(lines);
    }

    private static string LastPart(string address, string channel)
    {
        var slash = address.EndsWith('/') ? "/" : "";
        var path = address.TrimEnd('/');
        return $"{path[..(path.LastIndexOf('/') + 1)]}{channel}{slash}";
    }

    private static string ChannelKey(RepositoryKind kind) => kind == RepositoryKind.Apt ? "Suites" : "baseurl";

    private static string EnabledKey(RepositoryKind kind) => kind == RepositoryKind.Apt ? AptEnabled : DnfEnabled;

    private static bool Named(RepositoryKind kind, Line line, string name) =>
        Field(kind, line.Content) is { } field && field.Key.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static bool SaysNo(RepositoryKind kind, string value) =>
        value.ToUpperInvariant() is "NO" or "FALSE" or "OFF" || (kind == RepositoryKind.Dnf && value == "0");

    // A field's name and value, where the line holds one: not a comment, a section or an apt field's continuation.
    private static FieldLine? Field(RepositoryKind kind, string content)
    {
        if (content.Length == 0 || content[0] is '#' or ';' or '[' or ' ' or '\t')
        {
            return null;
        }

        var split = content.IndexOf(kind == RepositoryKind.Apt ? ':' : '=', StringComparison.Ordinal);
        if (split <= 0)
        {
            return null;
        }

        var at = split + 1;
        while (at < content.Length && content[at] is ' ' or '\t')
        {
            at++;
        }

        return new(content[..split].Trim(), content[at..].Trim(), at);
    }

    private static Line Replaced(RepositoryKind kind, Line line, string value) =>
        line with { Content = line.Content[..Field(kind, line.Content)!.At] + value };

    private static void Insert(List<Line> lines, RepositoryKind kind, string content)
    {
        var ending = lines.FirstOrDefault(line => line.Ending.Length > 0)?.Ending ?? "\n";
        var at = lines.FindIndex(line => Named(kind, line, ChannelKey(kind)));
        at = at < 0 ? lines.Count - 1 : at;
        while (at + 1 < lines.Count && lines[at + 1].Content is [' ' or '\t', ..])
        {
            at++;
        }

        if (at >= 0 && lines[at].Ending.Length == 0)
        {
            lines[at] = lines[at] with { Ending = ending };
            lines.Insert(at + 1, new(content, ""));
            return;
        }

        lines.Insert(at + 1, new(content, ending));
    }

    private static List<Line> Lines(string text)
    {
        var lines = new List<Line>();
        for (var start = 0; start < text.Length;)
        {
            var end = text.IndexOf('\n', start);
            if (end < 0)
            {
                lines.Add(new(text[start..], ""));
                break;
            }

            var crlf = end > start && text[end - 1] == '\r';
            lines.Add(new(text[start..(crlf ? end - 1 : end)], crlf ? "\r\n" : "\n"));
            start = end + 1;
        }

        return lines;
    }

    private static string Join(List<Line> lines) => string.Concat(lines.Select(line => line.Content + line.Ending));

    private sealed record Line(string Content, string Ending);

    private sealed record FieldLine(string Key, string Value, int At);
}
