using System.Text.RegularExpressions;

namespace Thermi.Core.Updates;

/// <summary>
/// What Apple's <c>codesign</c> is asked of thermi's app on a Mac, by the service before it swaps in a new one and by the
/// window before it links <c>thermi-cli</c> onto the PATH (<c>docs/adr/0036-mac-updates-that-go-back.md</c>): sealed whole, every program
/// in it too, as thermi's bundle, by a Developer ID certificate Apple issued to the build's team, and notarized.
/// </summary>
public static partial class MacSignature
{
    public const string BundleId = "io.github.claudiopi.thermi";

    /// <summary>
    /// The Developer ID team a build names in its metadata, or null where it names none, as one signed ad hoc, or none
    /// that is a team's ten letters and digits, which then trusts no app rather than any.
    /// </summary>
    public static string? TeamOf(IReadOnlyDictionary<string, string> metadata) =>
        metadata.TryGetValue("ThermiUpdatesTeam", out var named) && TeamId().IsMatch(named) ? named : null;

    /// <summary>What <c>codesign</c> is asked of <paramref name="app"/>: its exit is 0 for thermi's of <paramref name="team"/>.</summary>
    public static string[] Verify(string app, string team) => ["--verify", "--deep", "--strict", "--check-notarization", "-R=" + Requirement(team), app];

    // thermi's bundle, under a Developer ID application certificate (1.2.840.113635.100.6.1.13) below Apple's Developer
    // ID intermediate (1.2.840.113635.100.6.2.6), of the team in its subject's OU, which TeamOf took only as ten letters
    // and digits; and a notarization ticket, stapled or Apple's online.
    private static string Requirement(string team) =>
        $"identifier \"{BundleId}\" and notarized and anchor apple generic and certificate 1[field.1.2.840.113635.100.6.2.6] exists"
        + $" and certificate leaf[field.1.2.840.113635.100.6.1.13] exists and certificate leaf[subject.OU] = \"{team}\"";

    [GeneratedRegex("^[A-Z0-9]{10}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TeamId();
}
