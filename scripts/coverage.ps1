# Dot-sourced by the check and the stats: what each test project measures, and the app's coverage from the Windows,
# Linux and macOS tests' reports, which each test process writes of its own, and on a Mac coverlet's console of what the
# app the tests start ran (scripts/macos-coverage.ps1); a line or branch that any of them ran counts once.

# The assemblies each test project measures, each with the project it is built from, as the dashboard names it: thermi
# and thermi-sensors are each OS's own. Thermi.Tests measures what it runs of the shared code and the tools, not the app,
# which each OS's tests measure where they run it.
$coverageMeasured = [ordered]@{
    'Thermi.Tests' = [ordered]@{
        'Thermi.Core' = 'Thermi.Core'; 'Thermi.Cli' = 'Thermi.Cli'; 'Thermi.Client' = 'Thermi.Client'; 'thermi-releases' = 'Thermi.Releases'
    }
    'Thermi.Windows.Tests' = [ordered]@{
        thermi = 'Thermi.Windows'; 'thermi-sensors' = 'Thermi.Sensors.Windows'; 'Thermi.App' = 'Thermi.App'; 'Thermi.Trust' = 'Thermi.Trust'
    }
    'Thermi.Linux.Tests' = [ordered]@{ thermi = 'Thermi.Linux'; 'thermi-sensors' = 'Thermi.Sensors.Linux'; 'Thermi.App' = 'Thermi.App' }
    'Thermi.MacOS.Tests' = [ordered]@{
        thermi = 'Thermi.MacOS'; 'thermi-cli' = 'Thermi.MacOS.Cli'; 'thermi-sensors' = 'Thermi.Sensors.MacOS'; 'Thermi.App' = 'Thermi.App'
    }
    # Thermi.MacOS.AppKit.Tests measures nothing and has no floor: it runs a few files of thermi's in its own process for
    # what only that process shows, as the GC handles, and Thermi.MacOS.Tests measures the Mac app's coverage.
}

# The code no test process measures, and why, so the dashboard's coverage lists every project its code table does.
$coverageUnmeasured = [ordered]@{
    'scripts' = 'not measured: each runs as a program of its own, in the check, the CI and some tests'
    'Thermi.Gnome' = 'not measured: it runs inside GNOME Shell, a process of its own in the Linux tests'
    'Thermi.Settings.Types' = 'not measured: it runs in the build; the page type-checks what it writes, and ContractTests read its schemas'
}

# The least share of lines and of branches each project keeps, by the tests that measure it: what each ran when its floor
# was set, two points under for the desktop tests and the page's, whose windows run a little more or less on each runner. A
# floor only goes up, which the CI's dashboard checks against the base's (scripts/stats.ps1 -Floors).
$coverageFloors = Get-Content (Join-Path $PSScriptRoot '..' 'tests' 'coverage-floors.json') -Raw | ConvertFrom-Json -AsHashtable

# Each module's lines and branches, merged from the reports each test project wrote under $Folder, and the modules each
# project's reports measured.
function Read-AppCoverage([string]$Folder, [string[]]$Projects) {
    $modules = @{}
    $measured = @{}
    foreach ($tests in $Projects) {
        $names = @{}
        foreach ($report in Get-ChildItem $Folder -Filter "$tests.*coverage*.json" -ErrorAction SilentlyContinue) {
            $read = Get-Content $report.FullName -Raw | ConvertFrom-Json -AsHashtable
            foreach ($module in $read.GetEnumerator()) { $names[[IO.Path]::GetFileNameWithoutExtension($module.Key)] += @($module.Value) }
        }
        $measured[$tests] = @($names.Keys)
        foreach ($name in $names.Keys) {
            if (-not $modules[$name]) { $modules[$name] = @{ Lines = @{}; Branches = @{} } }
            foreach ($files in $names[$name]) { Add-Hits $modules[$name] $files }
        }
    }
    @{ Modules = $modules; Measured = $measured }
}

# A report holds file, class, method, then each method's lines and branches. A line is keyed by its file from src/, so the
# same line run on two OSes, or in two jobs, counts once.
function Add-Hits($Into, $Files) {
    foreach ($file in $Files.GetEnumerator()) {
        $path = $file.Key -replace '\\', '/' -replace '^.*[/](?=src[/]Thermi[.])', ''
        foreach ($method in $file.Value.Values.ForEach({ $_.GetEnumerator() })) {
            foreach ($line in $method.Value.Lines.GetEnumerator()) {
                $key = "$path|$($line.Key)"
                $Into.Lines[$key] = $Into.Lines[$key] -or $line.Value -gt 0
            }
            foreach ($branch in $method.Value.Branches) {
                $key = "$($method.Key)|$($branch.Line)|$($branch.Offset)|$($branch.EndOffset)|$($branch.Path)|$($branch.Ordinal)"
                $Into.Branches[$key] = $Into.Branches[$key] -or $branch.Hits -gt 0
            }
        }
    }
}

