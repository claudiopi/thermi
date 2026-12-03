#Requires -Version 7
<#
.SYNOPSIS
    What a CI run must check, which its first job asks: on a pull request, the jobs its change can affect; on a push to
    main, nothing when the pull request it merged was checked green on the same tree; everything else runs everything.
    Writes the scope, the jobs that run and the run whose results stand for this one to $GITHUB_OUTPUT, and the scope to
    TestResults/plan/scope.txt for a later push to main to read. -Changed, a file of the changed paths, one a line, writes
    a pull request's plan as JSON to -Out, and asks GitHub nothing.
#>
param(
    [string]$Changed,
    [string]$Out
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'check-scope.ps1')

# Every job of ci.yml the plan can skip; pr-title runs on pull requests alone, as it checks their title.
$everyJob = @('core', 'windows', 'windows-alone', 'linux-core', 'linux', 'macos-core', 'macos', 'macos-app', 'web', 'web-linux', 'msi', 'security', 'stats')
# Docs are read by the repo rules alone, which Core's job runs, as it runs the test count, which reads each spec's
# budget; the page's job counts its half too.
$docsJobs = @('core', 'web', 'security', 'stats')
# The page runs in every OS's settings window: each OS's tests run, on Linux and macOS but those marked to show no page
# (scripts/check.ps1 -PageTests). Thermi.Tests alone on Linux and macOS, the installers and the .dmg build nothing the page
# changes but what Core's job builds too.
$pageJobs = @('core', 'windows', 'windows-alone', 'linux', 'macos', 'web', 'web-linux', 'security', 'stats')

# What a pull request's file needs: docs, the page, or everything. Markdown outside src/ is read by the repo rules alone,
# but the notices, which their own check reads; a project's README may be packed, as the SDK's is.
function Get-FileScope([string]$File) {
    if ($File -like '*.md' -and $File -notlike 'src/*' -and -not (Test-Like $File $notices)) { return 'docs' }
    if ($File.StartsWith($page, [StringComparison]::Ordinal)) { return 'page' }
    'all'
}

function Get-PullRequestScope([string[]]$Files) {
    $scopes = @($Files | ForEach-Object { Get-FileScope $_ } | Select-Object -Unique)
    if ($scopes -contains 'all' -or -not $Files) { 'all' }
    elseif ($scopes -contains 'page') { 'page' }
    else { 'docs' }
}

function Get-Jobs([string]$Scope, [bool]$PullRequest) {
    $jobs = switch ($Scope) {
        'docs' { $docsJobs }
        'page' { $pageJobs }
        # The run that checked the same tree stands for this one; the dashboard shows its results.
        'none' { @('stats') }
        default { $everyJob }
    }
    @($jobs) + @(if ($PullRequest) { 'pr-title' })
}

# The green pull request run that checked the tree this push to main holds: the pull request it merged, whose head has
# the same tree, as a squash of a branch up to date with main does. Its run checked GitHub's merge of that head into
# main, the same tree when the head held all of main, as it did when the squash changed nothing. $null when GitHub
# cannot tell, and then everything runs.
function Get-CheckedRun([string]$Sha) {
    $repo = $env:GITHUB_REPOSITORY
    $merged = gh api "repos/$repo/commits/$Sha/pulls" | ConvertFrom-Json | Where-Object merge_commit_sha -eq $Sha | Select-Object -First 1
    if ($LASTEXITCODE -ne 0 -or -not $merged) { return }
    $headTree = gh api "repos/$repo/git/commits/$($merged.head.sha)" --jq .tree.sha
    $tree = git rev-parse "$Sha^{tree}"
    if ($LASTEXITCODE -ne 0 -or $headTree -ne $tree) {
        Write-Host "#$($merged.number)'s head holds tree $headTree, main $($tree): everything runs."
        return
    }
    $run = gh api "repos/$repo/actions/workflows/ci.yml/runs?head_sha=$($merged.head.sha)&event=pull_request&status=success&per_page=1" `
        --jq '.workflow_runs[0] | {id, html_url}' | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or -not $run) {
        Write-Host "#$($merged.number) has no green run on its head: everything runs."
        return
    }
    # Its plan's scope, which tells whether its dashboard measured everything, for the stats branch.
    $into = Join-Path ([IO.Path]::GetTempPath()) "plan-$($run.id)"
    gh run download $run.id -R $repo -n ci-plan -D $into 2>$null
    $scope = if ($LASTEXITCODE -eq 0) { (Get-Content (Join-Path $into 'scope.txt') -Raw).Trim() }
    Write-Host "#$($merged.number)'s head holds main's tree, checked green by $($run.html_url) ($scope): nothing runs again."
    @{ Id = $run.id; Scope = $scope }
}

if ($Changed) {
    $files = @(Get-Content $Changed | Where-Object { $_ })
    $scope = Get-PullRequestScope $files
    @{ scope = $scope; jobs = @(Get-Jobs $scope $true) } | ConvertTo-Json -Compress | Set-Content $Out
    exit 0
}

$pullRequest = $env:GITHUB_EVENT_NAME -eq 'pull_request'
$source = $null
$scope = 'all'
if ($env:ROUND) { Write-Host 'A Stress round: everything runs.' }
elseif ($pullRequest) {
    # GitHub's merge of the pull request into its base: what it changes is what main would.
    $files = @(git diff --name-only --no-renames HEAD^1 HEAD)
    if ($LASTEXITCODE -ne 0) { throw 'git cannot tell what the pull request changes.' }
    $scope = Get-PullRequestScope $files
    Write-Host "$($files.Count) files changed: $scope."
    $files | ForEach-Object { Write-Host "  $_ ($(Get-FileScope $_))" }
}
elseif ($env:GITHUB_EVENT_NAME -eq 'push' -and $env:GITHUB_REF -eq 'refs/heads/main') {
    $source = Get-CheckedRun $env:GITHUB_SHA
    if ($source) { $scope = 'none' }
}

$jobs = Get-Jobs $scope $pullRequest
# A push to main adds its run to the stats branch when its own jobs, or the run that stands for it, measured everything.
$publish = $env:GITHUB_EVENT_NAME -eq 'push' -and ($scope -eq 'all' -or $source.Scope -eq 'all')
$plan = Join-Path $root 'TestResults' 'plan'
New-Item -ItemType Directory -Force $plan | Out-Null
Set-Content (Join-Path $plan 'scope.txt') $scope -NoNewline
@(
    "scope=$scope"
    "jobs=$(ConvertTo-Json -Compress @($jobs))"
    "source=$($source.Id)"
    "publish=$("$publish".ToLowerInvariant())"
) | Add-Content $env:GITHUB_OUTPUT
