using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;
using Thermi.Tests.Agents;
using Thermi.Tests.Bridge;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The updates switch and channel (<c>docs/specs/017-updates-switch/spec.md</c>): each OS's state, the bridge's check after a change,
/// the updater's step while off, the repository files, the agents' status and the new version's notice.
/// </summary>
public sealed class UpdatesSwitchTests
{
    // A1: what each OS keeps, as facts, and the switch and the channel's row the window shows of them, "on|off lock channel
    // lock", a lock "-" where it may change and the channel "hidden" where its row is not shown. Windows' facts are the
    // build, then the policy's Updates and UpdateChannel and the install's, "_" a space; a Mac's the build, the state's
    // autoUpdates and channel, and whether the person owns the app; Linux's the repository file, the AUR, or a build that
    // tells of releases with its updates.json.
    [Theory] // Rows: each is one OS's fact R5, R6, R9, R10 or R15 names, or one operand of a policy over the install
    [InlineData("win built - - - -", "on - stable -")]
    [InlineData("win built - - 0 beta", "off - beta SwitchOff")]
    [InlineData("win built 1 - 0 -", "on Policy stable Policy")]
    [InlineData("win built - _Beta_ 0 stable", "off - beta Policy")]
    [InlineData("win built - other - beta", "on - stable Policy")]
    [InlineData("win tells - - 0 -", "off - hidden -")]
    [InlineData("win none - - - -", "off NotBuilt hidden -")]
    [InlineData("mac built - - own", "on - stable -")]
    [InlineData("mac built false beta own", "off - beta SwitchOff")]
    [InlineData("mac built true beta theirs", "off NotOwner beta NotOwner")]
    [InlineData("mac tells false - theirs", "off - hidden -")]
    [InlineData("mac none - - own", "off NotBuilt hidden -")]
    [InlineData("linux apt beta no", "off - beta SwitchOff")]
    [InlineData("linux dnf stable 1", "on - stable -")]
    [InlineData("linux aur", "off Aur hidden -")]
    [InlineData("linux tells false", "off - hidden -")]
    [InlineData("linux none", "off NoRepository hidden -")]
    public void TheUpdatesSwitchReadsEachOs(string facts, string shown)
    {
        var expected = shown.Split(' ');

        var updates = Switch([.. facts.Split(' ').Select(fact => fact == "-" ? null : fact.Replace('_', ' '))]);

        Assert.Equal(
            (expected[0] == "on", Lock(expected[1]), expected[2] == "hidden" ? null : expected[2] == "beta", Lock(expected[3])),
            (updates.On, updates.Lock, updates.Channel?.Beta, updates.Channel?.Lock));
        Assert.Equal(
            (updates.Lock is null && updates.Channel is null, updates.Lock is not null && expected[2] == "hidden"),
            (updates.NoticeOnly, !updates.Turns));
    }

    // A4: a host of each OS whose change ends as said turns the switch on or off, or picks a channel: the window asks it for
    // a check right after a change made that turns updates on or moves the channel, where thermi checks itself, the host
    // keeping About's once-a-minute limit; never on Linux, after an off, or after a prompt cancelled.
    [Theory]
    [InlineData(HostOs.Windows, "on", UpdatesChange.Done, 1)]
    [InlineData(HostOs.MacOS, "on", UpdatesChange.Done, 1)]
    [InlineData(HostOs.Linux, "on", UpdatesChange.Done, 0)]
    [InlineData(HostOs.Windows, "off", UpdatesChange.Done, 0)]
    [InlineData(HostOs.Windows, "on", UpdatesChange.Cancelled, 0)]
    [InlineData(HostOs.MacOS, "beta", UpdatesChange.Done, 1)]
    public async Task TurningUpdatesOnChecksWhereThermiChecks(HostOs os, string change, UpdatesChange ends, int checks)
    {
        using var folder = new SettingsFolder();
        await using var settings = await folder.LoadedAsync(new ThermiConfig());
        var host = new DesktopHost(new HostDesktop(os)) { Change = ends };
        var start = new PageStart(1, Texts.English, folder.Clock, new RecordedFeed([], ServiceState.Stopped), folder.File, NullLogger.Instance)
        {
            Load = _ => { },
        };
        using var bridge = new PageBridge(
            host, start, new WindowEditor(settings, _ => { }, folder.Log, folder.Clock), new ChartHistory(folder.Clock), _ => { });

        var answer = change == "beta" ? await bridge.SetUpdateChannel(beta: true) : await bridge.SetAutoUpdates(change == "on");

        Assert.Equal((ends, checks), (answer, host.Checks));
    }

