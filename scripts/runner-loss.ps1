#Requires -Version 7
<#
.SYNOPSIS
    Reruns a CI run's first attempt once when it failed only because GitHub found no runner for some of its jobs, as its
    Apple silicon runners are few: every job that failed ran no step and carries GitHub's "not acquired by Runner"
    annotation. A job that ran a step, a test's failure among them, leaves the run red, and a pull request's run a newer
    push stands for is left alone. -Explain writes to a later attempt's summary which jobs its first lost, rerunning
    nothing.
.PARAMETER Run
    The run's id.
.PARAMETER Recorded
    A run as the script reads it, for the tests: its id, attempt and event, the ids of its branch's last runs, itself among
    them, and its first attempt's jobs and each failed job's annotations as the GitHub API answered them. Nothing is asked of
    GitHub, and nothing rerun: the summary says what would be.
#>
param(
    [string]$Run,
    [string]$Recorded,
    [switch]$Explain
)

$ErrorActionPreference = 'Stop'

# The jobs that wait for every other and fail when one did, which a rerun of the failed jobs runs again.
$derived = 'CI gate', '📊 Stats dashboard'
. (Join-Path $PSScriptRoot 'no-runner.ps1')

function Invoke-Gh {
    $said = gh @args
    if ($LASTEXITCODE -ne 0) { throw "gh $($args[0..1] -join ' ') failed." }
    $said | ConvertFrom-Json -AsHashtable
}

# The run's attempt and event, the last CI runs of a pull request's branch, its first attempt's jobs, and the annotations
# of each that failed, as the API answers them.
function Read-Run([string]$Repo, [string]$Id) {
    $run = Invoke-Gh api "repos/$Repo/actions/runs/$Id"
    $runs = @(if ($run.event -eq 'pull_request' -and $run.head_branch) {
        $branch = [uri]::EscapeDataString($run.head_branch)
        (Invoke-Gh api "repos/$Repo/actions/workflows/$($run.workflow_id)/runs?branch=$branch&event=pull_request&per_page=10").workflow_runs
    })
    $jobs = @((Invoke-Gh api "repos/$Repo/actions/runs/$Id/attempts/1/jobs?per_page=100").jobs)
    $annotations = @{}
    foreach ($job in $jobs | Where-Object { $_.conclusion -notin 'success', 'skipped' }) {
        $annotations["$($job.id)"] = @(Invoke-Gh api "repos/$Repo/check-runs/$($job.id)/annotations")
    }
    @{
        id = $run.id; run_attempt = $run.run_attempt; event = $run.event; runs = @($runs.id) + $run.id
        jobs = $jobs; annotations = $annotations
    }
}

# The names of the jobs the first attempt lost for want of a runner, or none when any other job failed: one that ran a
# step, or ended with no step for another reason, as a run a newer push cancelled.
function Get-LostJobs($Run) {
    $failed = @($Run.jobs | Where-Object { $_.conclusion -notin 'success', 'skipped' -and $_.name -notin $derived })
    $lostJobs = @($failed | Where-Object {
            Test-NoRunner $_ $Run.annotations["$($_.id)"] })
    if ($lostJobs.Count -and $lostJobs.Count -eq $failed.Count) { @($lostJobs | ForEach-Object name) }
}

$read = if ($Recorded) { Get-Content $Recorded -Raw | ConvertFrom-Json -AsHashtable } else { Read-Run $env:GITHUB_REPOSITORY $Run }
$jobs = @(Get-LostJobs $read)
$names = ($jobs | ForEach-Object { "``$_``" }) -join ', '
$summary = $env:GITHUB_STEP_SUMMARY
if ($Explain) {
    if ($jobs -and $summary) {
        "🔁 This is attempt $($read.run_attempt): the first found no GitHub runner for $names, which it ran again." |
            Add-Content $summary -Encoding utf8
    }
    exit 0
}
# A pull request's runs share one concurrency group, so its older run's rerun would cancel the newer, which checks its head.
# The newest is the highest id: GitHub lists two runs of one second, as a push and an edit of the pull request start, in any order.
$superseded = $read.event -eq 'pull_request' -and ($read.runs | Measure-Object -Maximum).Maximum -gt $read.id
if (-not $jobs -or $read.run_attempt -ne 1 -or $superseded) {
    Write-Host 'Nothing to rerun: a job failed that had a runner, none was lost, the run was rerun already, or a newer one stands.'
    exit 0
}
if ($summary) {
    "🔁 Run $Run found no GitHub runner for $names, and only that failed it: its failed jobs run again, once." |
        Add-Content $summary -Encoding utf8
}
if ($Recorded) { exit 0 }
gh run rerun $Run --failed -R $env:GITHUB_REPOSITORY
if ($LASTEXITCODE -ne 0) { throw "gh run rerun $Run failed." }
