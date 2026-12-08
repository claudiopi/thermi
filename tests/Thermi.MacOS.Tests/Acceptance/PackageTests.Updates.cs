using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using Thermi.Core.Settings;
using Thermi.Core.Updates;
using Thermi.MacOS.Tests.Desktop;
using AppSignature = Thermi.Sensors.MacOS.Updates.AppSignature;
using AppUnpacker = Thermi.Sensors.MacOS.Updates.AppUnpacker;
using BuildVersion = Thermi.Core.Install.BuildVersion;
using Programs = Thermi.Sensors.MacOS.Updates.Programs;
using ServiceProbe = Thermi.Sensors.MacOS.Updates.ServiceProbe;

namespace Thermi.MacOS.Tests.Acceptance;

/// <summary>The service's updates of the app on a test channel, the overlay's hand-over, and the owner's levers with a Mac app.</summary>
public sealed partial class PackageTests
{
    public enum Offered
    {
        SignedByThermi,
        OtherTeam,
        NotNotarized,
        CannotWrite,
        FailsAtStart,
    }

    // Each row's app on the channel, as the build packed it: thermi's newer one, the same signed by another team, one
    // signed by thermi and not notarized, and a newer one whose thermi-sensors ends at once with 1.
    private static string AppOf(Offered row) => Path.Combine(Packed, row switch
    {
        Offered.SignedByThermi or Offered.CannotWrite => "newer",
        Offered.OtherTeam => "other-team",
        Offered.NotNotarized => "not-notarized",
        Offered.FailsAtStart => "fails-at-start",
        _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown app."),
    });

    [Theory(Timeout = Bound.Test)]
    [InlineData(Offered.SignedByThermi, Skip = "Waiting for the Developer ID's signed and notarized apps (T29)")]
    [InlineData(Offered.OtherTeam, Skip = "Waiting for the Developer ID's signed and notarized apps (T29)")]
    [InlineData(Offered.NotNotarized, Skip = "Waiting for the Developer ID's signed and notarized apps (T29)")]
    [InlineData(Offered.CannotWrite, Skip = "Waiting for the Developer ID's signed and notarized apps (T29)")]
    [InlineData(Offered.FailsAtStart, Skip = "Waiting for the Developer ID's signed and notarized apps (T29)")]
    public async Task UpdatesReplaceTheAppOnlyWhenTrusted(Offered row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(null, cancel);
        var session = mac.Session;
        var installed = await InstallAsync(session, cancel);
        var levers = new Levers(session);
        var app = Path.Combine(AppOf(row), "thermi.app.zip");
        await levers.PullAsync(["publish", "--channel", "stable", "--version", "1.1.0", "--app", app, "--base-url", Levers.Url], cancel);
        var (checkedIt, before, after) = await CheckAsync(session, installed, Levers.Url, row == Offered.CannotWrite, cancel);
        var previous = Path.Combine(session.Home, "Library", "Application Support", "thermi", "previous", "thermi.app");
        var log = string.Concat(Directory.EnumerateFiles(Path.Combine(session.Home, "Library", "Logs", "thermi")).Select(File.ReadAllText));

        // Only thermi's own newer app, notarized, replaces it, whole, with the previous kept; one that fails at start is
        // taken back; the rest leave it as it was and say why in the log. About's line for an app the person cannot
        // write is Core's, which AboutOnAMacSaysWhatItsAppIs proves.
        Assert.Equal(0, checkedIt.Exit);
        Assert.Equal(row == Offered.SignedByThermi ? "1.1.0" : before, after);
        Assert.Equal(row == Offered.SignedByThermi, Directory.Exists(previous));
        Assert.Equal(0, (await session.RunAsync("codesign", ["--verify", "--deep", "--strict", installed], cancel: cancel)).Exit);
        Assert.Contains("1.1.0", log, StringComparison.Ordinal);
    }

