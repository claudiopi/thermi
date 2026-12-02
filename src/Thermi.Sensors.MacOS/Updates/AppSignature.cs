using Thermi.Core.Updates;

namespace Thermi.Sensors.MacOS.Updates;

/// <summary>Why an app was refused, and whether for what it holds, which fetching it again cannot change.</summary>
internal sealed record Refusal(string Why, bool ForTheApp);

/// <summary>
/// Whether an app is thermi's to take, as Apple's <c>codesign</c> judges it with <see cref="MacSignature"/>
/// (docs/adr/0036-mac-updates-that-go-back.md). A build that names no team, as one signed ad hoc, refuses every app, which no check could tell from thermi's.
/// </summary>
internal static class AppSignature
{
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

        var ran = await Programs.RunAsync("/usr/bin/codesign", MacSignature.Verify(app, team), Bound, time, stop);
        return ran.Exit == 0 ? null
            : new Refusal($"its code signature is not thermi's of team {team}, notarized: {ran.Error}", ForTheApp: ran.Exit is Broken or Unsatisfied);
    }
}
