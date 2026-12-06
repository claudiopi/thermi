using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// Whether scripts/linux-ready.ps1 lets a Linux job of the release workflows sign and push, once Linux's gate is on, run
/// by PowerShell 7 with the secrets and variables the test gives (docs/RELEASES.md): the repositories need their secret
/// key, and the AUR's two values are a pair of their own, whose absence leaves the AUR alone.
/// </summary>
public sealed class LinuxReadyTests : IDisposable
{
    private static readonly string[] Variables = ["THERMI_REPOSITORY_KEY", "THERMI_REPOSITORY_PUB", "AUR_SSH_KEY", "AUR_HOST_KEY"];

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "linux-ready", Guid.NewGuid().ToString("N"));

    public LinuxReadyTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // Both keys; the repositories' alone, which publish without the AUR; the repositories' public key without its secret;
    // and half of the AUR's, which fail.
    [Theory]
    [InlineData("THERMI_REPOSITORY_KEY;THERMI_REPOSITORY_PUB;AUR_SSH_KEY;AUR_HOST_KEY", "aur=true")]
    [InlineData("THERMI_REPOSITORY_KEY;THERMI_REPOSITORY_PUB", "aur=false")]
    [InlineData("THERMI_REPOSITORY_PUB;AUR_SSH_KEY;AUR_HOST_KEY", null)]
    [InlineData("THERMI_REPOSITORY_KEY;THERMI_REPOSITORY_PUB;AUR_HOST_KEY", null)]
    public async Task TheRepositoriesPublishWithTheirKeyAndTheAurWithItsOwn(string set, string? aur)
    {
        var output = Path.Combine(_folder, "output");
        var given = set.Split(';', StringSplitOptions.RemoveEmptyEntries);
        var environment = Variables.ToDictionary(name => name, name => given.Contains(name, StringComparer.Ordinal) ? "set" : "", StringComparer.Ordinal);
        environment["GITHUB_OUTPUT"] = output;
        environment["GITHUB_STEP_SUMMARY"] = Path.Combine(_folder, "summary");

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Path.Combine(TestRecordings.RepoRoot(), "scripts", "linux-ready.ps1")],
            TimeSpan.FromMinutes(1),
            environment);

        Assert.True(code == (aur is null ? 1 : 0), said);
        if (aur is not null)
        {
            Assert.Equal(aur, (await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken)).Trim());
        }
    }
}