    // A7: thermi's repository file, "apt|dnf channel enabled", with the person's own lines and CRLF line endings where said,
    // turned on or off or moved to a channel: only its enabled line, or its channel's, changes, and on apt the drop-in for
    // unattended-upgrades is written with on and deleted with off.
    [Theory] // Rows: each is one kind of file R10 names, already so or not, or one line a change keeps
    [InlineData("apt stable -", "off", "apt stable no")]
    [InlineData("apt stable no", "on", "apt stable -")]
    [InlineData("apt stable -", "on", "apt stable -")]
    [InlineData("apt stable no", "off", "apt stable no")]
    [InlineData("apt beta - own", "off", "apt beta no own")]
    [InlineData("apt stable yes own crlf", "off", "apt stable no own crlf")]
    [InlineData("dnf stable 1", "off", "dnf stable 0")]
    [InlineData("dnf beta 0 own", "on", "dnf beta 1 own")]
    [InlineData("dnf stable 0 crlf", "off", "dnf stable 0 crlf")]
    [InlineData("dnf stable -", "off", "dnf stable 0")]
    [InlineData("apt stable no", "beta", "apt beta no")]
    [InlineData("dnf beta 1 own crlf", "stable", "dnf stable 1 own crlf")]
    public void TheRepositoryFileTurnsOnAndOff(string file, string change, string after)
    {
        var kind = file.StartsWith("apt", StringComparison.Ordinal) ? RepositoryKind.Apt : RepositoryKind.Dnf;
        var text = RepoFile(file);

        var edit = change switch
        {
            "on" or "off" => RepositoryFile.Turn(kind, text, change == "on"),
            _ => new RepositoryEdit(RepositoryFile.Move(kind, text, change == Manifest.Beta), DropIn: null),
        };

        Assert.Equal(RepoFile(after), edit.Text);
        Assert.Equal(kind == RepositoryKind.Apt && change is "on" or "off" ? change == "on" : null, edit.DropIn);
    }

    [Fact(Skip = "Waiting for its code")]
    public void StatusSaysWhetherUpdatesAreAutomatic()
    {
        // A10, written in spec 017's tasks.
    }

    [Fact(Skip = "Waiting for its code")]
    public void TheSwitchTurnsTheNewVersionNoticeOff()
    {
        // A11, written in spec 017's tasks.
    }

    private static UpdatesSwitch Switch(string?[] facts) => facts[0] switch
    {
        "win" => UpdatesSwitch.OnWindows(
            UpdatePolicy.Of(facts[1] == "built", Number(facts[2]), facts[3], Number(facts[4]), facts[5]) with { Tells = facts[1] == "tells" }),
        "mac" => UpdatesSwitch.OnMac(facts[1] == "built", facts[1] == "tells", facts[2] is { } on ? bool.Parse(on) : null, facts[3], facts[4] == "own"),
        _ => UpdatesSwitch.OnLinux(
            facts[1] == "apt" ? RepoFile(string.Join(' ', facts[1..])) : null,
            facts[1] == "dnf" ? RepoFile(string.Join(' ', facts[1..])) : null,
            aur: facts[1] == "aur",
            tells: facts[1] == "tells",
            facts[1] == "tells" ? bool.Parse(facts[2]!) : null),
    };

    private static int? Number(string? value) => value is null ? null : int.Parse(value, CultureInfo.InvariantCulture);

    private static UpdatesLock? Lock(string name) => name == "-" ? null : Enum.Parse<UpdatesLock>(name);

    // A repository file as the package writes it, "apt|dnf channel enabled", "-" with no enabled line, with a person's own
    // lines where it says "own" and CRLF line endings where it says "crlf".
    private static string RepoFile(string described)
    {
        var parts = described.Split(' ');
        var (channel, own) = (parts[1], parts.Contains("own"));
        var text = parts[0] == "apt"
            ? $"{Only(own, "# The mirror I trust")}Types: deb\nURIs: https://updates.thermi.app/v1/linux/apt\nSuites: {channel}\n"
                + $"{Only(parts[2] != "-", $"Enabled: {parts[2]}")}Components: main\n{Only(own, "Architectures: amd64")}"
                + "Signed-By: /usr/share/keyrings/thermi.asc\n"
            : $"[thermi]\nname=thermi\n{Only(own, "; pinned by hand")}baseurl=https://updates.thermi.app/v1/linux/rpm/{channel}{(own ? "/" : "")}\n"
                + $"{Only(parts[2] != "-", $"enabled={parts[2]}")}gpgcheck=1\nrepo_gpgcheck=1\ngpgkey=file:///etc/pki/rpm-gpg/RPM-GPG-KEY-thermi\n"
                + $"{Only(own, "metadata_expire=6h")}auto_import_local_keys=1\n";
        return parts.Contains("crlf") ? text.Replace("\n", "\r\n", StringComparison.Ordinal) : text;
    }

    private static string Only(bool where, string line) => where ? line + "\n" : "";
}
