using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// The CI's coverage, as <c>scripts/coverage.ps1</c> counts it for the dashboard: the gate that holds each project a run
/// measured to its floor, each with one and no floor under the base's, and the total of every line measured; run by
/// PowerShell 7 on runs and reports of the test's own.
/// </summary>
public sealed class CoverageFloorsTests : IDisposable
{
    private static readonly string Coverage = Path.Combine(TestRecordings.RepoRoot(), "scripts", "coverage.ps1");

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "coverage-runs", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    // Core's lines and branches as the run measured them, none when it measured nothing of Core, which fails only a run of
    // every test; Core's floor, none when it has none; and whether the base's commit is there, whose floor is 90. A project
    // with no floor fails twice: it has none, and the base's went away. The check's own run holds no app at all, and every
    // project of Thermi.Tests, whose faults it counts every one of.
    [Theory]
    [InlineData("90", "90", false, true, 0)]
    [InlineData("89.9", "90", false, true, 1)]
    [InlineData("", "95", false, true, 0)]
    [InlineData("", "90", true, true, 1)]
    [InlineData("90", "", false, true, 2)]
    [InlineData("95", "89", false, true, 1)]
    [InlineData("90", "90", false, false, 1)]
    [InlineData("90", "90", null, true, 0)]
    public async Task AProjectKeepsItsFloorAndAFloorOnlyGoesUp(string measured, string floor, bool? everyTestRan, bool baseThere, int faults)
    {
        var lines = measured.Length == 0 ? "$null" : measured;
        var set = floor.Length == 0
            ? "$floors['Thermi.Tests'].Remove('Thermi.Core')"
            : $"$floors['Thermi.Tests']['Thermi.Core'] = {floor}";
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            . '{{Coverage}}'
            $floors = $coverageFloors
            {{set}}
            $coverage = @{ 'Thermi.Core' = @{ lines = {{lines}}; branches = {{lines}} } }
            $run = @{ Coverage = $coverage{{(everyTestRan is null ? "" : "; App = @{}; Web = $null")}} }
            $mine = 'Thermi\.Core|No commit'
            if ({{(everyTestRan is null ? "$true" : "$false")}}) {
                foreach ($project in @($coverageMeasured['Thermi.Tests'].Values) -ne 'Thermi.Core') { $coverage[$project] = @{ lines = 100; branches = 100 } }
                $mine = '.'
            }
            $base = {{(baseThere ? "@{ 'Thermi.Tests' = @{ 'Thermi.Core' = 90 } }" : "$null")}}
            $complete = ${{(everyTestRan == true ? "true" : "false")}}
            exit @(Get-FloorFaults $run $floors $base -Complete:$complete | Where-Object { $_ -match $mine }).Count
            """;

        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", script], TimeSpan.FromMinutes(1));

        Assert.True(code == faults, $"{code} faults, not {faults}: {said}");
    }

    // A line of Thermi.App that the Windows tests ran and the Linux tests did not counts once, as run, though each OS's
    // report names it from its own checkout; the total waits for a run of every test, and for every module's report.
    [Fact]
    public async Task TheTotalCountsEachLineOnce()
    {
        Directory.CreateDirectory(_folder);
        WriteReport("Thermi.Windows.Tests.rest.coverage.1.json", @"windows-checkout\src\Thermi.App\Item.cs", """{ "1": 1, "2": 0 }""");
        WriteReport("Thermi.Linux.Tests.coverage.1.json", "linux-checkout/src/Thermi.App/Item.cs", """{ "1": 0, "2": 0, "3": 1 }""");
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            . '{{Coverage}}'
            $app = @{}
            foreach ($tests in @($coverageMeasured.Keys) -ne 'Thermi.Tests') { $app[$tests] = (Read-AppCoverage '{{_folder}}' @($tests)).Modules }
            $parts = @{}
            foreach ($project in $coverageMeasured['Thermi.Tests'].Values) { $parts[$project] = @{ linesTotal = 10; linesCovered = 5 } }
            $run = @{ Coverage = $parts; App = $app; Web = @{ linesTotal = 10; linesCovered = 10 } }
            if ($null -ne (Get-TotalCoverage $run)) { exit 1 }
            if ($null -ne (Get-TotalCoverage @{ Coverage = $parts; App = @{}; Web = $run.Web } -Complete)) { exit 2 }
            foreach ($tests in @($app.Keys)) { foreach ($module in $coverageMeasured[$tests].Keys) { $app[$tests][$module] ??= @{ Lines = @{} } } }
            exit [Math]::Round(100 * (Get-TotalCoverage $run -Complete))
            """;

        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", script], TimeSpan.FromMinutes(1));

        // Of 3 lines of the app, 2 ran; of Thermi.Tests' 4 projects, 20 of 40; of the page, 10 of 10: 32 of 53.
        Assert.True(code == 6038, $"{code}: {said}");
    }

    private void WriteReport(string name, string file, string lines)
    {
        var escaped = file.Replace(@"\", @"\\", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(_folder, name), $$"""
            { "Thermi.App.dll": { "{{escaped}}": { "Item": { "Run()": { "Lines": {{lines}}, "Branches": [] } } } } }
            """);
    }
}
