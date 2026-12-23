#Requires -Version 7
<# .SYNOPSIS Whether a Linux job of the release workflows may sign and push, once Linux's gate is on (scripts/release-gates.ps1), as
the output aur (docs/RELEASES.md). The repositories need their secret key, or the run fails rather than pack packages that
add a repository nothing signs. The AUR's two values are a pair of their own: with neither, the repositories go on and the
AUR is left as it is, with a notice in the run's summary; with half, the run fails. Given the version and the update
server, it fails too when the server's histories already publish that version, as scripts/channel-sync.ps1 tells it: a
tag's run again in full would pack it anew, with other bytes on GitHub's release than those the repositories serve. #>
param([string] $Version, [string] $From)

$aur = @('AUR_SSH_KEY', 'AUR_HOST_KEY' | Where-Object { -not [Environment]::GetEnvironmentVariable($_) })
$missing = @(
    if (-not $env:THERMI_REPOSITORY_KEY) { 'THERMI_REPOSITORY_KEY is not set, while THERMI_REPOSITORY_PUB is.' }
    if ($aur.Count -eq 1) { "$aur is not set, while the rest of the AUR's key is." }
)
"aur=$($aur.Count -eq 0)".ToLowerInvariant() >> $env:GITHUB_OUTPUT
if ($missing) { $missing | ForEach-Object { "::error::$_ docs/RELEASES.md says how to set them up." }; exit 1 }

foreach ($channel in @(if ($Version) { 'stable', 'beta' })) {
    $history = "$($From)linux/history/$channel.json"
    $answer = Invoke-WebRequest $history -SkipHttpErrorCheck
    if ($answer.StatusCode -eq 404) { continue }
    if ($answer.StatusCode -ne 200) {
        "::error::The update server answered $($answer.StatusCode) for $history, so whether $Version is published is unknown."
        exit 1
    }
    if ($Version -in @(([Text.Encoding]::UTF8.GetString($answer.RawContentStream.ToArray()) | ConvertFrom-Json).published)) {
        "::error::thermi $Version is published already, from another run's packages: run again only that run's failed jobs, within 3 days, " +
            "or, to push its AUR package, run release.yml by hand on the tag with release and Linux alone; or release a new version."
        exit 1
    }
}

if ($aur.Count -eq 0) { exit 0 }
$why = 'AUR_SSH_KEY and AUR_HOST_KEY are not set, so this run publishes the repositories and pushes nothing to the AUR: ' +
    'docs/RELEASES.md says how to set them up.'
"::notice::$why"
$why >> $env:GITHUB_STEP_SUMMARY
exit 0
