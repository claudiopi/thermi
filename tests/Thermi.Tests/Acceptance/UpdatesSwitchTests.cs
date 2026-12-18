using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Thermi.App.Releases;
using Thermi.App.Window;
using Thermi.Core.Bridge;
using Thermi.Core.Look;
using Thermi.Core.Releases;
using Thermi.Core.Settings;
using Thermi.Core.Translations;
using Thermi.Core.Tray;
using Thermi.Core.Updates;
using Thermi.Core.Updates.Choice;
using Thermi.Tests.Agents;
using Thermi.Tests.Bridge;
using Thermi.Tests.Contract;

namespace Thermi.Tests.Acceptance;

/// <summary>
/// The updates switch and channel (<c>docs/specs/017-updates-switch/spec.md</c>): each OS's state, the bridge's check after a change,
/// the updater's step while off, the repository files, the agents' status and the new version's notice.
/// </summary>
public sealed class UpdatesSwitchTests
{
    private static readonly DateTimeOffset Started = new(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);

    // A1: what each OS keeps, as facts, and the switch and the channel's row the window shows of them, "on|off lock channel
    // lock", a lock "-" where it may change and the channel "hidden" where its row is not shown. Windows' facts are the
    // build, then the policy's Updates and UpdateChannel and the install's, "_" a space; a Mac's the build, the state's
    // autoUpdates and channel, and whether the person owns the app; Linux's the repository file, the AUR, or neither.
    [Theory] // Rows: each is one OS's fact R5, R6, R9, R10 or R15 names, or one operand of a policy over the install
    [InlineData("win built - - 0 beta", "off - beta SwitchOff")]
    [InlineData("win built 1 - 0 -", "on Policy stable Policy")]
    [InlineData("win built - _Beta_ 0 stable", "off - beta Policy")]
    [InlineData("win built - other - beta", "on - stable Policy")]
    [InlineData("win none - - - -", "off NotBuilt hidden -")]
    [InlineData("mac built false beta own", "off - beta SwitchOff")]
    [InlineData("mac built true beta theirs", "off NotOwner beta NotOwner")]
    [InlineData("mac tells - - theirs", "on - hidden -")]
    [InlineData("linux apt beta no", "off - beta SwitchOff")]
    [InlineData("linux dnf stable 1", "on - stable -")]
    [InlineData("linux aur", "off Aur hidden -")]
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

    // A4: a host of each OS whose change is made turns the switch on or picks a channel: the window asks it for a check right
    // after, where thermi checks itself, the host keeping About's once-a-minute limit; never on Linux.
    [Theory] // Rows: each OS's host, which alone says whether thermi checks itself, and a channel picked on a Mac rather than the switch
    [InlineData(HostOs.Windows, "on", UpdatesChange.Done, 1)]
    [InlineData(HostOs.MacOS, "beta", UpdatesChange.Done, 1)]
    [InlineData(HostOs.Linux, "on", UpdatesChange.Done, 0)]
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
    [InlineData("apt stable no", "on", "apt stable -")]
    [InlineData("apt beta - own", "off", "apt beta no own")]
    [InlineData("apt stable yes own crlf", "off", "apt stable no own crlf")]
    [InlineData("dnf beta 1 own", "off", "dnf beta 0 own")]
    [InlineData("dnf stable 0 crlf", "on", "dnf stable 1 crlf")]
    [InlineData("dnf stable -", "on", "dnf stable -")]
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

    // A10: the switch as the host reads it, in A1's facts, and what status answers of it, "autoUpdates updateChannel", "-" for
    // none: on or off as the policy or the person's choice says, the channel of the window's row, stable where the switch
    // holds only the notice of a new version, which asks for a stable release whatever channel is left behind, and nothing
    // where nothing of thermi's is to turn. thermi-cli and MCP answer alike, the answer keeps the grown schema, and no tool
    // takes either.
    [Theory] // Rows: a policy's on over the install's off with its beta, a notice turned off over a beta left behind, nothing to turn
    [InlineData("win built 1 beta 0 stable", "on beta")]
    [InlineData("mac tells false beta own", "off stable")]
    [InlineData("linux aur", "- -")]
    public async Task StatusSaysWhetherUpdatesAreAutomatic(string facts, string answered)
    {
        using var rig = new AgentRig { Updates = Switch([.. facts.Split(' ').Select(fact => fact == "-" ? null : fact)]) };
        var expected = answered.Split(' ').Select(word => word == "-" ? null : word).ToArray();

        var status = (await rig.RunAsync("status")).Json;
        await McpSession.RunAsync(rig, async session =>
        {
            var mcp = McpSession.Answer((await session.CallAsync("status")).Text);
            var tools = await session.Client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal((expected[0], expected[1]), ((string?)mcp["autoUpdates"], (string?)mcp["updateChannel"]));
            Assert.DoesNotContain(
                tools,
                tool => tool.JsonSchema.GetRawText() is var input
                    && (input.Contains("autoUpdates", StringComparison.Ordinal) || input.Contains("updateChannel", StringComparison.Ordinal)));
        });

        Assert.Equal((expected[0], expected[1]), ((string?)status["autoUpdates"], (string?)status["updateChannel"]));
        var schema = JsonNode.Parse(await File.ReadAllTextAsync(
            Path.Combine(TestFiles.Root, "docs", "agents", "schema", "status.schema.json"), TestContext.Current.CancellationToken))!;
        Assert.Empty(SchemaCheck.Findings(schema, status, "status"));
    }

