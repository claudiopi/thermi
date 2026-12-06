using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// Which platforms' update channels scripts/release-gates.ps1 finds set up, run by PowerShell 7 with the repository's
/// variables the test gives (docs/adr/0041-each-platform-releases-on-its-own.md): a platform waits only for its own, and
/// a variable set with what it needs missing fails the run.
/// </summary>
public sealed class ReleaseGatesTests : IDisposable
{
    private static readonly string[] Variables =
    [
        "THERMI_UPDATES_FROM", "THERMI_UPDATES_RELEASE_PUB", "THERMI_UPDATES_BACKUP_PUB", "THERMI_UPDATES_SIGNERS", "THERMI_SIGNING_CERT",
        "THERMI_REPOSITORY_PUB", "AUR_HOST_KEY",
    ];

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "release-gates", Guid.NewGuid().ToString("N"));

    public ReleaseGatesTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // None set, or Certum's alone, which signs a tag's files; the Mac's channel, without Windows' certificate; Windows',
    // which needs the Mac's channel too; Linux's repositories alone; and half of a pair, or a variable without the one it
    // needs, the AUR's without the repositories' among them, which fail and open no gate.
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
    [InlineData("AUR_HOST_KEY", null)]
    public async Task EachPlatformWaitsOnlyForItsOwnVariables(string set, string? gates)
    {
        var output = Path.Combine(_folder, "output");
        var given = set.Split(';', StringSplitOptions.RemoveEmptyEntries);
        var environment = Variables.ToDictionary(name => name, name => given.Contains(name, StringComparer.Ordinal) ? "set" : "", StringComparer.Ordinal);
        environment["GITHUB_OUTPUT"] = output;
        environment["GITHUB_STEP_SUMMARY"] = Path.Combine(_folder, "summary");

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Path.Combine(TestRecordings.RepoRoot(), "scripts", "release-gates.ps1")],
            TimeSpan.FromMinutes(1),
            environment);

        var opened = File.Exists(output) ? string.Join(' ', await File.ReadAllLinesAsync(output, TestContext.Current.CancellationToken)) : null;
        Assert.True(code == (gates is null ? 1 : 0), said);
        Assert.Equal(gates, opened);
    }
}
