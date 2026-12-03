#Requires -Version 7
<#
.SYNOPSIS
    The Stress workflow's report (.github/workflows/stress.yml): every test that failed in any of its rounds, read from the
    logs of the jobs that failed, with the rounds it failed in and its first message, in the run's summary. With -Issues,
    as each night, each such test also opens an issue labeled flaky, or comments on the one still open.
    A failed job that names no test is listed too, under its own name: a flaky step is a flaky test of the CI.
.EXAMPLE
    pwsh scripts/stress.ps1 -Run 46963885851
#>
param(
    [Parameter(Mandatory)][long]$Run,
    [switch]$Issues,
    [string]$Repo = $env:GITHUB_REPOSITORY
)

$ErrorActionPreference = 'Stop'
if (-not $Repo) { $Repo = gh repo view --json nameWithOwner --jq .nameWithOwner }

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

$pages = Invoke-Gh api "repos/$Repo/actions/runs/$Run/jobs?per_page=100&filter=latest" --paginate --slurp | ConvertFrom-Json
$jobs = @($pages | ForEach-Object { $_.jobs } | Where-Object name -match '^Round (\d+) / ')
$rounds = @($jobs | ForEach-Object { [int]($_.name -replace '^Round (\d+) / .*', '$1') } | Sort-Object -Unique).Count
$failures = foreach ($job in $jobs | Where-Object conclusion -in 'failure', 'timed_out') {
    $round = [int]($job.name -replace '^Round (\d+) / .*', '$1')
    $name = $job.name -replace '^Round \d+ / ', ''
    $log = @(gh api "repos/$Repo/actions/jobs/$($job.id)/logs" 2>$null)
    $found = @(Get-Failure $log)
    if (-not $found) {
        $error1 = $log | Where-Object { $_ -match '##\[error\]' } | Select-Object -First 1
        $found = @([pscustomobject]@{ Test = "$name ($($job.conclusion), no test named)"; Message = ("$error1" -replace '^.*##\[error\]', '').Trim() })
    }
    $found | Sort-Object Test -Unique | ForEach-Object { $_ | Add-Member Round $round -PassThru | Add-Member Job $name -PassThru }
}

$flaky = @($failures | Group-Object Test | Sort-Object Count -Descending | ForEach-Object {
        [pscustomobject]@{
            Test = $_.Name; Job = $_.Group[0].Job; Count = $_.Count
            Rounds = ($_.Group.Round | Sort-Object -Unique) -join ', '
            Message = ($_.Group.Message | Where-Object { $_ } | Select-Object -First 1)
        }
    })

$url = "https://github.com/$Repo/actions/runs/$Run"
$lines = @(
    "### 🎲 $($flaky.Count) flaky in $rounds rounds of every test job"
    ''
)
if ($flaky) {
    $lines += '| Test | Job | Failed | Rounds | First message |', '| --- | --- | --: | --- | --- |'
    $lines += $flaky | ForEach-Object {
        $test, $message = ($_.Test -replace '\|', '\|'), ("$($_.Message)" -replace '\|', '\|')
        "| ``$test`` | $($_.Job) | $($_.Count) of $rounds | $($_.Rounds) | $message |"
    }
}
$lines | ForEach-Object { Write-Host $_ }
if ($env:GITHUB_STEP_SUMMARY) { $lines + '' | Add-Content $env:GITHUB_STEP_SUMMARY -Encoding utf8 }

if ($Issues -and $flaky) {
    Invoke-Gh label create flaky -R $Repo --color B60205 --description 'Failed in a round of the nightly Stress run' --force | Out-Null
    $open = Invoke-Gh issue list -R $Repo --label flaky --state open --limit 500 --json number,title | ConvertFrom-Json
    foreach ($test in $flaky) {
        $title = "Flaky: $($test.Test)"
        if ($title.Length -gt 240) { $title = $title.Substring(0, 240) }
        $body = @(
            "Failed in $($test.Count) of $rounds rounds ($($test.Rounds)) of [the Stress run]($url), in $($test.Job)."
            ''
            '```'
            $(if ($test.Message) { $test.Message } else { 'See the round''s log.' })
            '```'
        ) -join "`n"
        $issue = $open | Where-Object title -eq $title | Select-Object -First 1
        if ($issue) { Invoke-Gh issue comment $issue.number -R $Repo --body $body | Out-Null; continue }
        $body += "`n`nFix it at its cause, red first: force the race in the test until it fails every time, then fix it. " +
            'No retries, sleeps, longer timeouts alone or skips (AGENTS.md, "No flaky test").'
        Invoke-Gh issue create -R $Repo --label flaky --title $title --body $body | Out-Null
    }
}
if ($flaky) { exit 1 }
