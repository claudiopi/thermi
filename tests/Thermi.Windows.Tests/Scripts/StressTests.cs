using System.Text.Json;
using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// What scripts/stress.ps1 makes of a Stress run's failed jobs, from their logs saved as a test's own folder: the check
/// that finds flaky tests, run by PowerShell 7.
/// </summary>
public sealed class StressTests : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "stress-runs", Guid.NewGuid().ToString("N"));

    public StressTests()
    {
        Directory.CreateDirectory(_folder);
    }

    // Three rounds, in the shapes the CI's logs have: a .NET test that failed in every round, in two jobs of the first; a
    // Python peer's traceback; Playwright's failures as the Linux page job prints them and as scripts/check.ps1 does on
    // Windows, where the tests it interrupted are no failure; Vitest's; and a job that failed naming no test. Each test is
    // one entry, its rounds counted once however many jobs it failed in, with the message that says what broke; the one of
    // every round is broken. A message's backticks, pipes and mentions, which come from programs outside the repo, keep
    // their row of the summary whole and notify no one. Each test opens an issue, but one already open, whose title turns
    // from flaky to broken and which is told so.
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

        var stress = Path.Combine(TestRecordings.RepoRoot(), "scripts", "stress.ps1");
        var json = Path.Combine(_folder, "found.json");
        var summary = Path.Combine(_folder, "summary.md");
        var issues = FakeGh();
        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh",
            ["-NoProfile", "-NonInteractive", "-File", stress, "-Logs", _folder, "-Rounds", "3", "-Out", json, "-Issues", "-Repo", "owner/thermi"],
            TimeSpan.FromMinutes(2),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GITHUB_STEP_SUMMARY"] = summary,
                ["GH_TOKEN"] = "no token: the real gh, were it found first, is refused",
                ["PATH"] = Path.GetDirectoryName(issues) + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            });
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

        Assert.Equal(1, code);
        Assert.Equal(
            [
                ("Installers (no test named)", "2", false, "FAIL web lint"),
                ("Thermi.Linux.Tests.Frames.FramesTests.TheFramesSocketTakesOnlyWellFormedFrames(client: Crowd)", "2", false,
                    "BrokenPipeError: [Errno 32] Broken pipe"),
                ("Thermi.Tests.CoreTests.TheReadingHolds", "1,2,3", true, "Assert.Equal() Failure: `a|b` from @thermi"),
                ("[chromium] Linux.spec.ts › TheWindowFollowsTheLinuxDesktop › every extension off", "3", false, ""),
                ("[edge] Quality.spec.ts › TheWindowFits › every theme", "3", false, ""),
                ("[webkit] Linux.spec.ts › TheWindowFollowsTheLinuxDesktop › every extension off", "3", false, ""),
                ("logic/edit.test.ts > undo > takes the last edit back", "1", false, ""),
            ],
            found);
        var row = (await File.ReadAllLinesAsync(summary, TestContext.Current.CancellationToken))
            .Single(line => line.Contains("TheReadingHolds", StringComparison.Ordinal));
        var cells = row.Where((each, at) => each == '|' && (at == 0 || row[at - 1] != '\\')).Count();
        Assert.Equal((5, 4, false), (cells, row.Count(each => each == '`'), row.Contains("@thermi", StringComparison.Ordinal)));
        using var filed = JsonDocument.Parse(await File.ReadAllTextAsync(issues, TestContext.Current.CancellationToken));
        var titles = filed.RootElement.EnumerateArray().Select(issue => issue.GetProperty("title").GetString()).Order(StringComparer.Ordinal);
        var told = filed.RootElement[0].GetProperty("comments").EnumerateArray().Any(
            comment => comment.GetString()!.Contains("main is broken", StringComparison.Ordinal));
        Assert.Equal(
            [.. found.Select(each => $"{(each.Every ? "Broken" : "Flaky")}: {each.Test}").Order(StringComparer.Ordinal), "told"],
            [.. titles, told ? "told" : "untold"]);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // What scripts/check.ps1 prints of a failed step's output, through its own Show-Errors, as the Windows page job does.
    private async Task ShownAsync(string job, string step, string[] output)
    {
        var raw = Path.Combine(_folder, job + ".raw");
        var log = Path.Combine(_folder, job + ".log");
        await File.WriteAllLinesAsync(raw, output, TestContext.Current.CancellationToken);
        var root = TestRecordings.RepoRoot();
        var command = $"$root = '{root}'; . (Join-Path $root 'scripts' 'check-steps.ps1'); "
            + $"@('{step}') + @(Show-Errors (Get-Content -Encoding utf8 '{raw}') 6>&1 | ForEach-Object {{ \"$_\" }}) | Set-Content -Encoding utf8 '{log}'";
        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", command], TimeSpan.FromMinutes(2));
        Assert.True(code == 0, said);
    }

    // A gh of the test's own, first on the path: a repository's issues in a file, one already open as flaky. It refuses a
    // list among its arguments, which the real gh, a program and no script, would get split into separate arguments.
    private string FakeGh()
    {
        var bin = Directory.CreateDirectory(Path.Combine(_folder, "bin")).FullName;
        var issues = Path.Combine(bin, "issues.json");
        File.WriteAllText(issues, """[{ "number": 7, "title": "Flaky: Thermi.Tests.CoreTests.TheReadingHolds", "comments": [] }]""");
        File.WriteAllText(Path.Combine(bin, "gh.ps1"), $$"""
            $given = $args
            if ($given | Where-Object { $_ -is [array] }) { Write-Error "gh takes no list: $($given -join ' ')"; exit 1 }
            function Option([string]$name) { $given[[array]::IndexOf($given, $name) + 1] }
            $issues = @(Get-Content '{{issues}}' -Raw | ConvertFrom-Json)
            switch ("$($given[0]) $($given[1])") {
                'issue list' { $issues | Select-Object number, title | ConvertTo-Json -AsArray }
                'issue edit' { ($issues | Where-Object number -eq ([int]$given[2])).title = Option '--title' }
                'issue comment' { ($issues | Where-Object number -eq ([int]$given[2])).comments += Option '--body' }
                'issue create' { $issues += [pscustomobject]@{ number = 8 + $issues.Count; title = Option '--title'; comments = @(Option '--body') } }
            }
            $issues | ConvertTo-Json -AsArray -Depth 4 | Set-Content '{{issues}}' -Encoding utf8
            exit 0
            """);
        return issues;
    }

    private void Save(string job, string[] lines) => File.WriteAllLines(Path.Combine(_folder, job + ".log"), lines);
}