function Get-Rate([hashtable]$Hits) {
    if ($Hits.Count -eq 0) { return 100 }
    100 * @($Hits.Values | Where-Object { $_ }).Count / $Hits.Count
}

# Each project the tests measure, by its name, with the tests that measure it and its floor: Thermi.Tests' as its report
# counted them, the app's as each OS's tests ran it, the page's as its unit and page tests ran it. Lines and branches are
# null where the run measured nothing of it.
function Get-CoverageRows($Run, $Floors = $coverageFloors) {
    foreach ($tests in $coverageMeasured.Keys) {
        $section = $Floors[$tests] ?? @{}
        foreach ($assembly in $coverageMeasured[$tests].GetEnumerator()) {
            $row = [pscustomobject]@{ Project = $assembly.Value; Tests = $tests; Lines = $null; Branches = $null; Floor = $section[$assembly.Value] }
            if ($tests -eq 'Thermi.Tests') {
                $row.Lines = $Run.Coverage.($assembly.Value).lines
                $row.Branches = $Run.Coverage.($assembly.Value).branches
            }
            elseif ($Run.App -and $Run.App[$tests] -and $Run.App[$tests][$assembly.Key]) {
                $row.Lines = Get-Rate $Run.App[$tests][$assembly.Key].Lines
                $row.Branches = Get-Rate $Run.App[$tests][$assembly.Key].Branches
            }
            $row
        }
    }
    [pscustomobject]@{
        Project = 'Thermi.Settings.Web'; Tests = 'Settings page'; Lines = $Run.Web.lines; Branches = $Run.Web.branches
        Floor = ($Floors['Settings page'] ?? @{})['Thermi.Settings.Web']
    }
}

# The share of every line the tests measure that they ran, each line once: Thermi.Tests' projects as its report counted
# them, the app's as every OS's tests ran it, the same line on two OSes or in two jobs once, and the page's. Null unless
# the results came from a run of every test, -Complete, and every part counted its lines, every OS's tests each module.
function Get-TotalCoverage($Run, [switch]$Complete) {
    $parts = @($coverageMeasured['Thermi.Tests'].Values | ForEach-Object { $Run.Coverage.$_ }) + @($Run.Web)
    if (-not $Complete -or @($parts | Where-Object { -not $_.linesTotal }).Count) { return }
    $apps = foreach ($tests in @($coverageMeasured.Keys) -ne 'Thermi.Tests') {
        foreach ($module in $coverageMeasured[$tests].Keys) { $Run.App ? $Run.App[$tests]?[$module] : $null }
    }
    if (@($apps | Where-Object { $null -eq $_ }).Count) { return }
    $lines = @{}
    foreach ($line in $apps.ForEach({ $_.Lines.GetEnumerator() })) { $lines[$line.Key] = $lines[$line.Key] -or $line.Value }
    $covered = @($lines.Values | Where-Object { $_ }).Count + ($parts | Measure-Object linesCovered -Sum).Sum
    100 * $covered / ($lines.Count + ($parts | Measure-Object linesTotal -Sum).Sum)
}

# What fails the coverage gate: a project measured under its floor, lines and branches, or lines alone where the branches
# are not counted; a project with no floor; one that a run of every test measured nothing of, when -Complete; and a floor
# lower than the base's, whose commit there must be. A project no test measures any more takes its floor with it.
function Get-FloorFaults($Run, $Floors, $Base, [switch]$Complete) {
    $rows = @(Get-CoverageRows $Run $Floors)
    foreach ($row in $rows) {
        $by = "$($row.Project), as $($row.Tests) measures it,"
        $least = @($row.Lines, $row.Branches) -ne $null | Measure-Object -Minimum
        if ($null -eq $row.Floor) { "$by has no floor in tests/coverage-floors.json: set it to what it measures now." }
        elseif ($null -eq $row.Lines) { if ($Complete) { "$by measured nothing, though every test ran: see its job's log." } }
        elseif ($least.Minimum -lt $row.Floor) {
            '{0} runs {1:n1} % of its lines and {2} of its branches, under its floor of {3} %: add behavior tests for the new code.' -f
                $by, $row.Lines, $(if ($null -eq $row.Branches) { 'an uncounted share' } else { '{0:n1} %' -f $row.Branches }), $row.Floor
        }
    }
    if ($null -eq $Base) { return 'No commit before this one to hold its floors to: fetch it (fetch-depth: 2).' }
    foreach ($row in $rows) {
        $before = ($Base[$row.Tests] ?? @{})[$row.Project]
        if ($null -ne $before -and ($null -eq $row.Floor -or $row.Floor -lt $before)) {
            $after = if ($null -eq $row.Floor) { 'none' } else { "$($row.Floor) %" }
            "The floor of $($row.Project), as $($row.Tests) measures it, went from $before % to ${after}: a floor only goes up."
        }
    }
}
