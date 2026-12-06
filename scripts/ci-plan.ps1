#Requires -Version 7
<#
.SYNOPSIS
    What a CI run must check, which its first job asks: on a pull request, the jobs its change can affect; on a push to
    main, nothing when the pull request it merged was checked green on the same tree, all of it or on main's green run
    before; everything else runs everything.
    Writes the scope, the jobs that run and the run whose results stand for this one to $GITHUB_OUTPUT, and the scope, the
    tree checked and its base to TestResults/plan/plan.json, for a later push to main to read. -Changed, a file of the
    changed paths, one a line, writes a pull request's plan as JSON to -Out, and asks GitHub nothing.
#>
param(
    [string]$Changed,
    [string]$Out,
    # Where the plan's own record goes, which the job uploads.
    [string]$Plan
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'check-scope.ps1')

# Every job of ci.yml the plan can skip, read from the workflow: a pull request runs main's plan, and a job it adds must
# run with everything. pr-title runs on pull requests alone, as it checks their title, and the gate on every run.
$ci = Get-Content (Join-Path $root '.github' 'workflows' 'ci.yml') -Raw
$everyJob = @([regex]::Matches($ci.Substring($ci.IndexOf("`njobs:", [StringComparison]::Ordinal)), '(?m)^  ([\w-]+):[ \t]*(#.*)?\r?$') |
    ForEach-Object { $_.Groups[1].Value } | Where-Object { $_ -notin 'plan', 'pr-title', 'ci-gate' })
# Docs are read by the repo rules, which Thermi.Tests runs on Windows and on Linux, whose file system alone tells a cited
# path's case; and by the test count, which reads each spec's budget, each half in Core's, the page's and the admin's job.
$docsJobs = @('core', 'linux-core', 'web', 'admin', 'security', 'stats')
# The owner's dashboard ships to no user and no other project reads it: its own job checks it, and the repo rules, which
# read its files as every file, on Linux, whose file system alone tells a cited path's case.
$adminJobs = @('admin', 'linux-core', 'security', 'stats')
# The page runs in every OS's settings window, in the installers and the .dmg a person tries, and Thermi.Tests replays its
# oracles: every job runs, but the Linux and macOS tests marked to show no page (scripts/check.ps1 -PageOnly), and
# Thermi.Tests on macOS, which ci.yml skips.
$pageJobs = $everyJob

# Code that runs on one OS alone, with the tests that run it there: a change to it alone runs that OS's jobs beside docs'.
# A file of the tests the Linux and macOS tests share is both theirs. The MSIs are built of Windows' alone.
$platformFiles = [ordered]@{
    linux = @(
        'src/Thermi.Linux/*', 'src/Thermi.Sensors.Linux/*', 'src/Thermi.Gnome/*', 'src/Thermi.Frames.Layer/*', 'tests/Thermi.Linux.Tests/*', 'tests/Shared/*'
    )
    macos = @(
        'src/Thermi.MacOS/*', 'src/Thermi.MacOS.Cli/*', 'src/Thermi.Sensors.MacOS/*', 'tests/Thermi.MacOS.Tests/*', 'tests/Thermi.MacOS.AppKit.Tests/*',
        'tests/Shared/*'
    )
    windows = @('src/Thermi.Windows/*', 'src/Thermi.Sensors.Windows/*', 'src/Thermi.Trust/*', 'src/Thermi.Installer/*', 'tests/Thermi.Windows.Tests/*')
}
$platformJobs = @{ linux = @('linux'); macos = @('macos', 'macos-app'); windows = @('windows', 'windows-alone', 'msi') }
# A workflow read wrong would plan nothing, and the gate would pass every job skipped. A job a pull request renames is no
# loss: a change to ci.yml runs every job its own file lists.
if (-not $everyJob) { throw 'The plan reads no job in .github/workflows/ci.yml.' }

# What a pull request's file needs: docs, the page, the admin, the OSes whose code alone it is, or everything. Markdown
# outside src/ is read by the repo rules alone, but the notices, which their own check reads; a project's README may be
# packed, as the SDK's is; the test count is checked in Core's, the page's and the admin's jobs, and the AppKit tests'
# entry in the macOS one, as they build on a Mac alone. A file of one OS's code stays everything when it is a project's, or when the
# projects' references say it reaches Thermi.Tests or another OS's tests (scripts/check-scope.ps1), as a shared
# project's does.
function Get-FileScope([string]$File) {
    if ($File -eq 'tests/test-count.json') { return 'macos' }
    if ($File -like '*.md' -and $File -notlike 'src/*' -and -not (Test-Like $File $notices)) { return 'docs' }
    if ($File.StartsWith($page, [StringComparison]::Ordinal)) { return 'page' }
    if ($File.StartsWith($admin, [StringComparison]::Ordinal)) { return 'admin' }
    # A project's own file says what it compiles of another OS's, and links it no longer names would go unseen.
    if ($File -like '*.csproj') { return 'all' }
    $platforms = @($platformFiles.Keys | Where-Object { Test-Like $File $platformFiles[$_] })
    if (-not $platforms) { return 'all' }
    $reached = Get-Scope $root @($File)
    $tests = @{ linux = $reached.LinuxTests; macos = $reached.MacTests; windows = $reached.WindowsTests }
    # Thermi.Tests' own code runs on every OS, as the Windows tests' files it compiles do.
    if ($reached.All -or $reached.CoreReached -or @($tests.Keys | Where-Object { $tests[$_] -and $_ -notin $platforms })) { return 'all' }
    $platforms
}