    // The service checks the channel for the installed app, in an Applications its user may not write when the row says so.
    private static async Task<(Ran Checked, string Before, string After)> CheckAsync(
        OwnSession session, string installed, string channels, bool cannotWrite, CancellationToken cancel)
    {
        var applications = Path.GetDirectoryName(installed)!;
        var writable = File.GetUnixFileMode(applications);
        try
        {
            if (cannotWrite)
            {
                File.SetUnixFileMode(applications, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            var before = await VersionAsync(session, installed, cancel);
            var service = Path.Combine(installed, "Contents", "MacOS", "thermi-sensors");
            var checkedIt = await session.RunAsync(service, ["--check-updates", "--from", channels], cancel: cancel);
            return (checkedIt, before, await VersionAsync(session, installed, cancel));
        }
        finally
        {
            // The session deletes its home as it ends, which a folder its user cannot write keeps.
            File.SetUnixFileMode(applications, writable);
        }
    }

    public enum Zipped
    {
        ThermisApp,
        Link,
        ClimbsOut,
        Backslash,
        Twice,
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Zipped.ThermisApp)]
    [InlineData(Zipped.Link)]
    [InlineData(Zipped.ClimbsOut)]
    [InlineData(Zipped.Backslash)]
    [InlineData(Zipped.Twice)]
    public async Task AnUpdatesZipUnpacksOnlyThermisAppWhole(Zipped row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var zipped = await ZipAsync(session, row, cancel);
        var applications = Directory.CreateDirectory(Path.Combine(session.Home, "Applications")).FullName;
        var stage = Directory.CreateDirectory(Path.Combine(applications, "stage")).FullName;

        string? refused;
        await using (var zip = File.OpenRead(zipped))
        {
            refused = AppUnpacker.Unpack(zip, stage);
        }

        // thermi's app unpacks whole, its signature as sealed as the build's; the rest are refused before anything is written.
        Assert.Equal(row == Zipped.ThermisApp, refused is null);
        Assert.Equal(stage, Assert.Single(Directory.EnumerateFileSystemEntries(applications)));
        Assert.Equal(row == Zipped.ThermisApp, Directory.EnumerateFileSystemEntries(stage).Any());
        if (row == Zipped.ThermisApp)
        {
            var app = Path.Combine(stage, AppUnpacker.App);
            var sealedWhole = await session.RunAsync("codesign", ["--verify", "--deep", "--strict", app], cancel: cancel);
            Assert.True(sealedWhole.Exit == 0, sealedWhole.Error);

            // codesign takes the updater's question, and refuses this build's app, signed ad hoc, as no team's Developer ID,
            // notarized: the code is whole and does not satisfy it, where a requirement it could not read would exit otherwise.
            var team = await session.RunAsync("codesign", MacSignature.Verify(app, "ABCDE12345"), cancel: cancel);
            Assert.True(team.Exit == AppSignature.Unsatisfied, $"codesign exited with {team.Exit}: {team.Error}");
        }
    }

    public enum Probed
    {
        Serves,
        EndsAtOnce,
    }

    [Theory(Timeout = Bound.Test)]
    [InlineData(Probed.Serves)]
    [InlineData(Probed.EndsAtOnce)]
    public async Task ANewAppsServiceServesBeforeItIsSwappedIn(Probed row)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var app = row == Probed.Serves ? ServingApp(session) : EndingApp(session);
        var socket = Path.Combine(Path.GetDirectoryName(session.Socket)!, "probe.sock");

        var refused = await ServiceProbe.RefusalAsync(app, socket, session.Variables, TimeProvider.System, cancel);
        var answers = new List<string>();
        foreach (var program in row == Probed.Serves ? ["thermi-sensors", "thermi-cli"] : Array.Empty<string>())
        {
            var ran = await Programs.RunAsync(Path.Combine(app, "Contents", "MacOS", program), ["--version"], Bound.Line, TimeProvider.System, cancel);
            answers.Add($"{program} {ran.Exit} {ran.Out}");
        }

        // The build's service hands a snapshot on a socket of its own; one that ends before it serves is refused for good,
        // as what the app holds, and leaves no socket behind. The build's programs answer their version on stdout, the
        // only stream the updaters already shipped read.
        Assert.True(row == Probed.Serves ? refused is null : refused is { ForTheApp: true }, refused?.Why);
        Assert.False(File.Exists(socket));
        var version = BuildVersion.Of(typeof(ServiceProbe).Assembly);
        Assert.Equal(row == Probed.Serves ? [$"thermi-sensors 0 {version}", $"thermi-cli 0 {version}"] : [], answers);
    }

