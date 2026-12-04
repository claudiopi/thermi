#Requires -Version 7
<#
.SYNOPSIS
    The Stress workflow's report (.github/workflows/stress.yml): every test that failed in any of its rounds, read from the
    logs of the jobs that failed, with the rounds and jobs it failed in and its first message, in the run's summary. With
    -Issues, as each night, each such test also opens an issue labeled flaky, or comments on the one still open.
    A failed job that names no test is listed under its own name and the step that failed: a flaky step is a flaky test of
    the CI. A test that failed in every round is broken rather than flaky, and its issue says so.
.EXAMPLE
    pwsh scripts/stress.ps1 -Run 46963885851
.EXAMPLE
    pwsh scripts/stress.ps1 -Logs <folder> -Rounds 3 -Out <file>
    Judges saved logs instead of a run's, each named "<round> <job>.log", and writes what it found as JSON: what its test
    replays, with a gh of its own for -Issues.
#>
param(
    [long]$Run,
    [switch]$Issues,
    [string]$Repo = $env:GITHUB_REPOSITORY,
    [string]$Logs,
    [int]$Rounds,
    [string]$Out
)

$ErrorActionPreference = 'Stop'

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
        @([pscustomobject]@{ Test = "$Job (its log could not be read)"; Message = ''; Unread = $true })
    }
    else { @(Get-Failure $Log) }
    if (-not $found) {
        $step = $Log | Where-Object { $_ -match '(^|Z )FAIL \S' } | Select-Object -First 1
        $found = @([pscustomobject]@{ Test = "$Job (no test named)"; Message = ("$step" -replace '^.*?FAIL ', 'FAIL ').Trim() })
    }
    $found | Sort-Object Test -Unique | ForEach-Object {
        [pscustomobject]@{ Test = $_.Test; Message = $_.Message; Round = $Round; Job = $Job; Unread = [bool]$_.Unread }
    }
}

# One entry a test, however many jobs of a round it failed in, as Core's tests run on Windows and on Linux.
function Get-Flaky([object[]]$Failures, [int]$Rounds) {
    @($Failures | Group-Object Test | ForEach-Object {
            $failed = @($_.Group.Round | Sort-Object -Unique)
            [pscustomobject]@{
                Test = $_.Name
                Jobs = @($_.Group.Job | Sort-Object -Unique)
                Rounds = $failed
                Every = $failed.Count -ge $Rounds
                Unread = [bool]$_.Group[0].Unread
                Message = "$($_.Group.Message | Where-Object { $_ } | Select-Object -First 1)"
            }
        } | Sort-Object { $_.Rounds.Count } -Descending)
}

# A log's words in markdown, unable to close their code or mention anyone: they come from programs outside the repo.
function Format-Said([string]$Said) { ($Said -replace '`', "'" -replace '@', "@`u{200B}").Trim() }

function Format-Cell([string]$Said) { (Format-Said $Said) -replace '\|', '\|' }

# The run's summary: a row a test, in the job's summary on GitHub.
function Write-Report([object[]]$Flaky, [int]$Rounds) {
    $lines = @("### 🎲 $($Flaky.Count) failed in $Rounds rounds of every test job", '')
    if ($Flaky) {
        $lines += '| Test | Jobs | Rounds failed | First message |', '| --- | --- | --- | --- |'
        $lines += $Flaky | ForEach-Object {
            $message = if ($_.Message) { "``$(Format-Cell $_.Message)``" }
            "| ``$(Format-Cell $_.Test)`` | $($_.Jobs -join '; ') | $($_.Rounds.Count) of ${Rounds}: $($_.Rounds -join ', ') | $message |"
        }
    }
    $lines | ForEach-Object { Write-Host $_ }
    if ($env:GITHUB_STEP_SUMMARY) { $lines + '' | Add-Content $env:GITHUB_STEP_SUMMARY -Encoding utf8 }
}

