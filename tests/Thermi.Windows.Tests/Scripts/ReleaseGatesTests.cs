using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What the release workflow acts on (docs/adr/0041-each-platform-releases-on-its-own.md), run by PowerShell 7 with the
/// environment the test gives: which platforms' update channels scripts/release-gates.ps1 finds set up, where a platform
/// waits only for its own variables and one set with what it needs missing fails the run; and what scripts/release-plan.ps1
/// makes of a run's event, inputs and gates.
/// </summary>
public sealed class ReleaseGatesTests : IDisposable
{
    private static readonly string[] Variables =
    [
        "THERMI_UPDATES_FROM", "THERMI_UPDATES_RELEASE_PUB", "THERMI_UPDATES_BACKUP_PUB", "THERMI_UPDATES_SIGNERS", "THERMI_SIGNING_CERT",
        "THERMI_REPOSITORY_PUB",
    ];

    private static readonly string[] Inputs =
    [
        "EVENT", "RUN", "TAG", "LEVER", "CHANNEL", "ROLLOUT", "WINDOWS", "MAC", "LINUX", "PICK_WINDOWS", "PICK_MAC", "PICK_LINUX",
    ];

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "release-gates", Guid.NewGuid().ToString("N"));

    public ReleaseGatesTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // None set, or Certum's alone, which signs a tag's files; the Mac's channel, without Windows' certificate; Windows',
    // which needs the Mac's channel too; Linux's repositories alone; and half of a pair, or a variable without the one it
    // needs, which fail and open no gate.
    [Theory]
    [InlineData("", "windows=false mac=false linux=false")]
    [InlineData("THERMI_SIGNING_CERT", "windows=false mac=false linux=false")]
    [InlineData("THERMI_UPDATES_FROM;THERMI_UPDATES_RELEASE_PUB;THERMI_UPDATES_BACKUP_PUB;THERMI_SIGNING_CERT", "windows=false mac=true linux=false")]
    [InlineData(
        "THERMI_UPDATES_FROM;THERMI_UPDATES_RELEASE_PUB;THERMI_UPDATES_BACKUP_PUB;THERMI_UPDATES_SIGNERS;THERMI_SIGNING_CERT",
        "windows=true mac=true linux=false")]
    [InlineData("THERMI_UPDATES_FROM;THERMI_REPOSITORY_PUB", "windows=false mac=false linux=true")]
    [InlineData("THERMI_UPDATES_FROM;THERMI_UPDATES_RELEASE_PUB", null)]
    [InlineData("THERMI_UPDATES_FROM;THERMI_UPDATES_RELEASE_PUB;THERMI_UPDATES_BACKUP_PUB;THERMI_UPDATES_SIGNERS", null)]
    [InlineData("THERMI_REPOSITORY_PUB", null)]
    public async Task EachPlatformWaitsOnlyForItsOwnVariables(string set, string? gates)
    {
        var given = set.Split(';', StringSplitOptions.RemoveEmptyEntries);
        var (code, opened) = await RunAsync("release-gates.ps1", Variables.ToDictionary(
            name => name, name => given.Contains(name, StringComparer.Ordinal) ? "set" : "", StringComparer.Ordinal));

        Assert.True(code == (gates is null ? 1 : 0), opened);
        Assert.Equal(gates, opened);
    }

    // A merge, to beta on every platform on; the monthly signing; a tag's call, on the platforms it built for their
    // channels alone; a release by hand, to stable whichever channel it was given; and a run by hand that reaches none.
    [Theory]
    [InlineData("EVENT=push;RUN=7;WINDOWS=false;MAC=true;LINUX=true", "windows=false mac=true linux=true lever=beta channel=beta builds=true")]
    [InlineData("EVENT=schedule;WINDOWS=true;MAC=true;LINUX=false", "windows=true mac=true linux=false lever=refresh channel= levers=true")]
    [InlineData(
        "EVENT=push;TAG=v0.9.9;ROLLOUT=10;WINDOWS=true;MAC=true;LINUX=true;PICK_WINDOWS=false;PICK_MAC=true;PICK_LINUX=true",
        "windows=false mac=true linux=true version=0.9.9 lever=release channel=stable rollout=10 tag=true builds=false publishes=true")]
    [InlineData(
        "EVENT=workflow_dispatch;LEVER=release;CHANNEL=beta;ROLLOUT=10;WINDOWS=true;MAC=true;LINUX=true;PICK_WINDOWS=false;PICK_MAC=true;PICK_LINUX=false",
        "windows=false mac=true linux=false lever=release channel=stable builds=true")]
    [InlineData("EVENT=workflow_dispatch;LEVER=rollback;CHANNEL=stable;WINDOWS=false;MAC=true;LINUX=false;PICK_WINDOWS=true;PICK_MAC=false", null)]
    public async Task ARunActsOnThePlatformsItPicksWhoseGateIsOn(string run, string? plan)
    {
        var given = run.Split(';').Select(pair => pair.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        var (code, planned) = await RunAsync("release-plan.ps1", Inputs.ToDictionary(
            name => name, name => given.GetValueOrDefault(name, ""), StringComparer.Ordinal));

        Assert.True(code == (plan is null ? 1 : 0), planned);
        Assert.Equal(plan is null, planned is null);
        Assert.Empty((plan?.Split(' ') ?? []).Except(planned?.Split(' ') ?? [], StringComparer.Ordinal));
    }

    // Its exit code, and the outputs it wrote, on one line, or null when it wrote none.
    private async Task<(int Code, string? Outputs)> RunAsync(string script, Dictionary<string, string> environment)
    {
        var output = Path.Combine(_folder, "output");
        environment["GITHUB_OUTPUT"] = output;
        environment["GITHUB_STEP_SUMMARY"] = Path.Combine(_folder, "summary");

        var (code, _) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Path.Combine(TestRecordings.RepoRoot(), "scripts", script)],
            TimeSpan.FromMinutes(1),
            environment);
        return (code, File.Exists(output) ? string.Join(' ', await File.ReadAllLinesAsync(output, TestContext.Current.CancellationToken)) : null);
    }
}
