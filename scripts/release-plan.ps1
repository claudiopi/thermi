#Requires -Version 7
<#
.SYNOPSIS
What a run of .github/workflows/release.yml does (docs/adr/0041-each-platform-releases-on-its-own.md): from its event,
its inputs and the gates of scripts/release-gates.ps1, in the environment, the outputs windows, mac and linux, the
platforms it acts on, and version, lever, channel, rollout, tag, any, builds, publishes and levers.

.DESCRIPTION
A merge goes to beta as <version>-beta.<run>; the monthly run signs every channel again; a tag's call releases the tag's
version to stable; a run by hand pulls its lever, a release to stable alone, as a release's version on beta would hold
back every beta of that version after it. A run by hand or a tag's call acts on the platforms it picks whose gate is on,
so a tag never publishes a platform it did not build for its channel; a run by hand that reaches none fails.
#>
$ErrorActionPreference = 'Stop'

$props = @(([xml](Get-Content (Join-Path $PSScriptRoot '..' 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ })[0]
# A tag's call first: its event is the tag's push.
$byHand = -not $env:TAG -and $env:EVENT -eq 'workflow_dispatch'
$lever, $channel, $rollout, $version = if ($env:TAG) { 'release', 'stable', $env:ROLLOUT, $env:TAG.Substring(1) }
elseif ($env:EVENT -eq 'push') { 'beta', 'beta', '100', "$props-beta.$env:RUN" }
elseif ($env:EVENT -eq 'schedule') { 'refresh', '', '', $props }
else { $env:LEVER, ($env:LEVER -eq 'release' ? 'stable' : $env:CHANNEL), $env:ROLLOUT, $props }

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

$publishes = $lever -in 'beta', 'release'
$outputs = [ordered]@{
    version = $version; lever = $lever; channel = $channel; rollout = $rollout; tag = [bool]$env:TAG; any = $on.Values -contains $true
    builds = $publishes -and -not $env:TAG; publishes = $publishes; levers = -not $publishes
}
foreach ($pair in @($on.GetEnumerator()) + @($outputs.GetEnumerator())) {
    $value = $pair.Value -is [bool] ? "$($pair.Value)".ToLowerInvariant() : $pair.Value
    "$($pair.Key)=$value" >> $env:GITHUB_OUTPUT
}
