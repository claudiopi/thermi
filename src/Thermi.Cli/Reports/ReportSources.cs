namespace Thermi.Cli.Reports;

/// <summary>
/// The folder of the logs the processes that run for the PC write, and why its logs are not read: there is none yet, or a
/// user could have changed it, and a link there could lead a report to any file the reporter reads.
/// </summary>
internal sealed record PcLogFolder(string Path, string? Unread = null);

/// <summary>
/// The journal's entries of thermi's units as <c>journalctl -o json</c> writes them, one a line, and whether the system's
/// journal was among what was read, which only root and the members of <see cref="JournalLines.Groups"/> read; the
/// person's own units are read either way.
/// </summary>
internal sealed record JournalRead(IReadOnlyList<string> Lines, bool SystemRead)
{
    /// <summary>How each run of <c>journalctl</c> that failed ended, and what it said.</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];
}

/// <summary>
/// Where the system keeps its processes' core dumps: <c>coredumpctl</c>'s list, as its JSON, or null where systemd keeps
/// none; and apport's <c>.crash</c> files this user owns, each a file and no link, or null where apport keeps none.
/// </summary>
internal sealed record KeptCores(string? Coredumpctl, IReadOnlyList<string>? Apport)
{
    public static KeptCores None { get; } = new(null, null);

    /// <summary>Why <c>coredumpctl</c>, which is there, gave no list, or null where it gave one or is not there.</summary>
    public string? Unlisted { get; init; }

    /// <summary>apport's <c>.crash</c> files other users own, as the service's own user does, which this user may not take.</summary>
    public IReadOnlyList<string> Elsewhere { get; init; } = [];
}
