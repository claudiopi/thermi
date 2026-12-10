#Requires -Version 7
<#
.SYNOPSIS
The commit thermi last published, for the daily beta of .github/workflows/release.yml, which skips main's head when it is
that commit or a run published that UTC day already (scripts/release-plan.ps1): written as sha=<commit> and
on=<yyyy-MM-dd>, the UTC day its publish ended, to GITHUB_OUTPUT, or nothing when none published.

.DESCRIPTION
The newest run of release.yml or of preview.yml, which calls it for a tag, whose publish or linux job passed in any of its
attempts, a beta's by day or by hand or a release's, whatever else of it failed. It asks GitHub with the run's token, in
GITHUB_REPOSITORY.
#>
$ErrorActionPreference = 'Stop'

# The head of the newest of $Runs, as GitHub lists a workflow's runs, whose jobs, as $JobsOf gives them for a run's id,
# hold a publish or a linux job that passed, its own or a called workflow's, named "<caller> / <job>", and the UTC day
# that job ended: a run waits for approval, or behind another, past the day it was created on.
function Find-Published([object[]]$Runs, [scriptblock]$JobsOf) {
    foreach ($run in $Runs | Sort-Object { [DateTimeOffset]$_.created_at } -Descending) {
        $passed = @(& $JobsOf $run.id) | Where-Object { $_.name -match '(^|/ )(publish|linux)$' -and $_.conclusion -eq 'success' }
        if ($passed) {
            $ended = $passed | ForEach-Object { [DateTimeOffset]$_.completed_at } | Sort-Object | Select-Object -Last 1
            return [pscustomobject]@{ Sha = $run.head_sha; On = $ended.UtcDateTime.ToString('yyyy-MM-dd') }
        }
    }
}

if ($MyInvocation.InvocationName -eq '.') { return }

function Invoke-GitHub([string]$Path) {
    $answer = gh api $Path
    if ($LASTEXITCODE -ne 0) { throw "GitHub did not answer $Path." }
    $answer | ConvertFrom-Json
}

$runs = foreach ($workflow in 'release.yml', 'preview.yml') {
    (Invoke-GitHub "repos/$env:GITHUB_REPOSITORY/actions/workflows/$workflow/runs?status=completed&per_page=100").workflow_runs
}
$found = Find-Published @($runs) { param($id) (Invoke-GitHub "repos/$env:GITHUB_REPOSITORY/actions/runs/$id/jobs?filter=all&per_page=100").jobs }
if ($found) { "sha=$($found.Sha)", "on=$($found.On)" >> $env:GITHUB_OUTPUT }
