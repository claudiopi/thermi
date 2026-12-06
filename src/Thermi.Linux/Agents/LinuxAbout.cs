using Thermi.App.Releases;
using Thermi.Core.Agents;
using Thermi.Core.Install;
using Thermi.Core.Releases;
using Thermi.Core.Updates;

namespace Thermi.Linux.Agents;

/// <summary>
/// What About and status say on Linux: the build's version, the channel of the repository the packages added, and that
/// updates come from the system's own updater (docs/adr/0019-linux.md), as from the AUR's helper; a .deb or .rpm that added
/// no repository, and a build run from anywhere else, update from nothing.
/// </summary>
internal static class LinuxAbout
{
    // The files the packages' post-install writes.
    private const string AptSources = "/etc/apt/sources.list.d/thermi.sources";

    private const string DnfRepo = "/etc/yum.repos.d/thermi.repo";

    // Where the packages install thermi.
    private const string InstallFolder = "/usr/lib/thermi/";

    // pacman's record of what it installed, a folder per package and version: every AUR install of thermi has thermi-sensors-bin,
    // which holds thermi-cli and installs alone on a PC with no screen.
    private const string PacmanPackages = "/var/lib/pacman/local";

    public static bool Installed => AppContext.BaseDirectory.StartsWith(InstallFolder, StringComparison.Ordinal);

    /// <summary>
    /// Whether the person turned off the asks of GitHub for a newer release, which a PC with no repository of thermi's makes
    /// (docs/adr/0040-a-new-version-is-told-from-githubs-releases.md).
    /// </summary>
    public static bool NoticeOff() => Environment.GetEnvironmentVariable(ReleaseNotice.LinuxSwitch) == "0";

    /// <summary>The line on updates, which offers a restart into the version a package put <paramref name="inPlace"/> of this one.</summary>
    public static UpdateLine Updates(ReleaseVersion? inPlace = null)
    {
        var (apt, dnf) = (Text(AptSources), Text(DnfRepo));
        var about = Read(apt, dnf);
        var line = UpdateStatus.Installed(SystemRepository.Line(about, apt, dnf), ReleaseVersion.Parse(about.Version), inPlace);
        return ReleaseNotice.Line(line, ReleaseAsk.Newer(channel: about.Updates is not null, NoticeOff()));
    }

    public static AboutFacts Read() => Read(Text(AptSources), Text(DnfRepo));

    private static AboutFacts Read(string? apt, string? dnf) =>
        SystemRepository.About(BuildVersion.Of(typeof(LinuxAbout).Assembly), Installed, apt, dnf, FromAur);

    private static bool FromAur =>
        Directory.Exists(PacmanPackages) && Directory.EnumerateDirectories(PacmanPackages, "thermi-sensors-bin-*").Any();

    private static string? Text(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
}
