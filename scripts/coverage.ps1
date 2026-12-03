# Dot-sourced by the check and the stats: what each test project measures, and the app's coverage from the Windows,
# Linux and macOS tests' reports, which each test process writes of its own; a line or branch that any of them ran counts once.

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
    'Thermi.MacOS.Tests' = [ordered]@{ 'thermi-cli' = 'Thermi.MacOS.Cli'; 'thermi-sensors' = 'Thermi.Sensors.MacOS' }
}

# The code no test process measures, and why, so the dashboard's coverage lists every project its code table does.
$coverageUnmeasured = [ordered]@{
    'scripts' = 'not measured: each runs as a program of its own, in the check, the CI and some tests'
    'Thermi.Gnome' = 'not measured: it runs inside GNOME Shell, a process of its own in the Linux tests'
    'Thermi.MacOS' = 'not measured: the app the macOS tests start, as a program of its own, and the tests'' process loads none of its AppKit'
    'Thermi.Settings.Types' = 'not measured: it runs in the build; the page type-checks what it writes, and ContractTests read its schemas'
}

# The reports a run that ran every test leaves of the app, by the start of their names: the Windows tests' three jobs'
# and each other OS's.
$coverageParts = 'Thermi.Windows.Tests.rest.', 'Thermi.Windows.Tests.alone.', 'Thermi.Windows.Tests.load.', 'Thermi.Linux.Tests.', 'Thermi.MacOS.Tests.'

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
        foreach ($assembly in $coverageMeasured[$tests].GetEnumerator()) {
            $row = [pscustomobject]@{
                Project = $assembly.Value; Tests = $tests; Lines = $null; Branches = $null; Floor = $Floors[$tests][$assembly.Value]
            }
            if ($tests -eq 'Thermi.Tests') {
                $row.Lines = $Run.Coverage.($assembly.Value).lines
                $row.Branches = $Run.Coverage.($assembly.Value).branches
            }
            elseif ($Run.App[$tests] -and $Run.App[$tests][$assembly.Key]) {
                $row.Lines = Get-Rate $Run.App[$tests][$assembly.Key].Lines
                $row.Branches = Get-Rate $Run.App[$tests][$assembly.Key].Branches
            }
            $row
        }
    }
    [pscustomobject]@{
        Project = 'Thermi.Settings.Web'; Tests = 'Settings page'; Lines = $Run.Web.lines; Branches = $Run.Web.branches
        Floor = $Floors['Settings page']['Thermi.Settings.Web']
    }
}

# The share of every line the tests measure that they ran, each line once: Thermi.Tests' projects as its report counted
# them, the app's as every OS's tests ran it, the same line on two OSes once, and the page's. Null unless every part and
# every job's report of the app is there.
function Get-TotalCoverage($Run) {
    $parts = @($coverageMeasured['Thermi.Tests'].Values | ForEach-Object { $Run.Coverage.$_ }) + @($Run.Web)
    $apps = @($coverageMeasured.Keys) -ne 'Thermi.Tests'
    $reports = @($coverageParts | Where-Object { $part = $_; $Run.AppReports | Where-Object { $_.StartsWith($part) } })
    if (@($parts | Where-Object { -not $_.linesTotal }).Count -or $reports.Count -lt $coverageParts.Count) { return }
    $lines = @{}
    foreach ($tests in $apps) {
        foreach ($module in $coverageMeasured[$tests].Keys) {
            foreach ($line in $Run.App[$tests][$module].Lines.GetEnumerator()) { $lines[$line.Key] = $lines[$line.Key] -or $line.Value }
        }
    }
    $covered = @($lines.Values | Where-Object { $_ }).Count + ($parts | Measure-Object linesCovered -Sum).Sum
    100 * $covered / ($lines.Count + ($parts | Measure-Object linesTotal -Sum).Sum)
}

# What fails the CI's coverage gate: a project measured under its floor, lines and branches, or lines alone where the
# branches are not counted; a project with no floor; one that a run of every test measured nothing of, when -Complete;
# and a floor lower than the base's, whose commit there must be.
function Get-FloorFaults($Run, $Floors, $Base, [switch]$Complete) {
    foreach ($row in Get-CoverageRows $Run $Floors) {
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
    foreach ($tests in @($Base.Keys)) {
        foreach ($project in @($Base[$tests].Keys)) {
            $floor = $Floors[$tests][$project]
            if ($null -eq $floor -or $floor -lt $Base[$tests][$project]) {
                $after = if ($null -eq $floor) { 'none' } else { "$floor %" }
                "The floor of $project, as $tests measures it, went from $($Base[$tests][$project]) % to ${after}: a floor only goes up."
            }
        }
    }
}
