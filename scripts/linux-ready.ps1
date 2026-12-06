#Requires -Version 7
<#
.SYNOPSIS
Whether the release workflow's Linux jobs publish (docs/RELEASES.md): the output ready, with the repositories' key set
up, and the output aur, with the AUR's key too. With neither, the other platforms' release goes on and these jobs publish
nothing, with a notice in the run's summary; the AUR's key alone waits for the repositories', as its PKGBUILD downloads
the tarballs they serve. Half of either pair fails the run, as the release's own check does, rather than let a channel's
Release files expire behind green runs.
#>
$pairs = [ordered]@{
    repositories = 'THERMI_REPOSITORY_KEY', 'THERMI_REPOSITORY_PUB'
    aur          = 'AUR_SSH_KEY', 'AUR_HOST_KEY'
}
$set = @{}
$errors = foreach ($pair in $pairs.GetEnumerator()) {
    $missing = @($pair.Value | Where-Object { -not [Environment]::GetEnvironmentVariable($_) })
    $set[$pair.Key] = $missing.Count -eq 0
    $name = $pair.Key -eq 'aur' ? 'the AUR''s key' : 'the repositories'' key'
    if ($missing -and $missing.Count -lt $pair.Value.Count) { "$($missing -join ', ') not set, while the rest of $name is." }
}
if ($set.aur -and -not $set.repositories) { $errors = @($errors) + 'The AUR''s key is set without the repositories'', whose tarballs its PKGBUILD downloads.' }
"ready=$($set.repositories)".ToLowerInvariant() >> $env:GITHUB_OUTPUT
"aur=$($set.aur)".ToLowerInvariant() >> $env:GITHUB_OUTPUT
if ($errors) {
    $errors | ForEach-Object { "::error::$_ docs/RELEASES.md says how to set them up." }
    exit 1
}
$why = if (-not $set.repositories) { 'THERMI_REPOSITORY_KEY and THERMI_REPOSITORY_PUB are not set, so this run publishes nothing for Linux' }
elseif (-not $set.aur) { 'AUR_SSH_KEY and AUR_HOST_KEY are not set, so this run publishes the repositories and pushes nothing to the AUR' }
if (-not $why) { exit 0 }
"::notice::$why`: docs/RELEASES.md says how to set them up."
"$why`: docs/RELEASES.md says how to set them up." >> $env:GITHUB_STEP_SUMMARY
