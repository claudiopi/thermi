using System.Text;
using System.Xml.Linq;
using Thermi.Tests.Shared.Updates;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What the release workflow acts on (docs/adr/0041-each-platform-releases-on-its-own.md), run by PowerShell 7 with the
/// environment the test gives: which platforms' update channels scripts/release-gates.ps1 lets publish, each only once
/// THERMI_CHANNELS lists it with its own variables set, and a variable set with what it needs missing fails the run; and
/// what scripts/release-plan.ps1 makes of a run's event, inputs and gates; the levers scripts/release-levers.ps1 pulls on
/// Windows' and the Mac's channels and on Linux's repositories; and whether scripts/linux-ready.ps1 lets a Linux job sign
/// and push, with the repositories' secret key, the AUR's pair, and a version the server publishes not yet.
/// </summary>
public sealed class ReleaseGatesTests : IDisposable
{
    private const string Windows =
        "THERMI_UPDATES_FROM;THERMI_UPDATES_RELEASE_PUB;THERMI_UPDATES_BACKUP_PUB;THERMI_UPDATES_SIGNERS;THERMI_SIGNING_CERT";

    private static readonly string[] Variables =
    [
        "THERMI_UPDATES_FROM", "THERMI_UPDATES_RELEASE_PUB", "THERMI_UPDATES_BACKUP_PUB", "THERMI_UPDATES_SIGNERS", "THERMI_SIGNING_CERT",
        "THERMI_REPOSITORY_PUB", "THERMI_CHANNELS", "AUR_HOST_KEY",
    ];

