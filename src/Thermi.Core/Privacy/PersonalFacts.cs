namespace Thermi.Core.Privacy;

/// <summary>
/// What names this PC and its person that only the PC knows, and no pattern finds in a text: its name, the person's name and
/// folder, by its full path and its 8.3 short form, the Wi-Fi networks it knows, and from the settings and the logs the
/// monitors' ids and the hosts pinged. A repo's files have none.
/// </summary>
public sealed record PersonalFacts
{
    public static PersonalFacts None { get; } = new();

    public string? Pc { get; init; }

    /// <summary>The PC's other names, past the 15 letters of <see cref="Pc"/>: its DNS host name, and its domain's.</summary>
    public IReadOnlyList<string> Hosts { get; init; } = [];

    public string? User { get; init; }

    /// <summary>The person's folder, by each path that names it, as its full path and its 8.3 short form, which are one folder.</summary>
    public IReadOnlyList<string> Folders { get; init; } = [];

    public IReadOnlyList<string> WiFi { get; init; } = [];

    /// <summary>The monitors' ids, as <see cref="Settings.SnapConfig.Monitor"/> holds them.</summary>
    public IReadOnlyList<string> Monitors { get; init; } = [];

    /// <summary>The ping's host now, and each it had that a log names.</summary>
    public IReadOnlyList<string> PingHosts { get; init; } = [];
}
