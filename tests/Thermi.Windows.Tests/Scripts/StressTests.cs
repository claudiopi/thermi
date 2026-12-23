using System.Text.Json;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What scripts/stress.ps1 makes of a Stress run's jobs, from what GitHub answers of them and their logs, saved as a test's
/// own folder: the check that finds flaky tests, run by PowerShell 7.
/// </summary>
public sealed class StressTests : IDisposable
{
    private const string NoRunner = "The job was not acquired by Runner of type hosted even after multiple attempts";

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "stress-runs", Guid.NewGuid().ToString("N"));

    // The jobs that failed, each as "<round> <job>" with its id, and those of them GitHub found no runner for.
    private readonly Dictionary<string, int> _failed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _lost = new(StringComparer.Ordinal);

    public StressTests()
    {
        Directory.CreateDirectory(_folder);
    }

    // A night's run as GitHub answered for it, cut to three jobs a round: it found no Mac for five of its ten rounds, whose
    // tests nothing says are flaky, and every job that ran passed.
    [Fact]
    public async Task ARoundGitHubFoundNoRunnerForIsNoFailure()
    {
        var run = Path.Combine(TestRecordings.RepoRoot(), "tests", "Thermi.Windows.Tests", "Scripts", "Runs", "51096911413.json");
        File.Copy(run, Path.Combine(_folder, "jobs.json"));

        var (code, found, summary) = await JudgeAsync();

        Assert.Equal((0, 0), (code, found.Count));
        Assert.Contains(summary, line => line.Contains("🍎 macOS tests", StringComparison.Ordinal)
            && line.EndsWith(": 2, 3, 4, 6, 8.", StringComparison.Ordinal));
    }

    // Three rounds, in the shapes the CI's logs have: a .NET test that failed in every round, in two jobs of the first; a
    // Python peer's traceback; Playwright's failures as the Linux page job prints them and as scripts/check.ps1 does on
    // Windows, where the tests it interrupted are no failure; Vitest's; and a job that failed naming no test. Each test is
    // one entry, its rounds counted once however many jobs it failed in, with the message that says what broke; the one of
    // every round is broken, and its row of the summary says so. A message's backticks, pipes and mentions, which come from
    // programs outside the repo, keep their row of the summary whole and notify no one. A job GitHub found no runner for in
    // one round leaves a test that failed in the others broken, and one it found none for in any round proves nothing, so
    // it is a failure, as is one that ran and whose log GitHub does not give.
    [Fact]
    public async Task EachFailedTestIsOneEntryWithItsRounds()
    {
        string[] core = ["  failed Thermi.Tests.CoreTests.TheReadingHolds (128ms)", "    Assert.Equal() Failure: `a|b` from @thermi"];
        Save("1 Core", ["FAIL tests and coverage", .. core]);
        Save("1 Thermi.Tests on Linux", ["FAIL tests on Linux", .. core]);
        Save("2 Core", ["FAIL tests and coverage", .. core]);
        Save("3 Core", ["FAIL tests and coverage", .. core]);
        Save("2 Linux tests", [
            "2026-12-02T20:47:22.9309616Z FAIL Linux tests",
            "2026-12-02T20:47:22.9409048Z   failed Thermi.Linux.Tests.Frames.FramesTests.TheFramesSocketTakesOnlyWellFormedFrames(client: Crowd) (16s 339ms)",
            "2026-12-02T20:47:22.9409100Z     Traceback (most recent call last):",
            "2026-12-02T20:47:22.9409200Z     BrokenPipeError: [Errno 32] Broken pipe",
            "2026-12-02T20:47:22.9409300Z ##[error]Process completed with exit code 1.",
        ]);
        Save("3 Settings page on Linux", [
            "2026-12-02T00:53:32.0660655Z     Error Context: results/Linux-every-extension-off-webkit/error-context.md",
            "2026-12-02T00:53:32.0661144Z ",
            "2026-12-02T00:53:32.0661219Z   2 failed",
            "2026-12-02T00:53:32.0661741Z     [chromium] › Linux.spec.ts:82:5 › TheWindowFollowsTheLinuxDesktop › every extension off ──",
            "2026-12-02T00:53:32.0662468Z     [webkit] › Linux.spec.ts:82:5 › TheWindowFollowsTheLinuxDesktop › every extension off ────",
            "2026-12-02T00:53:32.0662932Z   196 passed (8.1m)",
        ]);
        await ShownAsync("3 Settings page", "FAIL web page tests", [
            "  ✘  3 [edge] › Quality.spec.ts:10:5 › TheWindowFits › every theme (5.0s)",
            "    Error Context: results/Quality-every-theme-edge/error-context.md",
            "  1 failed",
            "    [edge] › Quality.spec.ts:10:5 › TheWindowFits › every theme ──────",
            "  1 interrupted",
            "    [edge] › Other.spec.ts:3:1 › TheOtherPage › shows an error once ─────",
            "  40 passed (1.2m)",
        ]);
        await ShownAsync("1 Settings page", "FAIL web unit tests", [
            " FAIL  logic/edit.test.ts > undo > takes the last edit back",
            "AssertionError: expected 2 to be 1",
            "Vitest caught 1 unhandled error during the test run.",
            " Test Files  1 failed | 30 passed (31)",
        ]);
        Save("2 Installers", ["FAIL web lint", "##[error]Process completed with exit code 1."]);
        Save("1 macOS tests", ["  failed Thermi.MacOS.Tests.OverlayTests.TheOverlayShows (2s 10ms)"]);
        Lose("2 macOS tests");
        Save("3 macOS tests", ["  failed Thermi.MacOS.Tests.OverlayTests.TheOverlayShows (1s 900ms)"]);
        Lose("1 Arm tests");
        Lose("2 Arm tests");
        Lose("3 Arm tests");
        Log("2 Package");
        await SaveJobsAsync(rounds: 3);

        var (code, found, summary) = await JudgeAsync();

        Assert.Equal(1, code);
        Assert.Equal(
            [
                ("Arm tests (no round found a runner)", "1,2,3", true, ""),
                ("Installers (no test named)", "2", false, "FAIL web lint"),
                ("Package (its log could not be read)", "2", false, ""),
                ("Thermi.Linux.Tests.Frames.FramesTests.TheFramesSocketTakesOnlyWellFormedFrames(client: Crowd)", "2", false,
                    "BrokenPipeError: [Errno 32] Broken pipe"),
                ("Thermi.MacOS.Tests.OverlayTests.TheOverlayShows", "1,3", true, ""),
                ("Thermi.Tests.CoreTests.TheReadingHolds", "1,2,3", true, "Assert.Equal() Failure: `a|b` from @thermi"),
                ("[chromium] Linux.spec.ts › TheWindowFollowsTheLinuxDesktop › every extension off", "3", false, ""),
                ("[edge] Quality.spec.ts › TheWindowFits › every theme", "3", false, ""),
                ("[webkit] Linux.spec.ts › TheWindowFollowsTheLinuxDesktop › every extension off", "3", false, ""),
                ("logic/edit.test.ts > undo > takes the last edit back", "1", false, ""),
            ],
            found);
        var rows = summary.Where(line => line.StartsWith("| `", StringComparison.Ordinal)).ToList();
        var row = rows.Single(line => line.Contains("TheReadingHolds", StringComparison.Ordinal));
        var cells = row.Where((each, at) => each == '|' && (at == 0 || row[at - 1] != '\\')).Count();
        Assert.Equal((5, 4, false), (cells, row.Count(each => each == '`'), row.Contains("@thermi", StringComparison.Ordinal)));
        var marked = found.Select(each => rows.Single(line => line.Contains(each.Test!, StringComparison.Ordinal)))
            .Select(line => line.Contains(", broken |", StringComparison.Ordinal));
        Assert.Equal([.. found.Select(each => each.Every)], [.. marked]);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // What the script finds, by its name, and the lines of the summary it writes.
    private async Task<(int Code, List<(string? Test, string Rounds, bool Every, string? Message)> Found, string[] Summary)> JudgeAsync()
    {
        var stress = Path.Combine(TestRecordings.RepoRoot(), "scripts", "stress.ps1");
        var json = Path.Combine(_folder, "found.json");
        var summary = Path.Combine(_folder, "summary.md");
        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", stress, "-Logs", _folder, "-Out", json],
            TimeSpan.FromMinutes(2),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["GITHUB_STEP_SUMMARY"] = summary });
        TestContext.Current.TestOutputHelper?.WriteLine(said);
        using var written = JsonDocument.Parse(await File.ReadAllTextAsync(json, TestContext.Current.CancellationToken));
        var found = written.RootElement.EnumerateArray()
            .Select(each => (
                Test: each.GetProperty("Test").GetString(),
                Rounds: string.Join(',', each.GetProperty("Rounds").EnumerateArray().Select(round => round.GetInt32())),
                Every: each.GetProperty("Every").GetBoolean(),
                Message: each.GetProperty("Message").GetString()))
            .OrderBy(each => each.Test, StringComparer.Ordinal)
            .ToList();
        return (code, found, await File.ReadAllLinesAsync(summary, TestContext.Current.CancellationToken));
    }

    // What scripts/check.ps1 prints of a failed step's output, through its own Show-Errors, as the Windows page job does.
    private async Task ShownAsync(string job, string step, string[] output)
    {
        var raw = Path.Combine(_folder, job + ".raw");
        var log = Log(job);
        await File.WriteAllLinesAsync(raw, output, TestContext.Current.CancellationToken);
        var root = TestRecordings.RepoRoot();
        var command = $"$root = '{root}'; . (Join-Path $root 'scripts' 'check-steps.ps1'); "
            + $"@('{step}') + @(Show-Errors (Get-Content -Encoding utf8 '{raw}') 6>&1 | ForEach-Object {{ \"$_\" }}) | Set-Content -Encoding utf8 '{log}'";
        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", command], TimeSpan.FromMinutes(2));
        Assert.True(code == 0, said);
    }

    private void Save(string job, string[] lines) => File.WriteAllLines(Log(job), lines);

    private void Lose(string job)
    {
        Log(job);
        _lost.Add(job);
    }

    // The log of a job that failed, which the script finds by the job's id.
    private string Log(string job)
    {
        _failed[job] = _failed.Count + 1;
        return Path.Combine(_folder, $"{_failed[job]}.log");
    }

    // Every job of every round, as GitHub answers for them: one that is not among the failed passed.
    private Task SaveJobsAsync(int rounds)
    {
        var names = _failed.Keys.Select(job => job[2..]).Distinct(StringComparer.Ordinal).ToList();
        var jobs = Enumerable.Range(1, rounds).SelectMany(round => names.Select(name => $"{round} {name}")).Select(job => new
        {
            id = _failed.GetValueOrDefault(job),
            name = $"Round {job[..1]} / {job[2..]}",
            conclusion = _lost.Contains(job) ? "cancelled" : _failed.ContainsKey(job) ? "failure" : "success",
            steps = _lost.Contains(job) ? [] : new[] { new { name = "Set up job", conclusion = "success" } },
            annotations = _lost.Contains(job) ? new[] { new { message = NoRunner } } : [],
        });
        return File.WriteAllTextAsync(Path.Combine(_folder, "jobs.json"), JsonSerializer.Serialize(jobs), TestContext.Current.CancellationToken);
    }
}
