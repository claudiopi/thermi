using System.Text.Json.Nodes;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What scripts/runner-loss.ps1 makes of a CI run whose first attempt failed, from runs GitHub answered for, saved in
/// <c>Runs</c>: it reruns one that failed only because GitHub found no runner for some jobs, and nothing else.
/// </summary>
public sealed class RunnerLossTests : IDisposable
{
    private const string Lost = "The job was not acquired by Runner of type hosted even after multiple attempts";

    private static readonly string Script = Path.Combine(TestRecordings.RepoRoot(), "scripts", "runner-loss.ps1");
    private static readonly string Runs = Path.Combine(TestRecordings.RepoRoot(), "tests", "Thermi.Windows.Tests", "Scripts", "Runs");

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "runner-loss", Guid.NewGuid().ToString("N"));
    private readonly string _summary;

    public RunnerLossTests()
    {
        Directory.CreateDirectory(_folder);
        _summary = Path.Combine(_folder, "summary.md");
    }

    public enum Change
    {
        None,
        RerunAlready,
        NoWordOfARunner,
        EveryFailedJobLost,
        PullRequestPushedSince,
        PullRequestListedAfterAnOlder,
    }

    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
    }

    // A main run whose one Mac job found no runner; a pull request's where one Mac job found none and another failed its
    // tests, as it is and with GitHub's word of a lost runner on that one too, which ran its steps; the main run rerun
    // already, its job with no word of a runner, as a pull request's run a newer push stands for, and as the
    // newest of a pull request's, each listed after the other run, as GitHub lists two of one second in any order.
    // Rows: each a condition of a rerun, but the real failure as GitHub recorded it, which the owner asked for as the edge.
    [Theory]
    [InlineData("47158739001", Change.None, "🍎 Thermi.Tests on macOS")]
    [InlineData("47164107547", Change.None, "")]
    [InlineData("47164107547", Change.EveryFailedJobLost, "")]
    [InlineData("47158739001", Change.RerunAlready, "")]
    [InlineData("47158739001", Change.NoWordOfARunner, "")]
    [InlineData("47158739001", Change.PullRequestPushedSince, "")]
    [InlineData("47158739001", Change.PullRequestListedAfterAnOlder, "🍎 Thermi.Tests on macOS")]
    public async Task OnlyARunThatFoundNoRunnerRunsAgain(string run, Change change, string rerun)
    {
        var told = await RunAsync(await ReadAsync(run, change));

        if (rerun.Length == 0)
        {
            Assert.Empty(told);
        }
        else
        {
            Assert.Contains($"`{rerun}`", told, StringComparison.Ordinal);
        }
    }

    // The second attempt's gate names the jobs its first lost, rerunning nothing.
    [Fact]
    public async Task TheSecondAttemptNamesWhatItRanAgain()
    {
        var told = await RunAsync(await ReadAsync("47158739001", Change.RerunAlready), "-Explain");

        Assert.Contains("`🍎 Thermi.Tests on macOS`", told, StringComparison.Ordinal);
    }

    // The jobs it leaves out as failing only for another's sake are named as the CI names them, and its workflow follows
    // the CI by its name.
    [Fact]
    public void ItNamesTheCiAsTheCiNamesItself()
    {
        var ci = File.ReadAllText(Path.Combine(TestRecordings.RepoRoot(), ".github", "workflows", "ci.yml"));
        var loss = File.ReadAllText(Path.Combine(TestRecordings.RepoRoot(), ".github", "workflows", "runner-loss.yml"));
        var name = ci.Split('\n')[0].TrimEnd('\r')["name: ".Length..];

        Assert.Contains("name: CI gate", ci, StringComparison.Ordinal);
        Assert.Contains("name: 📊 Stats dashboard", ci, StringComparison.Ordinal);
        Assert.Contains($"workflows: [{name}]", loss, StringComparison.Ordinal);
    }

    private static async Task<JsonNode> ReadAsync(string run, Change change)
    {
        var read = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Runs, $"{run}.json"), TestContext.Current.CancellationToken))!;
        switch (change)
        {
            case Change.RerunAlready:
                read["run_attempt"] = 2;
                break;
            case Change.NoWordOfARunner:
                read["annotations"] = new JsonObject();
                break;
            case Change.EveryFailedJobLost:
                foreach (var job in read["annotations"]!.AsObject())
                {
                    job.Value!.AsArray().Add(new JsonObject { ["annotation_level"] = "failure", ["message"] = Lost });
                }

                break;
            case Change.PullRequestPushedSince:
                read["event"] = "pull_request";
                read["runs"] = new JsonArray(read["id"]!.GetValue<long>(), read["id"]!.GetValue<long>() + 1);
                break;
            case Change.PullRequestListedAfterAnOlder:
                read["event"] = "pull_request";
                read["runs"] = new JsonArray(read["id"]!.GetValue<long>() - 1, read["id"]!.GetValue<long>());
                break;
            case Change.None:
            default:
                break;
        }

        return read;
    }

    private async Task<string> RunAsync(JsonNode read, params string[] options)
    {
        var recorded = Path.Combine(_folder, "run.json");
        await File.WriteAllTextAsync(recorded, read.ToJsonString(), TestContext.Current.CancellationToken);

        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", Script, "-Recorded", recorded, .. options],
            TimeSpan.FromMinutes(1),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["GITHUB_STEP_SUMMARY"] = _summary });

        Assert.True(code == 0, said);
        return File.Exists(_summary) ? await File.ReadAllTextAsync(_summary, TestContext.Current.CancellationToken) : "";
    }
}