    // A11: a build with no update channel that tells of releases, on each OS the switch's own source, Windows' install value
    // beneath the policy, a Mac's state and Linux's updates.json, turned off and then on as the window turns it: off, the
    // notice of a new version asks GitHub nothing and hides the version it found, though an ask is due; on again, it asks.
    [Fact]
    public async Task TheSwitchTurnsTheNewVersionNoticeOff()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("thermi-notice-").FullName;
        try
        {
            using var github = new ReleaseNoticeTests.FakeGitHub("{\"tag_name\":\"v0.9.6\"}");
            var linux = new NoticeFile(Path.Combine(folder, UpdatesFile.FileName));
            foreach (var (os, source) in ((string Os, string Source)[])[
                ("win", "Windows' install value"), ("mac", "a Mac's state"), ("linux", "Linux's updates.json")])
            {
                var on = false;
                await linux.WriteAsync(on, NullLogger.Instance, cancel);
                UpdatesSwitch Shown()
                {
                    return NoticeSwitch(os, on, linux);
                }

                // What an ask two days ago found, which shows only while the notice is on.
                var file = Path.Combine(folder, $"{os}-release.json");
                await File.WriteAllTextAsync(file, new ReleaseNews(Started.AddDays(-2), new ReleaseVersion(0, 9, 5)).Write(), cancel);
                var time = new FakeTimeProvider(Started);
                var watch = new ReleaseWatch(new ReleaseAsk(ReleaseNotice.Latest, () => github, file, "0.9.4", () => Shown().On), time, NullLogger.Instance);
                time.Advance(ReleaseNotice.FirstWait);

                var asked = github.Asked.Count;
                await watch.AskIfDueAsync(cancel);
                Assert.Equal(
                    (source, true, asked, null, ReleaseNotice.Every), (source, Shown().NoticeOnly, github.Asked.Count, watch.Newer, watch.NextWait()));

                on = true;
                await linux.WriteAsync(on, NullLogger.Instance, cancel);
                await watch.AskIfDueAsync(cancel);
                Assert.Equal((source, asked + 1, new ReleaseVersion(0, 9, 6)), (source, github.Asked.Count, watch.Newer));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static UpdatesSwitch Switch(string?[] facts) => facts[0] switch
    {
        "win" => UpdatesSwitch.OnWindows(
            UpdatePolicy.Of(facts[1] == "built", Number(facts[2]), facts[3], Number(facts[4]), facts[5]) with { Tells = facts[1] == "tells" }),
        "mac" => UpdatesSwitch.OnMac(MacPolicy(facts), facts[4] == "own"),
        _ => UpdatesSwitch.OnLinux(
            facts[1] == "apt" ? RepoFile(string.Join(' ', facts[1..])) : null,
            facts[1] == "dnf" ? RepoFile(string.Join(' ', facts[1..])) : null,
            aur: facts[1] == "aur",
            tells: false,
            noticeChoice: null),
    };

    // The switch of a build that tells of releases with no channel, read from each OS's own source as the choice left it:
    // Windows' install value and a Mac's state as the choice is, and Linux's file as the window wrote it.
    private static UpdatesSwitch NoticeSwitch(string os, bool on, NoticeFile linux) => os switch
    {
        "win" => UpdatesSwitch.OnWindows(UpdatePolicy.Of(false, null, null, on ? 1 : 0, null) with { Tells = true }),
        "mac" => UpdatesSwitch.OnMac(
            UpdatePolicy.OnMac(built: false, UpdateState.Read(new UpdateState { AutoUpdates = on }.Write())) with { Tells = true }, replaceable: false),
        _ => UpdatesSwitch.OnLinux(null, null, aur: false, tells: true, linux.On()),
    };

    private static UpdatePolicy MacPolicy(string?[] facts)
    {
        var state = new UpdateState { AutoUpdates = facts[2] is { } on ? bool.Parse(on) : null, Channel = facts[3] };
        return UpdatePolicy.OnMac(facts[1] == "built", state) with { Tells = facts[1] == "tells" };
    }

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
