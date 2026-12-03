using System.Text.Json.Nodes;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What scripts/runner-loss.ps1 makes of a CI run whose first attempt failed, from runs GitHub answered for, saved in
/// <c>Runs</c>: it reruns one that failed only because GitHub found no runner for some jobs, and nothing else.
/// </summary>
public sealed class RunnerLossTests : IDisposable
{
    private static readonly string Script = Path.Combine(TestRecordings.RepoRoot(), "scripts", "runner-loss.ps1");
    private static readonly string Runs = Path.Combine(TestRecordings.RepoRoot(), "tests", "Thermi.Windows.Tests", "Scripts", "Runs");

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "runner-loss", Guid.NewGuid().ToString("N"));

    public RunnerLossTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    // A main run whose one Mac job found no runner; a pull request's where one Mac job found none and another failed its
    // tests; one a newer push cancelled, after its plan ran; the first run again, rerun already; and the first again, its
    // job cancelled before a step with no word from GitHub of a runner.
    [Theory]
    [InlineData("47158739001", 1, true, "🍎 Thermi.Tests on macOS")]
    [InlineData("47164107547", 1, true, "")]
    [InlineData("47171969190", 1, true, "")]
    [InlineData("47158739001", 2, true, "")]
    [InlineData("47158739001", 1, false, "")]
    public async Task OnlyARunThatFoundNoRunnerRunsAgain(string run, int attempt, bool annotated, string rerun)
    {
        var read = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Runs, $"{run}.json"), TestContext.Current.CancellationToken))!;
        read["run_attempt"] = attempt;
        if (!annotated)
        {
            read["annotations"] = new JsonObject();
        }
        var recorded = Path.Combine(_folder, $"{run}.json");
        await File.WriteAllTextAsync(recorded, read.ToJsonString(), TestContext.Current.CancellationToken);

        var summary = Path.Combine(_folder, "summary.md");

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Script, "-Recorded", recorded],
            TimeSpan.FromMinutes(1),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["GITHUB_STEP_SUMMARY"] = summary });

        Assert.True(code == 0, said);
        var told = File.Exists(summary) ? await File.ReadAllTextAsync(summary, TestContext.Current.CancellationToken) : "";
        if (rerun.Length == 0)
        {
            Assert.Empty(told);
        }
        else
        {
            Assert.Contains($"`{rerun}`", told, StringComparison.Ordinal);
        }
    }

    // The jobs it leaves out as failing only for another's sake are named as the CI names them, and its workflow follows
    // the CI by its name.
    [Fact]
    public void ItNamesTheCiAsTheCiNamesItself()
    {
        var ci = File.ReadAllText(Path.Combine(TestRecordings.RepoRoot(), ".github", "workflows", "ci.yml"));
        var script = File.ReadAllText(Script);

        Assert.Contains("$derived = 'CI gate', '📊 Stats dashboard'", script, StringComparison.Ordinal);
        Assert.Contains("name: CI gate", ci, StringComparison.Ordinal);
        Assert.Contains("name: 📊 Stats dashboard", ci, StringComparison.Ordinal);
        var loss = File.ReadAllText(Path.Combine(TestRecordings.RepoRoot(), ".github", "workflows", "runner-loss.yml"));
        var name = ci.Split('\n')[0].TrimEnd('\r')["name: ".Length..];
        Assert.Contains($"workflows: [{name}]", loss, StringComparison.Ordinal);
    }
}
