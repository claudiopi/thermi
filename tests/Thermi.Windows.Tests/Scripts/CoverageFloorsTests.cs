using Thermi.Windows.Tests.Processes;

namespace Thermi.Windows.Tests.Scripts;

/// <summary>
/// The CI's coverage gate, which <c>scripts/stats.ps1 -Floors</c> runs: each project a run measured keeps its floor, each
/// has one, and no floor goes under the base's; run by PowerShell 7 on a run and a base of the test's own.
/// </summary>
public sealed class CoverageFloorsTests
{
    private static readonly string Coverage = Path.Combine(TestRecordings.RepoRoot(), "scripts", "coverage.ps1");

    // Core's lines and branches as the run measured them, none when it measured nothing of Core, which fails only a run of
    // every test; Core's floor, none when it has none; and the base's. A project with no floor fails twice: it has none,
    // and the base's went away.
    [Theory]
    [InlineData("90", "90", false, 0)]
    [InlineData("89.9", "90", false, 1)]
    [InlineData("", "95", false, 0)]
    [InlineData("", "90", true, 1)]
    [InlineData("90", "", false, 2)]
    [InlineData("95", "89", false, 1)]
    public async Task AProjectKeepsItsFloorAndAFloorOnlyGoesUp(string measured, string floor, bool everyTestRan, int faults)
    {
        var lines = measured.Length == 0 ? "$null" : measured;
        var set = floor.Length == 0
            ? "$floors['Thermi.Tests'].Remove('Thermi.Core')"
            : $"$floors['Thermi.Tests']['Thermi.Core'] = {floor}";
        var script = $$"""
            . '{{Coverage}}'
            $floors = $coverageFloors
            {{set}}
            $run = @{ Coverage = @{ 'Thermi.Core' = @{ lines = {{lines}}; branches = {{lines}} } }; App = @{}; Web = $null }
            $base = @{ 'Thermi.Tests' = @{ 'Thermi.Core' = 90 } }
            exit @(Get-FloorFaults $run $floors $base -Complete:${{(everyTestRan ? "true" : "false")}} | Where-Object { $_ -match 'Thermi\.Core' }).Count
            """;

        var (code, said) = await DesktopProcess.RunAsync("pwsh", ["-NoProfile", "-NonInteractive", "-Command", script], TimeSpan.FromMinutes(1));

        Assert.True(code == faults, $"{code} faults, not {faults}: {said}");
    }
}