    // An app of the build's service, which the build of src/Thermi.MacOS leaves out of its app: linked in from beside the
    // tests, as only scripts/macos-app.ps1 packs it.
    private static string ServingApp(OwnSession session)
    {
        var app = Path.Combine(session.Temporary, "thermi.app");
        var programs = Directory.CreateDirectory(Path.Combine(app, "Contents", "MacOS")).FullName;
        File.CreateSymbolicLink(Path.Combine(programs, "thermi-sensors"), Built.Program("thermi-sensors"));
        File.CreateSymbolicLink(Path.Combine(programs, "thermi-cli"), Built.Program("thermi-cli"));
        return app;
    }

    // An app whose thermi-sensors ends at once with 1, as a version that cannot start does.
    private static string EndingApp(OwnSession session)
    {
        var app = Path.Combine(session.Temporary, "thermi.app");
        var program = Path.Combine(Directory.CreateDirectory(Path.Combine(app, "Contents", "MacOS")).FullName, "thermi-sensors");
        File.WriteAllText(program, "#!/bin/sh\nexit 1\n");
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return app;
    }

    // The build's app zipped as the release zips it, or a zip of two entries the second of which makes it unsafe: the last
    // names the first again, but for its case, which a Mac's volume does not tell apart.
    private static async Task<string> ZipAsync(OwnSession session, Zipped row, CancellationToken cancel)
    {
        var zipped = Path.Combine(session.Temporary, "thermi.app.zip");
        if (row == Zipped.ThermisApp)
        {
            var ditto = await session.RunAsync("ditto", ["-c", "-k", "--norsrc", "--noextattr", "--keepParent", Built.App, zipped], cancel: cancel);
            Assert.True(ditto.Exit == 0, ditto.Error);
            return zipped;
        }

        await using var archive = await ZipFile.OpenAsync(zipped, ZipArchiveMode.Create, cancel);
        archive.CreateEntry("thermi.app/Contents/Info.plist");
        var unsafeEntry = archive.CreateEntry(row switch
        {
            Zipped.Link => "thermi.app/Contents/MacOS/thermi-sensors",
            Zipped.ClimbsOut => "thermi.app/../escaped",
            Zipped.Backslash => "thermi.app/Contents\\..\\..\\escaped",
            Zipped.Twice => "thermi.app/contents/info.plist",
            Zipped.ThermisApp => throw new ArgumentOutOfRangeException(nameof(row), row, "ditto zips thermi's app above."),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such zip."),
        });

        // A link's type in the top bits of its mode, as a Mac's zip records one; the entry's text would be where it points.
        unsafeEntry.ExternalAttributes = row == Zipped.Link ? unchecked((int)0xA1ED0000) : 0;
        return zipped;
    }

    [Fact(Timeout = Bound.Test)]
    public async Task TheOverlayHandsOverAfterAnUpdateOnMacOS()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var mac = await TestMac.StartAsync(SensorFeed.MacMini, cancel);
        var session = mac.Session;
        var installed = await InstallAsync(session, cancel);
        var main = (await mac.MonitorsAsync(cancel))[0].Visible;
        var overlays = new[] { new Position(main.X + 100, main.Y + 100), new Position(main.X + 100, main.Y + 400) };
        await mac.WriteSettingsAsync(ThermiConfig.New with { Overlays = [.. overlays.Select(at => OverlayConfig.First with { Position = at })] }, cancel);
        var first = session.Start(Path.Combine(installed, "Contents", "MacOS", "thermi"), ["--trace"]);
        await Traced.FirstAsync(first.Error, Traced.Shown, cancel);
        var area = (main.X + 100, main.Y + 100, 300, 340);
        var shown = await Screen.CaptureAsync(session, area, cancel);
        var window = session.Start(Path.Combine(installed, "Contents", "MacOS", "thermi"), ["settings", "--trace"]);
        await Traced.FirstAsync(window.Error, Traced.WindowShown, cancel);

