namespace Thermi.Sensors.MacOS.Updates;

/// <summary>Why an app was refused, and whether for what it holds, which fetching it again cannot change.</summary>
internal sealed record Refusal(string Why, bool ForTheApp);

/// <summary>
/// Whether an app is thermi's to take, as Apple's <c>codesign</c> judges it (docs/adr/0026-mac-updates.md): sealed whole,
/// every program in it too, as thermi's bundle, by a Developer ID certificate Apple issued to the build's team, and
/// notarized. A build that names no team, as one signed ad hoc, refuses every app, which no check could tell from thermi's.
/// </summary>
internal static class AppSignature
{
    public const string BundleId = "io.github.claudiopi.thermi";

    // codesign's verdicts on the code: its signature is broken or missing, or whole but not the requirement's. Any other
    // exit, as a usage error, says nothing of the app, which the next check asks again.
    public const int Broken = 1;

    public const int Unsatisfied = 3;

    // codesign asks Apple for a ticket that is not stapled, which a slow network may hold back this long.
    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(2);

    public static string NoTeam => "this build of thermi is signed ad hoc and names no Developer ID team, so no app's signature can be checked against it";

    /// <summary>Why <paramref name="app"/> is not thermi's of <paramref name="team"/>, or null when it is.</summary>
    public static async Task<Refusal?> RefusalAsync(string app, string? team, TimeProvider time, CancellationToken stop)
    {
        if (team is null)
        {
            return new Refusal(NoTeam, ForTheApp: false);
        }

        var ran = await Programs.RunAsync("/usr/bin/codesign", Verify(app, team), Bound, time, stop);
        return ran.Exit == 0 ? null
            : new Refusal($"its code signature is not thermi's of team {team}, notarized: {ran.Error}", ForTheApp: ran.Exit is Broken or Unsatisfied);
    }

    /// <summary>What <c>codesign</c> is asked of <paramref name="app"/>: its exit is 0 for thermi's of <paramref name="team"/>.</summary>
    public static string[] Verify(string app, string team) => ["--verify", "--deep", "--strict", "--check-notarization", "-R=" + Requirement(team), app];

    // thermi's bundle, under a Developer ID application certificate (1.2.840.113635.100.6.1.13) below Apple's Developer
    // ID intermediate (1.2.840.113635.100.6.2.6), of the team in its subject's OU, which MacUpdateBuild took only as ten
    // letters and digits; and a notarization ticket, stapled or Apple's online.
    private static string Requirement(string team) =>
        $"identifier \"{BundleId}\" and notarized and anchor apple generic and certificate 1[field.1.2.840.113635.100.6.2.6] exists"
        + $" and certificate leaf[field.1.2.840.113635.100.6.1.13] exists and certificate leaf[subject.OU] = \"{team}\"";
}
