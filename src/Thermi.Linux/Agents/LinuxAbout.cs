using Thermi.Core.Agents;
using Thermi.Core.Install;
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

    public static UpdateLine Updates()
    {
        var (apt, dnf) = (Text(AptSources), Text(DnfRepo));
        return SystemRepository.Line(Read(apt, dnf), apt, dnf);
    }

    public static AboutFacts Read() => Read(Text(AptSources), Text(DnfRepo));

    private static AboutFacts Read(string? apt, string? dnf) =>
        SystemRepository.About(BuildVersion.Of(typeof(LinuxAbout).Assembly), Installed, apt, dnf, FromAur);

    private static bool FromAur =>
        Directory.Exists(PacmanPackages) && Directory.EnumerateDirectories(PacmanPackages, "thermi-sensors-bin-*").Any();

    private static string? Text(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
}
