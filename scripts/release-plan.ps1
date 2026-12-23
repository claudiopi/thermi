#Requires -Version 7
<#
.SYNOPSIS
What a run of .github/workflows/release.yml does (docs/adr/0041-each-platform-releases-on-its-own.md): from its event,
its inputs and the gates of scripts/release-gates.ps1, in the environment, the outputs windows, mac and linux, the
platforms it acts on, and version, lever, channel, rollout, tag, any, builds, publishes and levers.

.DESCRIPTION
Once a day main's head goes to beta as <version>-beta.<run>, unless a run published it already (PUBLISHED, from
scripts/last-published.ps1, against HEAD) or published anything that UTC day (PUBLISHED_ON, against NOW or the clock), as
each beta spends Certum's signatures: at most one beta a UTC day, from the first daily schedule that finds main moved; the monthly run, the schedule
(SCHEDULE, its cron) of one day of the month, signs every channel again; a tag's call releases the tag's version to
stable; a run by hand pulls its lever, a beta of main's head now, or a release to stable alone, as a release's version
on beta would hold back every beta of that version after it. A run by hand or a tag's call acts on the platforms it
picks whose gate is on, so a tag never publishes a platform it did not build for its channel; a run by hand that
reaches none fails, and so does a release by hand of any commit (HEAD) but the one GitHub's release of its version was
made from (RELEASED, each release's <tag>@<commit>), before any platform publishes: only a tag makes a release, as a
ruleset keeps a workflow from creating a v* tag, and main still names the tag's version until someone raises it.
#>
$ErrorActionPreference = 'Stop'

$props = @(([xml](Get-Content (Join-Path $PSScriptRoot '..' 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ })[0]
$today = ($env:NOW ? [DateTimeOffset]$env:NOW : [DateTimeOffset]::UtcNow).UtcDateTime.ToString('yyyy-MM-dd')
# A tag's call first: its event is the tag's push.
$byHand = -not $env:TAG -and $env:EVENT -eq 'workflow_dispatch'
$lever, $channel, $version = if ($env:TAG) { 'release', 'stable', $env:TAG.Substring(1) }
elseif ($env:EVENT -eq 'schedule' -and ($env:SCHEDULE -split ' ')[2] -ne '*') { 'refresh', '', $props }
elseif ($env:EVENT -eq 'schedule' -and ($env:HEAD -eq $env:PUBLISHED -or $env:PUBLISHED_ON -eq $today)) { 'none', '', $props }
elseif ($env:EVENT -eq 'schedule' -or $env:LEVER -eq 'beta') { 'beta', 'beta', "$props-beta.$env:RUN" }
else { $env:LEVER, ($env:LEVER -eq 'release' ? 'stable' : $env:CHANNEL), $props }
# Every PC unless a run by hand gives a smaller rollout, as nobody raises one afterwards (docs/adr/0008-updates.md).
$rollout = $lever -ne 'beta' -and $env:ROLLOUT ? $env:ROLLOUT : '100'

$on = [ordered]@{}
foreach ($platform in 'windows', 'mac', 'linux') {
    $name = $platform.ToUpperInvariant()
    $picked = -not ($byHand -or $env:TAG) -or [Environment]::GetEnvironmentVariable("PICK_$name") -eq 'true'
    $on[$platform] = $picked -and [Environment]::GetEnvironmentVariable($name) -eq 'true'
}
if ($byHand -and $on.Values -notcontains $true) {
    '::error::No platform checked has its channel set up, so this run has nothing to do: docs/RELEASES.md says how to set them up.'
    exit 1
}

if ($byHand -and $lever -eq 'release' -and "v$version@$env:HEAD" -notin ($env:RELEASED -split ' ')) {
    "::error::GitHub has no release v$version made from this commit, so no platform publishes it by hand. If v$version is released, run this on " +
        "its tag; if its tag's run failed, run that run's failed jobs again; if it has no tag, push one, which releases it on every platform."
    exit 1
}

$publishes = $lever -in 'beta', 'release'
$outputs = [ordered]@{
    version = $version; lever = $lever; channel = $channel; rollout = $rollout; tag = [bool]$env:TAG; any = $on.Values -contains $true
    builds = $publishes -and -not $env:TAG; publishes = $publishes; levers = $lever -notin 'beta', 'release', 'none'
}
if ($lever -eq 'none') { "::notice::Main's head, $env:HEAD, has its beta already, or a run published today: nothing to publish now." }
foreach ($pair in @($on.GetEnumerator()) + @($outputs.GetEnumerator())) {
    $value = $pair.Value -is [bool] ? "$($pair.Value)".ToLowerInvariant() : $pair.Value
    "$($pair.Key)=$value" >> $env:GITHUB_OUTPUT
}
