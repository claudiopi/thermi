#Requires -Version 7
<#
.SYNOPSIS
    The Stress workflow's report (.github/workflows/stress.yml): every test that failed in any of its rounds, read from the
    logs of the jobs that failed, with the rounds and jobs it failed in and its first message, in the run's summary.
    A failed job that names no test is listed under its own name and the step that failed: a flaky step is a flaky test of
    the CI. A test that failed in every round its job ran in is broken rather than flaky, and its row says so.
    A round whose job GitHub found no runner for says nothing of its tests: the summary counts it apart, and it fails the
    report only when the job found none in any round.
.EXAMPLE
    pwsh scripts/stress.ps1 -Run 46963885851
.EXAMPLE
    pwsh scripts/stress.ps1 -Logs <folder> -Out <file>
    Judges a saved run: jobs.json, its jobs as GitHub answers for them with each one's annotations, and the logs of those
    that failed, each named "<id>.log". Writes what it found as JSON: what its test replays.
#>
param(
    [long]$Run,
    [string]$Repo = $env:GITHUB_REPOSITORY,
    [string]$Logs,
    [string]$Out
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'no-runner.ps1')

function Invoke-Gh {
    $output = gh @args
    if ($LASTEXITCODE -ne 0) { throw "gh $($args -join ' ') failed." }
    $output
}

# Each failed test of a job's log, as its name and first message: .NET's test platform, Playwright's list and Vitest.
# The line and column Playwright adds move with every edit above a test, so they are left out of its name.
function Get-Failure([string[]]$Log) {
    $lines = @($Log | ForEach-Object { ($_ -replace '^\d{4}-\d\d-\d\dT[\d:.]+Z ', '' -replace '\x1b\[[0-9;]*m', '').TrimEnd() })
    $playwright = $false
    for ($at = 0; $at -lt $lines.Count; $at++) {
        $line = $lines[$at]
        if ($line -match '^\s*failed (?<test>\S.*?) \((?:\d[\d.]*\s?[a-z]+\s?)+\)$') {
            $test = $Matches.test
            # A Python peer's traceback says what broke on its last line, an assertion on its first.
            $said = [Collections.Generic.List[string]]::new()
            for ($next = $at + 1; $next -lt $lines.Count -and $lines[$next] -match '^\s{3,}\S'; $next++) { $said.Add($lines[$next].Trim()) }
            $message = if (-not $said.Count) { '' } elseif ($said[0] -like 'Traceback*') { $said[$said.Count - 1] } else { $said[0] }
            [pscustomobject]@{ Test = $test; Message = "$message" }
        }
        elseif ($line -match '^\s+\d+ failed$') { $playwright = $true }
        elseif ($playwright -and $line -match '^\s+\[(?<engine>[\w-]+)\] › (?<file>[^:]+):\d+:\d+ › (?<title>.+?)\s*─*$') {
            [pscustomobject]@{ Test = "[$($Matches.engine)] $($Matches.file) › $($Matches.title)"; Message = '' }
        }
        elseif ($playwright -and $line -notmatch '^\s+\[') { $playwright = $false }
        if ($line -match '^\s*FAIL\s+(?<test>\S+ > .+?)(?: \d+ms)?$') { [pscustomobject]@{ Test = $Matches.test; Message = '' } }
    }
}

# What a failed job's log names: its tests, or else the job itself, with the step scripts/check.ps1 says failed.
function Get-JobFailure([int]$Round, [string]$Job, [string[]]$Log) {
    $found = if ($null -eq $Log) {
        @([pscustomobject]@{ Test = "$Job (its log could not be read)"; Message = '' })
    }
    else { @(Get-Failure $Log) }
    if (-not $found) {
        $step = $Log | Where-Object { $_ -match '(^|Z )FAIL \S' } | Select-Object -First 1
        $found = @([pscustomobject]@{ Test = "$Job (no test named)"; Message = ("$step" -replace '^.*?FAIL ', 'FAIL ').Trim() })
    }
    $found | Sort-Object Test -Unique | ForEach-Object {
        [pscustomobject]@{ Test = $_.Test; Message = $_.Message; Round = $Round; Job = $Job }
    }
}

# A run's jobs of every round, as the API answers for them, with what GitHub said of each that failed.
function Read-Jobs {
    $pages = Invoke-Gh api "repos/$Repo/actions/runs/$Run/jobs?per_page=100&filter=latest" --paginate --slurp | ConvertFrom-Json
    foreach ($job in $pages | ForEach-Object { $_.jobs } | Where-Object name -match $inRound) {
        $said = @(if ($job.conclusion -in $failing) {
                # Without them the job counts as one that ran, a failure: the report names what it can.
                try { Invoke-Gh api "repos/$Repo/check-runs/$($job.id)/annotations" | ConvertFrom-Json }
                catch { Write-Warning "What GitHub said of job $($job.id) could not be read: $_" }
            })
        $job | Add-Member annotations $said -PassThru
    }
}

