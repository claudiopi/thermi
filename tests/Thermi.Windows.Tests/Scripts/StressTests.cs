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
    // Windows; Vitest's; and a job that failed naming no test. Each test is one entry, its rounds counted once however many
    // jobs it failed in, with the message that says what broke; the one of every round is broken.
    [Fact]
    public async Task EachFailedTestIsOneEntryWithItsRounds()
    {
        string[] core = ["  failed Thermi.Tests.CoreTests.TheReadingHolds (128ms)", "    Assert.Equal() Failure: Values differ"];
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
            "2026-12-02T00:53:32.0660655Z     Error Context: test-results/Linux-every-extension-off-webkit/error-context.md",
            "2026-12-02T00:53:32.0661144Z ",
            "2026-12-02T00:53:32.0661219Z   2 failed",
            "2026-12-02T00:53:32.0661741Z     [chromium] › tests/Linux.spec.ts:82:5 › TheWindowFollowsTheLinuxDesktop › every extension off ──",
            "2026-12-02T00:53:32.0662468Z     [webkit] › tests/Linux.spec.ts:82:5 › TheWindowFollowsTheLinuxDesktop › every extension off ────",
            "2026-12-02T00:53:32.0662932Z   196 passed (8.1m)",
        ]);
        Save("3 Settings page", [
            "FAIL web page tests",
            "      1 failed",
            "        [edge] › tests/Quality.spec.ts:10:5 › TheWindowFits › every theme ──────",
            "  Run one test while you fix it: pwsh scripts/test.ps1 -Web tests/<file>.spec.ts -g \"<title>\"",
        ]);
        Save("1 Settings page", ["FAIL web unit tests", "   FAIL  src/logic/edit.test.ts > undo > takes the last edit back"]);
        Save("2 Installers", ["FAIL web lint", "##[error]Process completed with exit code 1."]);

        var stress = Path.Combine(TestRecordings.RepoRoot(), "scripts", "stress.ps1");
        var json = Path.Combine(_folder, "found.json");
        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh", ["-NoProfile", "-NonInteractive", "-File", stress, "-Logs", _folder, "-Rounds", "3", "-Out", json], TimeSpan.FromMinutes(2));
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
                ("Thermi.Tests.CoreTests.TheReadingHolds", "1,2,3", true, "Assert.Equal() Failure: Values differ"),
                ("[chromium] tests/Linux.spec.ts › TheWindowFollowsTheLinuxDesktop › every extension off", "3", false, ""),
                ("[edge] tests/Quality.spec.ts › TheWindowFits › every theme", "3", false, ""),
                ("[webkit] tests/Linux.spec.ts › TheWindowFollowsTheLinuxDesktop › every extension off", "3", false, ""),
                ("src/logic/edit.test.ts > undo > takes the last edit back", "1", false, ""),
            ],
            found);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Save(string job, string[] lines) => File.WriteAllLines(Path.Combine(_folder, job + ".log"), lines);
}
