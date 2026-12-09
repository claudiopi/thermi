using System.Globalization;
using Thermi.Core.Agents;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Tray;
using Thermi.Core.Translations;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;

namespace Thermi.Tests.Agents;

/// <summary>What status and About say of the version, the channel and the updates on Linux, from the repository's file the packages wrote.</summary>
public sealed class StatusAboutTests
{
    [Theory]
    [InlineData("Types: deb\nURIs: https://u/v1/linux/apt\nSuites: beta\nComponents: main\n", null, "beta")]
    [InlineData("Types: deb\nURIs: https://u/v1/linux/apt\nSuites: stable\nComponents: main\n", null, "stable")]
    [InlineData(null, "[thermi]\nname=thermi\nbaseurl=https://u/v1/linux/rpm/beta/\ngpgcheck=1\n", "beta")]
    [InlineData("Types: deb\nURIs: https://u/v1/linux/apt\n", null, "stable")]
    public void StatusSaysTheChannelTheRepositoryNames(string? aptSources, string? dnfRepo, string channel)
    {
        var facts = new AgentFacts(ServiceState.Running, Installed: true, Taken: false, Latest: null, Settings: null)
        {
            Os = HostOs.Linux,
            About = SystemRepository.About("1.2.3", installed: true, aptSources, dnfRepo, aur: false),
        };

        var answer = AgentStatus.Of(facts);

        Assert.Equal(("1.2.3", channel, "system"), (answer.Version, answer.Channel, answer.Updates));
    }

    // About on Linux says what status says: a build the packages installed updates with the system's, on the channel the
    // repository names, or with none, as from the AUR, whose helper updates it; a .deb or .rpm that added no repository,
    // and a build run from the repo, update from nothing and name no channel, whatever repository the PC has. Each
    // language says it, and the window's welcome names the repository where it is.
    [Theory] // Rows: installed from apt's beta, from dnf's stable, from the AUR, by a package with no repository, and from the repo.
    [InlineData(true, "Suites: beta\n", false, false, UpdateLineKind.FromSystem, true)]
    [InlineData(true, "baseurl=https://u/v1/linux/rpm/stable/\n", true, false, UpdateLineKind.FromSystem, false)]
    [InlineData(true, null, false, true, UpdateLineKind.FromSystem, false)]
    [InlineData(true, null, false, false, UpdateLineKind.NotUpdating, false)]
    [InlineData(false, "Suites: beta\n", false, false, UpdateLineKind.NotUpdating, false)]
    public void AboutOnLinuxSaysWhatStatusSays(bool installed, string? repository, bool dnf, bool aur, UpdateLineKind kind, bool beta)
    {
        var (aptSources, dnfRepo) = dnf ? ((string?)null, repository) : (repository, null);
        var about = SystemRepository.About("1.2.3", installed, aptSources, dnfRepo, aur);
        var line = SystemRepository.Line(about, aptSources, dnfRepo);
        var status = AgentStatus.Of(new AgentFacts(ServiceState.Running, Installed: true, Taken: false, Latest: null, Settings: null)
        {
            Os = HostOs.Linux,
            About = about,
        });

        Assert.Equal((kind, beta), (line.Kind, line.Beta));
        Assert.Equal((line.Kind == UpdateLineKind.FromSystem, line.Beta), (status.Updates == "system", status.Channel == "beta"));
        Assert.All(Texts.Languages, language =>
        {
            var format = new ValueFormat(Texts.Of(language), CultureInfo.GetCultureInfo(language));
            var shown = WindowFacts.About(
                "1.2.3", CultureInfo.InvariantCulture, line, UpdatesSwitch.OnLinux(aptSources, dnfRepo, aur, tells: false, null), format, TimeZoneInfo.Utc);
            Assert.Equal((true, installed && repository is not null), (shown.Updates.Length > 0, shown.Repository));
        });
    }
}