# A job's log, or nothing where it cannot be read.
function Read-Log([long]$Id) {
    if ($Logs) { return Get-Content (Join-Path $Logs "$Id.log") -ErrorAction SilentlyContinue }
    try {
        # GitHub answers with a redirect to its storage, which refuses the token gh sends on along; PowerShell drops it there.
        (Invoke-WebRequest "https://api.github.com/repos/$Repo/actions/jobs/$Id/logs" -Headers $auth).Content -split "`n"
    }
    catch { Write-Warning "The log of job $Id could not be read: $($_.Exception.Response.StatusCode ?? $_.Exception.Message)" }
}

# One entry a test, however many jobs of a round it failed in, as Core's tests run on Windows and on Linux, against the
# rounds that ran any of those jobs.
function Get-Flaky([object[]]$Failures, [object[]]$Ran) {
    @($Failures | Group-Object Test | ForEach-Object {
            $failed = @($_.Group.Round | Sort-Object -Unique)
            $jobs = @($_.Group.Job | Sort-Object -Unique)
            $of = @($Ran | Where-Object Job -in $jobs | ForEach-Object Round | Sort-Object -Unique).Count
            [pscustomobject]@{
                Test = $_.Name
                Jobs = $jobs
                Rounds = $failed
                Of = $of
                Every = $failed.Count -ge $of
                Message = "$($_.Group.Message | Where-Object { $_ } | Select-Object -First 1)"
            }
        } | Sort-Object { $_.Rounds.Count } -Descending)
}

# A log's words in markdown, unable to close their code or mention anyone: they come from programs outside the repo.
function Format-Cell([string]$Said) { ($Said -replace '`', "'" -replace '@', "@`u{200B}").Trim() -replace '\|', '\|' }

# The run's summary, in the job's on GitHub: a line a job some rounds found no runner for, and a row a test.
function Write-Report([object[]]$Flaky, [object[]]$Lost, [int]$Rounds) {
    $lines = @("### 🎲 $($Flaky.Count) failed in $Rounds rounds of every test job", '')
    foreach ($job in $Lost | Group-Object Job) {
        $missed = @($job.Group.Round | Sort-Object)
        $lines += "$($job.Name) did not run in $($missed.Count) of them, as GitHub found no runner for it: $($missed -join ', ').", ''
    }
    if ($Flaky) {
        $lines += '| Test | Jobs | Rounds failed | First message |', '| --- | --- | --- | --- |'
        $lines += $Flaky | ForEach-Object {
            $message = if ($_.Message) { "``$(Format-Cell $_.Message)``" }
            $broken = if ($_.Every) { ', broken' }
            "| ``$(Format-Cell $_.Test)`` | $($_.Jobs -join '; ') | $($_.Rounds.Count) of $($_.Of): $($_.Rounds -join ', ')$broken | $message |"
        }
    }
    $lines | ForEach-Object { Write-Host $_ }
    if ($env:GITHUB_STEP_SUMMARY) { $lines + '' | Add-Content $env:GITHUB_STEP_SUMMARY -Encoding utf8 }
}

$inRound = '^Round (\d+) / '
$failing = 'failure', 'timed_out', 'cancelled'
if (-not $Logs) {
    if (-not $Repo) { $Repo = Invoke-Gh repo view --json nameWithOwner --jq .nameWithOwner }
    $auth = @{ Authorization = "Bearer $(if ($env:GH_TOKEN) { $env:GH_TOKEN } else { Invoke-Gh auth token })" }
}
$read = if ($Logs) { Get-Content (Join-Path $Logs 'jobs.json') -Raw | ConvertFrom-Json } else { Read-Jobs }
if (-not $read) { throw "Run $Run has no round's job: is it a Stress run?" }
$jobs = @($read | Where-Object conclusion -ne 'skipped' | ForEach-Object {
        [pscustomobject]@{
            Id = $_.id
            Round = [int]($_.name -replace "$inRound.*", '$1')
            Job = $_.name -replace $inRound, ''
            Failed = $_.conclusion -in $failing
            NoRunner = Test-NoRunner $_ $_.annotations
        }
    })
$met = @($jobs | Where-Object { -not $_.NoRunner } | ForEach-Object Job | Sort-Object -Unique)
$lost, $ran = $jobs.Where({ $_.NoRunner -and $_.Job -in $met }, 'Split')
$failures = foreach ($job in $ran | Where-Object Failed) {
    if ($job.NoRunner) { [pscustomobject]@{ Test = "$($job.Job) (no round found a runner)"; Message = ''; Round = $job.Round; Job = $job.Job } }
    else { Get-JobFailure $job.Round $job.Job (Read-Log $job.Id) }
}
$flaky = Get-Flaky @($failures) $ran
Write-Report $flaky $lost @($jobs.Round | Sort-Object -Unique).Count
if ($Out) { ConvertTo-Json @($flaky) -Depth 3 | Set-Content $Out -Encoding utf8 }
if ($flaky) { exit 1 }
