using System.Text.Json.Nodes;
using Thermi.MacOS.Tests.Desktop;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>
/// thermi's app, its disk image and its cask (<c>docs/specs/008-macos/spec.md</c>, R1, R3, R4 and R16), from what one
/// build packed in <see cref="Packed"/>, and the updates that replace the app.
/// </summary>
public sealed partial class PackageTests
{
    /// <summary>
    /// Where <c>scripts/macos-app.ps1</c> puts what it packed: the <c>.dmg</c>, the app zipped, and a tap of the build's own
    /// whose cask installs that zip; and the apps an update test installs, each in a folder of its name.
    /// </summary>
    public static readonly string Packed = Path.Combine(Built.Root, "artifacts", "macos");

    /// <summary>
    /// The Developer ID team the packed app is signed by, which the CI's <c>.dmg</c> job names where the repository's
    /// secrets reach it; with none, the app is signed ad hoc, which Gatekeeper refuses, and A11 has nothing to check.
    /// </summary>
    public const string PackedTeam = "THERMI_TEST_TEAM";

    // The only entitlements .NET's runtime needs under the hardened runtime: its JIT writes code into memory it maps.
    private static readonly string[] Entitlements = ["com.apple.security.cs.allow-jit"];

    [Fact(Timeout = Bound.Test)]
    public async Task TheAppIsPackedAsItSays()
    {
        var team = Environment.GetEnvironmentVariable(PackedTeam);
        Assert.SkipWhen(string.IsNullOrEmpty(team), $"No app packed with thermi's Developer ID: {PackedTeam} names none.");
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(null, cancel);
        var session = mac.Session;
        var dmg = Assert.Single(Directory.GetFiles(Packed, "thermi-*-macos-arm64.dmg"));
        var mounted = Path.Combine(session.Temporary, "dmg");
        var attached = await session.RunAsync("hdiutil", ["attach", "-nobrowse", "-readonly", "-mountpoint", mounted, dmg], cancel: cancel);
        var app = Path.Combine(mounted, "thermi.app");
        var program = Path.Combine(app, "Contents", "MacOS", "thermi");

        var archs = await session.RunAsync("lipo", ["-archs", program], cancel: cancel);
        var signed = await session.RunAsync("codesign", ["--verify", "--deep", "--strict", "--verbose=2", app], cancel: cancel);
        var info = await PlistAsync(session, Path.Combine(app, "Contents", "Info.plist"), cancel);
        bool[] notices = [.. new[] { "LICENSE", "THIRD-PARTY-NOTICES.md" }.Select(file => File.Exists(Path.Combine(app, "Contents", "Resources", file)))];
        try
        {
            await TheTeamSignedAsync(session, app, team, cancel);
        }
        finally
        {
            await session.RunAsync("hdiutil", ["detach", mounted], cancel: cancel);
        }
        var opens = await session.RunAsync("spctl", ["--assess", "--type", "open", "--context", "context:primary-signature", "--verbose=2", dmg],
            cancel: cancel);

        Assert.Equal(0, attached.Exit);
        Assert.Equal("arm64", archs.Out.Trim());
        Assert.Equal(0, signed.Exit);
        Assert.True((bool)info["LSUIElement"]!);
        Assert.DoesNotContain(info.AsObject(), pair => pair.Key.EndsWith("UsageDescription", StringComparison.Ordinal));
        Assert.Equal([true, true], notices);
        // Gatekeeper says on stderr whose signature it accepted: a .dmg it opens with no warning.
        Assert.Equal(0, opens.Exit);
        Assert.Contains("source=Notarized Developer ID", opens.Error, StringComparison.Ordinal);
        await TheCaskInstallsAsync(mac, cancel);
    }