# Docs, the page, the admin, everything, or the OSes whose code alone it changed, by name, as in linux,macos. The admin's
# job runs with docs' jobs, so the admin with docs or an OS's code is theirs.
function Get-PullRequestScope([string[]]$Files) {
    $scopes = @($Files | ForEach-Object { Get-FileScope $_ } | Select-Object -Unique)
    $platforms = @($scopes | Where-Object { $_ -in $platformFiles.Keys })
    if ($scopes -contains 'all' -or -not $Files -or ($scopes -contains 'page' -and $platforms)) { 'all' }
    elseif ($scopes -contains 'page') { 'page' }
    elseif ($platforms) { ($platforms | Sort-Object) -join ',' }
    elseif ($scopes -contains 'docs') { 'docs' }
    else { 'admin' }
}

function Get-Jobs([string]$Scope, [bool]$PullRequest) {
    $jobs = switch -Regex ($Scope) {
        '^docs$' { $docsJobs }
        '^admin$' { $adminJobs }
        '^page$' { $pageJobs }
        # The run that checked the same tree stands for this one; the dashboard shows its results.
        '^none$' { @('stats') }
        '^(linux|macos|windows)(,(linux|macos|windows))*$' { $docsJobs + @($Scope -split ',' | ForEach-Object { $platformJobs[$_] }) }
        default { $everyJob }
    }
    @($everyJob | Where-Object { $_ -in $jobs }) + @(if ($PullRequest) { 'pr-title' })
}

# The pull request run that stands for this push to main: the last run on the head of the pull request it merged, green,
# which checked, as its plan wrote, GitHub's merge into main of the very tree main now holds; a run that checked less than
# everything stands only on main's green run before. $null when anything says otherwise or GitHub cannot tell, and then
# everything runs.
function Get-CheckedRun([string]$Sha) {
    $repo = $env:GITHUB_REPOSITORY
    $merged = Invoke-Gh api "repos/$repo/commits/$Sha/pulls" | Where-Object merge_commit_sha -eq $Sha | Select-Object -First 1
    if (-not $merged) { return Skip "no pull request merged $Sha" }
    $last = (Invoke-Gh api "repos/$repo/actions/workflows/ci.yml/runs?head_sha=$($merged.head.sha)&event=pull_request&per_page=1").workflow_runs |
        Select-Object -First 1
    if ($last.conclusion -ne 'success') { return Skip "#$($merged.number)'s last run on its head ended $($last.conclusion)" }
    $into = Join-Path ([IO.Path]::GetTempPath()) "plan-$($last.id)"
    Remove-Item $into -Recurse -Force -ErrorAction Ignore
    gh run download $last.id -R $repo -n ci-plan -D $into 2>$null
    $checked = if ($LASTEXITCODE -eq 0 -and (Test-Path (Join-Path $into 'plan.json'))) { Get-Content (Join-Path $into 'plan.json') -Raw | ConvertFrom-Json }
    $tree = git -C $root rev-parse "$Sha^{tree}"
    if ($checked.base -ne 'main' -or $checked.tree -ne $tree) {
        return Skip "$($last.html_url) checked tree $($checked.tree) on $($checked.base), and main holds $tree"
    }
    # A run of docs, of the page, of the admin or of some OSes' code alone checked only what they reach: the rest stands on main's commit before, whose own
    # last run must have passed, or a break it had would look mended.
    if ($checked.scope -ne 'all') {
        $parent = git -C $root rev-parse "$Sha^"
        $before = (Invoke-Gh api "repos/$repo/actions/workflows/ci.yml/runs?head_sha=$parent&event=push&per_page=1").workflow_runs | Select-Object -First 1
        if ($before.conclusion -ne 'success') {
            return Skip "$($last.html_url) checked $($checked.scope) alone, and main's run before ended $($before.conclusion)"
        }
    }
    Write-Host "$($last.html_url), #$($merged.number)'s, checked main's tree green ($($checked.scope)): nothing runs again."
    @{ Id = $last.id; Scope = $checked.scope }
}

function Skip([string]$Why) { Write-Host "$($Why): everything runs." }

# A call to GitHub whose answer is JSON; one that fails answers nothing, and everything runs.
function Invoke-Gh {
    $said = gh @args
    if ($LASTEXITCODE -eq 0) { $said | ConvertFrom-Json }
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
    $files | ForEach-Object { Write-Host "  $_ ($(@(Get-FileScope $_) -join ','))" }
}
elseif ($env:GITHUB_EVENT_NAME -eq 'push' -and $env:GITHUB_REF -eq 'refs/heads/main') {
    $source = Get-CheckedRun $env:GITHUB_SHA
    if ($source) { $scope = 'none' }
}

$jobs = Get-Jobs $scope $pullRequest
if (-not $Plan) { $Plan = Join-Path $root 'TestResults' 'plan' }
New-Item -ItemType Directory -Force $Plan | Out-Null
@{ scope = $scope; tree = "$(git -C $root rev-parse 'HEAD^{tree}')"; base = $env:GITHUB_BASE_REF } | ConvertTo-Json |
    Set-Content (Join-Path $Plan 'plan.json')
@(
    "scope=$scope"
    "jobs=$(ConvertTo-Json -Compress @($jobs))"
    "source=$($source.Id)"
) | Add-Content $env:GITHUB_OUTPUT