if ($Logs) {
    if ($Issues -and -not $Repo) { throw 'Saved logs open issues only in the repository -Repo names.' }
    $failures = Get-ChildItem $Logs -Filter *.log | ForEach-Object {
        $round, $job = $_.BaseName -split ' ', 2
        Get-JobFailure ([int]$round) $job @(Get-Content $_.FullName)
    }
}
else {
    if (-not $Repo) { $Repo = Invoke-Gh repo view --json nameWithOwner --jq .nameWithOwner }
    $auth = @{ Authorization = "Bearer $(if ($env:GH_TOKEN) { $env:GH_TOKEN } else { Invoke-Gh auth token })" }
    $pages = Invoke-Gh api "repos/$Repo/actions/runs/$Run/jobs?per_page=100&filter=latest" --paginate --slurp | ConvertFrom-Json
    $jobs = @($pages | ForEach-Object { $_.jobs } | Where-Object name -match '^Round (\d+) / ')
    if (-not $jobs) { throw "Run $Run has no round's job: is it a Stress run?" }
    $Rounds = @($jobs | ForEach-Object { [int]($_.name -replace '^Round (\d+) / .*', '$1') } | Sort-Object -Unique).Count
    $failures = foreach ($job in $jobs | Where-Object conclusion -in 'failure', 'timed_out', 'cancelled') {
        # GitHub answers with a redirect to its storage, which refuses the token gh sends on along; PowerShell drops it there.
        $log = try {
            (Invoke-WebRequest "https://api.github.com/repos/$Repo/actions/jobs/$($job.id)/logs" -Headers $auth).Content -split "`n"
        }
        catch {
            Write-Warning "The log of job $($job.id) could not be read: $($_.Exception.Response.StatusCode ?? $_.Exception.Message)"
            $null
        }
        Get-JobFailure ([int]($job.name -replace '^Round (\d+) / .*', '$1')) ($job.name -replace '^Round \d+ / ', '') $log
    }
}
$flaky = Get-Flaky @($failures) $Rounds
Write-Report $flaky $Rounds
if ($Out) { ConvertTo-Json @($flaky) -Depth 3 | Set-Content $Out -Encoding utf8 }
$url = "https://github.com/$Repo/actions/runs/$Run"

if ($Issues -and ($flaky | Where-Object { -not $_.Unread })) {
    Invoke-Gh label create flaky -R $Repo --color B60205 --description 'Failed in a round of the nightly Stress run' --force | Out-Null
    $open = Invoke-Gh issue list -R $Repo --label flaky --state open --limit 500 --json 'number,title' | ConvertFrom-Json
    $broken = 'It failed in every round: main is broken, not flaky. Fix it first.'
    foreach ($test in $flaky | Where-Object { -not $_.Unread }) {
        $named = if ($test.Test.Length -gt 230) { $test.Test.Substring(0, 230) } else { $test.Test }
        $title = "$(if ($test.Every) { 'Broken' } else { 'Flaky' }): $named"
        $body = @(
            "Failed in $($test.Rounds.Count) of $Rounds rounds ($($test.Rounds -join ', ')) of [the Stress run]($url), in $($test.Jobs -join '; ')."
            ''
            '```'
            $(if ($test.Message) { Format-Said $test.Message } else { 'See the round''s log.' })
            '```'
        ) -join "`n"
        # By the test alone: one that turns from flaky to broken, or back, keeps its issue.
        $issue = $open | Where-Object { ($_.title -replace '^(Flaky|Broken): ', '') -eq $named } | Select-Object -First 1
        if ($issue) {
            if ($issue.title -ne $title) {
                Invoke-Gh issue edit $issue.number -R $Repo --title $title | Out-Null
                if ($test.Every) { $body += "`n`n$broken" }
            }
            Invoke-Gh issue comment $issue.number -R $Repo --body $body | Out-Null
            continue
        }
        $body += "`n`n" + $(if ($test.Every) {
                $broken
            }
            else {
                'Fix it at its cause, red first: force the race in the test until it fails every time, then fix it. ' +
                'No retries, sleeps, longer timeouts alone or skips (AGENTS.md, "No flaky test").'
            })
        Invoke-Gh issue create -R $Repo --label flaky --title $title --body $body | Out-Null
    }
}
if ($flaky) { exit 1 }
