using Thermi.Core.Agents;

namespace Thermi.Core.Updates;

/// <summary>
/// The channel a Linux PC follows, as the repository file its package added names it: apt's suite, or the end of dnf's
/// address. A person who wants beta changes it there (docs/RELEASES.md).
/// </summary>
public static class SystemRepository
{
    /// <summary>
    /// beta where the file names it, else stable: the packages add stable, and a PC with no repository of thermi's, as one
    /// on the AUR, has no other.
    /// </summary>
    public static string Channel(string? aptSources, string? dnfRepo)
    {
        var named = Field(aptSources, "Suites:") ?? Field(dnfRepo, "baseurl=");
        return named?.TrimEnd('/').EndsWith("beta", StringComparison.Ordinal) == true ? "beta" : "stable";
    }

    /// <summary>
    /// What About and status say on Linux: a build the packages installed updates with the system, on the channel its
    /// repository names, or from the AUR, whose helper updates it with none; a .deb or .rpm that added no repository, and
    /// a build run from anywhere else, as from the repo, update from nothing and follow no channel.
    /// </summary>
    public static AboutFacts About(string? version, bool installed, string? aptSources, string? dnfRepo, bool aur) =>
        installed && (aur || (aptSources ?? dnfRepo) is not null)
            ? new(version, Channel(aptSources, dnfRepo), "system")
            : new(version, Channel: null, Updates: null);

    /// <summary>What About's line says of <paramref name="about"/>, and whether thermi's repository file is there.</summary>
    public static UpdateLine Line(AboutFacts about, string? aptSources, string? dnfRepo) =>
        about.Updates is null
            ? new(UpdateLineKind.NotUpdating, Beta: false)
            : new(UpdateLineKind.FromSystem, Beta: about.Channel == "beta") { Repository = (aptSources ?? dnfRepo) is not null };

    private static string? Field(string? text, string name) => text?.Split('\n').Select(line => line.Trim())
        .FirstOrDefault(line => line.StartsWith(name, StringComparison.Ordinal))?[name.Length..].Trim();
}
