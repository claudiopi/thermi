using System.Text.Json;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What scripts/ci-plan.ps1 runs of the CI for a pull request's changed files, run by PowerShell 7: a false skip lets a
/// break merge, so a file it does not know runs everything.
/// </summary>
public sealed class CiPlanTests : IDisposable
{
    private readonly string _changed = Path.Combine(AppContext.BaseDirectory, "ci-plan", Guid.NewGuid().ToString("N") + ".txt");

    public CiPlanTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_changed)!);
    }

    public void Dispose()
    {
        File.Delete(_changed);
        File.Delete(Path.ChangeExtension(_changed, ".json"));
    }

    // Docs anywhere but src/, specs too, whose budgets Core's and the page's jobs count; the notices, which their own check
    // reads, and a project's README, which a package may carry; the page with docs; the CI itself; and nothing git could tell.
    [Theory]
    [InlineData("docs/QUICKSTART.md;docs/specs/008-macos/spec.md;.claude/agents/reviewer.md", "docs")]
    [InlineData("README.md;THIRD-PARTY-NOTICES.md", "all")]
    [InlineData("src/Thermi.Client/README.md", "all")]
    [InlineData("src/Thermi.Settings.Web/src/App.tsx;AGENTS.md", "page")]
    [InlineData(".github/workflows/ci.yml;docs/RELEASES.md", "all")]
    [InlineData("", "all")]
    public async Task APullRequestRunsTheJobsItsFilesCanAffect(string files, string scope)
    {
        await File.WriteAllLinesAsync(_changed, files.Split(';'), TestContext.Current.CancellationToken);
        var plan = Path.Combine(TestRecordings.RepoRoot(), "scripts", "ci-plan.ps1");

        var json = Path.ChangeExtension(_changed, ".json");
        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh", ["-NoProfile", "-NonInteractive", "-File", plan, "-Changed", _changed, "-Out", json], TimeSpan.FromMinutes(2));

        Assert.True(code == 0, said);
        using var planned = JsonDocument.Parse(await File.ReadAllTextAsync(json, TestContext.Current.CancellationToken));
        Assert.Equal(scope, planned.RootElement.GetProperty("scope").GetString());
    }
}