        // The service replaced the app, as it does, whole, here with the build's own app copied anew, which a process tells
        // apart as another; the overlay waits for the window to close and hands over to the app in place right after, which
        // writes its lines where the first wrote, though the person just moved the pointer: well within the three minutes
        // without input a version ready waits for on Windows.
        Replace(installed, Built.App);
        await TestMac.PaintedAsync(first, cancel);
        var whileOpen = await PidsAsync(session, installed, cancel);
        await Input.MoveAsync(session, main.X + 100, main.Y + 250, cancel);
        window.Kill();
        await first.WaitForExitAsync(cancel).WaitAsync(Bound.Line, TimeProvider.System, cancel);
        var handedOver = await PidsAsync(session, installed, cancel);
        await Traced.NextAsync(first.Error, Traced.Shown, cancel);
        var after = await Screen.CaptureAsync(session, area, cancel);

        Assert.Contains(first.Id, whileOpen);
        Assert.Equal(0, first.ExitCode);
        Assert.NotEqual(first.Id, Assert.Single(handedOver));
        Assert.Equal(0, after.Differing(shown));
    }

    [Fact(Timeout = Bound.Test)]
    public async Task TheLeversPublishTheMacApp()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var session = new OwnSession();
        var levers = new Levers(session);
        // The build's own app as the version stable offers first, for the rollback to go back to, and as the newer one the
        // same app zipped into other bytes, compressed less: a lever signs what a zip is, never what its app is.
        var earlier = await AppZipAsync(session, "9", cancel);
        var newer = await AppZipAsync(session, "1", cancel);
        await levers.PullAsync(["publish", "--channel", "stable", "--version", "1.0.0", "--app", earlier.Path, "--base-url", Levers.Url], cancel);

        // What each lever leaves its channel offering, and stable's in the tap's cask, which a channel turned off leaves be.
        (string[] Lever, string Channel, string Version, AppZip App, bool Disabled)[] pulled =
        [
            (["publish", "--channel", "beta", "--version", "1.1.0", "--app", newer.Path, "--base-url", Levers.Url], "beta", "1.1.0", newer, false),
            (["promote", "--from", "beta", "--to", "stable"], "stable", "1.1.0", newer, false),
            (["rollback", "--channel", "stable"], "stable", "1.0.0", earlier, false),
            (["disable", "--channel", "stable"], "stable", "1.0.0", earlier, true),
        ];

        foreach (var (lever, channel, version, app, disabled) in pulled)
        {
            await levers.PullAsync(lever, cancel);
            // Each manifest opens as a Mac opens it, with the keys a build holds, and offers the Mac's app.
            var manifest = levers.Offered(channel);
            var cask = await File.ReadAllTextAsync(Path.Combine(levers.Tap, "Casks", "thermi.rb"), cancel);
            Assert.True(
                manifest is { Version: { } offered, Mac: { } mac } && offered.ToString() == version && mac.Size == app.Size && mac.Sha256 == app.Sha
                    && manifest.Disabled == disabled,
                $"{lever[0]} left {channel} offering {manifest?.Version} with {manifest?.Mac}");
            Assert.True(channel != "stable" || (cask.Contains($"version \"{version}\"", StringComparison.Ordinal)
                && cask.Contains($"sha256 \"{app.Sha}\"", StringComparison.Ordinal)), $"{lever[0]} left the cask {cask}");
        }
    }

    // The build's app zipped as a release zips it, at a compression level, with its size and SHA-256, as a manifest and the
    // cask name it.
    private static async Task<AppZip> AppZipAsync(OwnSession session, string level, CancellationToken cancel)
    {
        var zipped = Path.Combine(session.Temporary, $"{Guid.NewGuid():N}.zip");
        string[] pack = ["-c", "-k", "--norsrc", "--noextattr", "--zlibCompressionLevel", level, "--keepParent", Built.App, zipped];
        var ditto = await session.RunAsync("ditto", pack, cancel: cancel);
        Assert.True(ditto.Exit == 0, ditto.Error);
        await using var zip = File.OpenRead(zipped);
        return new AppZip(zipped, zip.Length, Convert.ToHexStringLower(await SHA256.HashDataAsync(zip, cancel)));
    }

    private sealed record AppZip(string Path, long Size, string Sha);

    // The build's app, or another the build made, as the person installed it, in the session's own Applications.
    private static async Task<string> InstallAsync(OwnSession session, CancellationToken cancel, string? app = null)
    {
        var installed = Path.Combine(Directory.CreateDirectory(Path.Combine(session.Home, "Applications")).FullName, "thermi.app");
        var copied = await session.RunAsync("ditto", [app ?? Built.App, installed], cancel: cancel);
        return copied.Exit == 0 ? installed : throw new InvalidOperationException($"ditto copied no app: {copied.Error}");
    }

    // Over the installed app, as the service swaps it: the new one beside it, then renamed over it at once.
    private static void Replace(string installed, string newer)
    {
        var beside = installed + ".new";
        CopyFolder(newer, beside);
        Directory.Move(installed, installed + ".old");
        Directory.Move(beside, installed);
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    // The pids of the installed app's thermi that run, the overlay's and the window's.
    private static async Task<int[]> PidsAsync(OwnSession session, string installed, CancellationToken cancel)
    {
        var found = await session.RunAsync("pgrep", ["-f", Path.Combine(installed, "Contents", "MacOS", "thermi")], cancel: cancel);
        return [.. found.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(pid => int.Parse(pid, CultureInfo.InvariantCulture))];
    }

    private static async Task<string> VersionAsync(OwnSession session, string app, CancellationToken cancel) =>
        (string)(await PlistAsync(session, Path.Combine(app, "Contents", "Info.plist"), cancel))["CFBundleShortVersionString"]!;

    /// <summary>
    /// The owner's levers of spec 004, as <c>scripts/updates.ps1</c> pulls them, on a channels folder of the session's,
    /// with keys of its own and a tap.
    /// </summary>
    private sealed class Levers(OwnSession session)
    {
        /// <summary>Where the channels are served on this Mac, as <c>scripts/updates.ps1 serve</c> answers them.</summary>
        public const string Url = "http://127.0.0.1:8765/v1/";

        public string Channels { get; } = Path.Combine(session.Home, "channels");

        public string Tap { get; } = Path.Combine(session.Home, "tap");

        private string Keys => Path.Combine(session.Home, "keys");

        private static string Script => Path.Combine(Built.Root, "scripts", "updates.ps1");

        /// <summary>Pulls <paramref name="lever"/> on the session's channels and tap, signed with its release key.</summary>
        public async Task PullAsync(IEnumerable<string> lever, CancellationToken cancel)
        {
            if (!Directory.Exists(Keys))
            {
                await RunAsync(["keys", "--out", Keys], cancel);
            }

            await RunAsync([.. lever, "--folder", Channels, "--tap", Tap, "--key", Path.Combine(Keys, "release.key.pem"), "--trust", Keys], cancel);
        }

        /// <summary>What <paramref name="channel"/> offers, opened with the public keys as a build that holds them opens it.</summary>
        public Manifest? Offered(string channel) =>
            ManifestEnvelope.Open(File.ReadAllBytes(Path.Combine(Channels, $"{channel}.json")), Public("release"), Public("backup")).Manifest;

        private byte[] Public(string name)
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(File.ReadAllText(Path.Combine(Keys, $"{name}.pub.pem")));
            return key.ExportSubjectPublicKeyInfo();
        }

        // updates.ps1 builds the levers, which restore from the tests' own package folder, not one in the session's home.
        private async Task RunAsync(string[] args, CancellationToken cancel)
        {
            var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } set
                ? set
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
            var environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["NUGET_PACKAGES"] = packages };
            var pulled = await session.RunAsync("pwsh", ["-NoProfile", "-File", Script, .. args], environment, cancel);
            Assert.True(pulled.Exit == 0, $"{args[0]} exited with {pulled.Exit}: {pulled.Error}{pulled.Out}");
        }
    }
}