    // The app signed by the team with the hardened runtime and the runtime's entitlements alone, its notarization's ticket
    // stapled, and Gatekeeper running it with no warning.
    private static async Task TheTeamSignedAsync(OwnSession session, string app, string team, CancellationToken cancel)
    {
        var flags = await session.RunAsync("codesign", ["-dv", "--verbose=4", app], cancel: cancel);
        var granted = Path.Combine(session.Temporary, "entitlements.plist");
        await session.RunAsync("codesign", ["-d", "--entitlements", granted, "--xml", app], cancel: cancel);
        var entitlements = await PlistAsync(session, granted, cancel);
        var stapled = await session.RunAsync("xcrun", ["stapler", "validate", app], cancel: cancel);
        var runs = await session.RunAsync("spctl", ["--assess", "--type", "execute", "--verbose=2", app], cancel: cancel);

        // codesign writes what it says of a signature on stderr: the hardened runtime is its flag "runtime".
        Assert.Contains("(runtime)", flags.Error, StringComparison.Ordinal);
        Assert.Contains($"TeamIdentifier={team}", flags.Error.ReplaceLineEndings().Split(Environment.NewLine));
        Assert.Equal(Entitlements, entitlements.AsObject().Select(pair => pair.Key).Order(StringComparer.Ordinal));
        Assert.Equal(0, stapled.Exit);
        Assert.Equal(0, runs.Exit);
        Assert.Contains("source=Notarized Developer ID", runs.Error, StringComparison.Ordinal);
    }

    // Homebrew installs the cask from a tap of the test's own, as it takes casks from taps alone, into the session's own
    // Applications, quarantined as a person's download is, links thermi-cli onto the PATH and runs thermi register, which
    // loads both agents.
    private static async Task TheCaskInstallsAsync(TestMac mac, CancellationToken cancel)
    {
        var session = mac.Session;
        var applications = Directory.CreateDirectory(Path.Combine(session.Home, "Applications")).FullName;
        var brew = new Dictionary<string, string> { ["HOMEBREW_CASK_OPTS"] = $"--appdir={applications}", ["HOMEBREW_NO_AUTO_UPDATE"] = "1" };
        var tap = $"thermi/test-{Guid.NewGuid():N}";
        Assert.Equal(0, (await session.RunAsync("brew", ["tap-new", "--no-git", tap], brew, cancel)).Exit);
        try
        {
            var repository = (await session.RunAsync("brew", ["--repository", tap], brew, cancel)).Out.Trim();
            var casks = Directory.CreateDirectory(Path.Combine(repository, "Casks")).FullName;
            File.Copy(Path.Combine(Packed, "tap", "Casks", "thermi.rb"), Path.Combine(casks, "thermi.rb"));
            var installed = await session.RunAsync("brew", ["install", "--cask", $"{tap}/thermi"], brew, cancel);
            var cli = await session.RunAsync("/bin/zsh", ["-lc", "command -v thermi-cli"], brew, cancel);
            var (gui, user) = await session.DomainsAsync(cancel);
            var service = await Launchd.PrintAsync(session, user, Launchd.ServiceLabel, cancel);
            var overlay = await Launchd.PrintAsync(session, gui, Launchd.OverlayLabel, cancel);
            var removed = await session.RunAsync("brew", ["uninstall", "--cask", $"{tap}/thermi"], brew, cancel);

            Assert.Equal(0, installed.Exit);
            Assert.EndsWith("/thermi-cli", cli.Out.Trim(), StringComparison.Ordinal);
            Assert.NotNull(service);
            Assert.NotNull(overlay);
            Assert.Equal(0, removed.Exit);
            Assert.Null(await Launchd.PrintAsync(session, gui, Launchd.OverlayLabel, cancel));
        }
        finally
        {
            await session.RunAsync("brew", ["untap", "--force", tap], brew, cancel);
        }
    }

    /// <summary>A property list, as <c>plutil</c> turns it into JSON.</summary>
    internal static async Task<JsonNode> PlistAsync(OwnSession session, string plist, CancellationToken cancel)
    {
        var json = await session.RunAsync("plutil", ["-convert", "json", "-o", "-", plist], cancel: cancel);
        return json.Exit == 0 ? JsonNode.Parse(json.Out)! : throw new InvalidOperationException($"plutil did not read {plist}: {json.Error}");
    }
}
