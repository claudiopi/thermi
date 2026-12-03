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

    // Three rounds: a .NET test that failed in every round, in two jobs of the first; a Python peer's traceback; a
    // Playwright and a Vitest failure; and a job that failed naming no test. Each test is one entry, its rounds counted
    // once however many jobs it failed in, with the message that says what broke; the one of every round is broken.
    [Fact]
    public async Task EachFailedTestIsOneEntryWithItsRounds()
    {
        const string Core = "failed Thermi.Tests.CoreTests.TheReadingHolds (128ms)\n    Assert.Equal() Failure: Values differ\n";
        Save("1 Core", "FAIL tests and coverage\n  " + Core);
        Save("1 Thermi.Tests on Linux", "FAIL tests on Linux\n  " + Core);
        Save("2 Core", Core);
        Save("3 Core", Core);
        Save("2 Linux tests", "2026-12-03T00:06:27.4478194Z FAIL Linux tests\n2026-12-03T00:06:27.5131192Z   failed Thermi.Linux.Tests.Frames.FramesTests"
            + ".TheSocketHolds(client: Crowd) (16s 339ms)\n2026-12-03T00:06:27.5Z     Traceback (most recent call last):\n"
            + "2026-12-03T00:06:27.5Z     BrokenPipeError: [Errno 32] Broken pipe\n2026-12-03T00:06:27.5Z ##[error]Process completed with exit code 1.\n");
        Save("3 Settings page on Linux", "  1 failed\n    [webkit] › tests/Quality.spec.ts:10:5 › TheWindowFits › every theme ──────\n  40 passed\n");
        Save("3 Settings page", " FAIL  src/logic/edit.test.ts > undo > takes the last edit back 12ms\n");
        Save("2 Installers", "FAIL web lint\n##[error]Process completed with exit code 1.\n");

        var stress = Path.Combine(TestRecordings.RepoRoot(), "scripts", "stress.ps1");
        var (code, said) = await DesktopProcess.RunAsync(
            "pwsh", ["-NoProfile", "-NonInteractive", "-File", stress, "-Logs", _folder, "-Rounds", "3"], TimeSpan.FromMinutes(2));
        TestContext.Current.TestOutputHelper?.WriteLine(said);
        var found = JsonDocument.Parse(said).RootElement.EnumerateArray()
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
                ("Thermi.Linux.Tests.Frames.FramesTests.TheSocketHolds(client: Crowd)", "2", false, "BrokenPipeError: [Errno 32] Broken pipe"),
                ("Thermi.Tests.CoreTests.TheReadingHolds", "1,2,3", true, "Assert.Equal() Failure: Values differ"),
                ("[webkit] tests/Quality.spec.ts › TheWindowFits › every theme", "3", false, ""),
                ("src/logic/edit.test.ts > undo > takes the last edit back", "3", false, ""),
            ],
            found);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Save(string job, string log) => File.WriteAllText(Path.Combine(_folder, job + ".log"), log);
}
