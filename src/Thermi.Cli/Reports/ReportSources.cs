namespace Thermi.Cli.Reports;

/// <summary>
/// The journal's entries of thermi's units as <c>journalctl -o json</c> writes them, one a line, and whether the system's
/// journal was among what was read, which only root and the members of <see cref="JournalLines.Groups"/> read; the
/// person's own units are read either way.
/// </summary>
internal sealed record JournalRead(IReadOnlyList<string> Lines, bool SystemRead);

/// <summary>
/// Where the system keeps its processes' core dumps: <c>coredumpctl</c>'s list, as its JSON, or null where systemd keeps
/// none; and apport's <c>.crash</c> files this user owns, each a file and no link, or null where apport keeps none.
/// </summary>
internal sealed record KeptCores(string? Coredumpctl, IReadOnlyList<string>? Apport)
{
    public static KeptCores None { get; } = new(null, null);

    /// <summary>Why <c>coredumpctl</c>, which is there, gave no list, or null where it gave one or is not there.</summary>
    public string? Unlisted { get; init; }
}