    private static readonly string[] Inputs =
    [
        "EVENT", "SCHEDULE", "HEAD", "PUBLISHED", "PUBLISHED_ON", "NOW", "RUN", "TAG", "LEVER", "CHANNEL", "ROLLOUT", "WINDOWS", "MAC", "LINUX",
        "PICK_WINDOWS", "PICK_MAC", "PICK_LINUX", "RELEASED",
    ];

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "release-gates", Guid.NewGuid().ToString("N"));

    public ReleaseGatesTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // None set, or Certum's alone, which signs a tag's files; a platform's variables, which publish nothing until
    // THERMI_CHANNELS lists it, Windows' without the Mac's though they hold them; the Mac's, and Linux's, listed; and half
    // of a pair, a variable without the one it needs, a platform listed without its variables, or the AUR's key
    // without the repositories', which fail and open no gate.
    [Theory]
    [InlineData("", "windows=false mac=false linux=false")]
    [InlineData("THERMI_SIGNING_CERT", "windows=false mac=false linux=false")]
    [InlineData(Windows, "windows=false mac=false linux=false")]
    [InlineData(Windows + ";THERMI_CHANNELS=windows", "windows=true mac=false linux=false")]
    [InlineData("THERMI_UPDATES_FROM;THERMI_UPDATES_RELEASE_PUB;THERMI_UPDATES_BACKUP_PUB;THERMI_CHANNELS=mac", "windows=false mac=true linux=false")]
    [InlineData("THERMI_UPDATES_FROM;THERMI_REPOSITORY_PUB;THERMI_CHANNELS=linux", "windows=false mac=false linux=true")]
    [InlineData("THERMI_UPDATES_FROM;THERMI_UPDATES_RELEASE_PUB", null)]
    [InlineData("THERMI_UPDATES_FROM;THERMI_UPDATES_RELEASE_PUB;THERMI_UPDATES_BACKUP_PUB;THERMI_UPDATES_SIGNERS", null)]
    [InlineData("THERMI_REPOSITORY_PUB", null)]
    [InlineData("AUR_HOST_KEY", null)]
    [InlineData("THERMI_CHANNELS=mac", null)]
    public async Task EachPlatformPublishesOnlyListedWithItsOwnVariables(string set, string? gates)
    {
        var given = set.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(each => each.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair.Length > 1 ? pair[1] : "set", StringComparer.Ordinal);
        var (code, opened) = await RunAsync("release-gates.ps1", Variables.ToDictionary(
            name => name, name => given.GetValueOrDefault(name, ""), StringComparer.Ordinal));

        Assert.True(code == (gates is null ? 1 : 0), opened);
        Assert.Equal(gates, opened);
    }

    // The day's beta of main's head, on every platform on, and none when a beta published that head already, or a run
    // published anything that UTC day, as the day's second schedule finds where GitHub ran the first; the monthly
    // signing; a tag's call, on the platforms it built for their channels alone, to every PC; a beta by hand; a release by
    // hand, to stable whichever channel it was given, at the rollout given; and, which fail, a release by hand of a commit
    // whose version GitHub has no release of, or has from another commit, as main's after its tag, and a run by hand that
    // reaches none.
    [Theory]
    [InlineData(
        "EVENT=schedule;SCHEDULE=41 6 * * *;RUN=7;HEAD=b2;PUBLISHED=a1;PUBLISHED_ON=2026-12-09;NOW=2026-12-10T06:41:00Z;WINDOWS=false;MAC=true;LINUX=true",
        "windows=false mac=true linux=true lever=beta channel=beta builds=true")]
    [InlineData(
        "EVENT=schedule;SCHEDULE=41 6 * * *;RUN=8;HEAD=b2;PUBLISHED=b2;WINDOWS=true;MAC=true;LINUX=true",
        "lever=none builds=false publishes=false levers=false")]
    [InlineData(
        "EVENT=schedule;SCHEDULE=41 14 * * *;RUN=9;HEAD=c3;PUBLISHED=b2;PUBLISHED_ON=2026-12-10;NOW=2026-12-10T23:59:00Z;WINDOWS=true;MAC=true;LINUX=true",
        "lever=none builds=false publishes=false levers=false")]
    [InlineData(
        "EVENT=schedule;SCHEDULE=17 6 1 * *;HEAD=b2;PUBLISHED=b2;WINDOWS=true;MAC=true;LINUX=false",
        "windows=true mac=true linux=false lever=refresh channel= levers=true")]
    [InlineData(
        "EVENT=push;TAG=v0.9.9;WINDOWS=true;MAC=true;LINUX=true;PICK_WINDOWS=false;PICK_MAC=true;PICK_LINUX=true",
        "windows=false mac=true linux=true version=0.9.9 lever=release channel=stable rollout=100 tag=true builds=false publishes=true")]
    [InlineData(
        "EVENT=workflow_dispatch;LEVER=release;CHANNEL=beta;ROLLOUT=10;WINDOWS=true;MAC=true;LINUX=true;PICK_WINDOWS=false;PICK_MAC=true;PICK_LINUX=false;" +
        "HEAD=a1;RELEASED=v0.0.1@b2 v{version}@a1",
        "windows=false mac=true linux=false lever=release channel=stable rollout=10 builds=true")]
    [InlineData(
        "EVENT=workflow_dispatch;LEVER=beta;RUN=9;WINDOWS=true;MAC=true;LINUX=true;PICK_WINDOWS=true;PICK_MAC=false;PICK_LINUX=false",
        "windows=true mac=false linux=false lever=beta channel=beta builds=true")]
    [InlineData(
        "EVENT=workflow_dispatch;LEVER=release;WINDOWS=true;MAC=true;LINUX=true;PICK_WINDOWS=true;PICK_MAC=true;PICK_LINUX=true;" +
        "HEAD=b2;RELEASED=v0.0.1@b2 v{version}@a1",
        null)]
    [InlineData("EVENT=workflow_dispatch;LEVER=rollback;CHANNEL=stable;WINDOWS=false;MAC=true;LINUX=false;PICK_WINDOWS=true;PICK_MAC=false", null)]
    public async Task ARunActsOnThePlatformsItPicksWhoseGateIsOn(string run, string? plan)
    {
        var version = XDocument.Load(Path.Combine(TestRecordings.RepoRoot(), "Directory.Build.props")).Descendants("Version").Single().Value;
        var given = run.Replace("{version}", version, StringComparison.Ordinal).Split(';').Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        var (code, planned) = await RunAsync("release-plan.ps1", Inputs.ToDictionary(
            name => name, name => given.GetValueOrDefault(name, ""), StringComparer.Ordinal));

        Assert.True(code == (plan is null ? 1 : 0), planned);
        Assert.Equal(plan is null, planned is null);
        Assert.Empty((plan?.Split(' ') ?? []).Except(planned?.Split(' ') ?? [], StringComparer.Ordinal));
    }

    // The commit published last, and the UTC day its job ended, from GitHub's answers: the newest run whose publish or linux
    // job passed, whatever else of it failed, a day after the run was created; a tag's run's called workflow too; and none
    // when no run published.
    [Theory]
    [InlineData(
        """{ "1": [{ "name": "publish", "conclusion": "success", "completed_at": "2026-12-09T00:10:00Z" }, """ +
        """{ "name": "zip (x64)", "conclusion": "failure" }], "2": [{ "name": "publish", "conclusion": "failure" }] }""",
        "a1 2026-12-09")]
    [InlineData(
        """{ "1": [{ "name": "publish", "conclusion": "success" }], """ +
        """ "2": [{ "name": "channels / linux", "conclusion": "success", "completed_at": "2026-12-09T07:00:00Z" }] }""",
        "b2 2026-12-09")]
    [InlineData("""{ "1": [{ "name": "lever", "conclusion": "success" }], "2": [{ "name": "build (x64)", "conclusion": "success" }] }""", "")]
    public async Task TheCommitPublishedLastIsTheNewestRunsThatPublished(string jobs, string published)
    {
        const string Runs = """[{ "id": 2, "head_sha": "b2", "created_at": "2026-12-09T06:41:00Z" }, """ +
            """{ "id": 1, "head_sha": "a1", "created_at": "2026-12-08T06:41:00Z" }]""";
        var script = Path.Combine(TestRecordings.RepoRoot(), "scripts", "last-published.ps1");
        var step = $". '{script}'; $jobs = '{jobs}' | ConvertFrom-Json -AsHashtable; " +
            $"[Console]::Error.Write(((Find-Published ('{Runs}' | ConvertFrom-Json) {{ param($id) $jobs[\"$id\"] }}) | " +
            "ForEach-Object { \"$($_.Sha) $($_.On)\" }))";

        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", step], TimeSpan.FromMinutes(1));

        Assert.True(code == 0, said);
        Assert.Equal(published, said);
    }

    // A promotion from beta, as a release goes out, and from stable to stable, as a release reaches every PC; any other
    // lever, on its channel; and the monthly refresh, of the channels the folder published to alone. On Linux's
    // repositories, which have no rollout, a promotion from beta, none from stable, a lever with the server's address, and
    // the refresh, as a new signature of each channel they published to.
    [Theory] // Rows: each lever on each platform is its own path through a script, which Stryker never judges.
    [InlineData("", "promote", "beta", "10", "promote --from beta --to stable --rollout 10")]
    [InlineData("", "promote", "stable", "100", "promote --from stable --to stable --rollout 100")]
    [InlineData("", "rollback", "stable", "", "rollback --channel stable")]
    [InlineData("", "refresh", "", "", "refresh --channel beta")]
    [InlineData("-Linux", "promote", "beta", "10", "promote --from beta --to stable")]
    [InlineData("-Linux", "promote", "stable", "100", "")]
    [InlineData("-Linux", "rollback", "stable", "", "rollback --channel stable --updates-from https://updates.test/v1/")]
    [InlineData("-Linux", "refresh", "", "", "sign --channel beta")]
    public async Task ALeverActsOnTheChannelItWasGiven(string platform, string lever, string channel, string rollout, string levers)
    {
        var channels = Path.Combine(_folder, "channels");
        Directory.CreateDirectory(Path.Combine(channels, "history"));
        await File.WriteAllTextAsync(Path.Combine(channels, "history", "beta.json"), "{}", TestContext.Current.CancellationToken);
        var pulled = Path.Combine(_folder, "levers");
        var script = Path.Combine(TestRecordings.RepoRoot(), "scripts", "release-levers.ps1");
        var step = $"Set-Content '{pulled}' -Value @(@(& '{script}' '{channels}' {platform}) | ForEach-Object {{ $_ -join ' ' }})";

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-Command", step],
            TimeSpan.FromMinutes(1),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["LEVER"] = lever,
                ["CHANNEL"] = channel,
                ["ROLLOUT"] = rollout,
                ["FROM"] = "https://updates.test/v1/",
            });

        Assert.True(code == 0, said);
        Assert.Equal(levers, string.Join(';', await File.ReadAllLinesAsync(pulled, TestContext.Current.CancellationToken)));
    }

    // Both keys, with no version to look up; the repositories' alone, which publish without the AUR, on a server whose
    // histories publish another version or none; and the repositories' public key without its secret, half of the AUR's,
    // or a version the server publishes already, which fail.
    [Theory]
    [InlineData("THERMI_REPOSITORY_KEY;AUR_SSH_KEY;AUR_HOST_KEY", null, null, "aur=true")]
    [InlineData("THERMI_REPOSITORY_KEY", "0.9.9", null, "aur=false")]
    [InlineData("THERMI_REPOSITORY_KEY", "0.9.9", "0.9.8", "aur=false")]
    [InlineData("AUR_SSH_KEY;AUR_HOST_KEY", null, null, null)]
    [InlineData("THERMI_REPOSITORY_KEY;AUR_HOST_KEY", null, null, null)]
    [InlineData("THERMI_REPOSITORY_KEY", "0.9.9", "0.9.9", null)]
    public async Task LinuxPublishesWithItsRepositoriesKeyAVersionNotYetPublished(string set, string? version, string? published, string? ready)
    {
        await using var server = new LocalChannel();
        if (published is not null)
        {
            server.Serve("/v1/linux/history/stable.json", Encoding.UTF8.GetBytes($$"""{"published":["{{published}}"]}"""));
        }

        var given = set.Split(';');
        var (code, outputs) = await RunAsync(
            "linux-ready.ps1",
            new[] { "THERMI_REPOSITORY_KEY", "AUR_SSH_KEY", "AUR_HOST_KEY" }.ToDictionary(
                name => name, name => given.Contains(name, StringComparer.Ordinal) ? "set" : "", StringComparer.Ordinal),
            version is null ? [] : ["-Version", version, "-From", server.Address.ToString()]);

        Assert.True(code == (ready is null ? 1 : 0), outputs);
        Assert.True(ready is null || ready == outputs, outputs);
    }

    // Its exit code, and the outputs it wrote, on one line, or null when it wrote none.
    private async Task<(int Code, string? Outputs)> RunAsync(string script, Dictionary<string, string> environment, string[]? arguments = null)
    {
        var output = Path.Combine(_folder, "output");
        environment["GITHUB_OUTPUT"] = output;
        environment["GITHUB_STEP_SUMMARY"] = Path.Combine(_folder, "summary");

        var (code, _) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Path.Combine(TestRecordings.RepoRoot(), "scripts", script), .. arguments ?? []],
            TimeSpan.FromMinutes(1),
            environment);
        return (code, File.Exists(output) ? string.Join(' ', await File.ReadAllLinesAsync(output, TestContext.Current.CancellationToken)) : null);
    }
}
