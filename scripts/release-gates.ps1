#Requires -Version 7
<#
.SYNOPSIS
Which platforms' update channels publish, from the repository's variables (docs/adr/0041-each-platform-releases-on-its-own.md):
the outputs windows, mac and linux, each true or false, which the release workflows read.

.DESCRIPTION
A platform publishes when THERMI_CHANNELS lists it, as windows,mac,linux or any of them, and every variable it needs is
set: the Mac the channel, THERMI_UPDATES_FROM and its two public keys; Windows those, THERMI_UPDATES_SIGNERS and
THERMI_SIGNING_CERT, as it takes only versions Certum's certificate signed; Linux THERMI_UPDATES_FROM and
THERMI_REPOSITORY_PUB. So the list alone turns each on or off, as Windows' variables hold the Mac's. A platform off is
said in the run's summary, and the others go on. Only variables are read, which a job reads with no approval; the secrets
each platform needs are checked by its own job, as Linux's repository key and the AUR's SSH key are by
scripts/linux-ready.ps1. A platform listed with its variables missing, or a variable set with
what it needs missing, fails the run, as a build would then never update, or take any version, and a monthly signing
skipped behind green runs would let a channel expire.
#>
$ErrorActionPreference = 'Stop'

function Test-Set([string]$Name) { [bool][Environment]::GetEnvironmentVariable($Name) }

$from = Test-Set 'THERMI_UPDATES_FROM'
$keys = @('THERMI_UPDATES_RELEASE_PUB', 'THERMI_UPDATES_BACKUP_PUB' | Where-Object { Test-Set $_ })
$signers, $certificate, $repository = (Test-Set 'THERMI_UPDATES_SIGNERS'), (Test-Set 'THERMI_SIGNING_CERT'), (Test-Set 'THERMI_REPOSITORY_PUB')
$listed = @("$env:THERMI_CHANNELS".Split(',', [StringSplitOptions]::RemoveEmptyEntries -bor [StringSplitOptions]::TrimEntries))

$mac = $from -and $keys.Count -eq 2
$set = [ordered]@{ windows = $mac -and $signers; mac = $mac; linux = $from -and $repository }
$needs = @{
    windows = 'THERMI_UPDATES_FROM, THERMI_UPDATES_RELEASE_PUB, THERMI_UPDATES_BACKUP_PUB, THERMI_UPDATES_SIGNERS and THERMI_SIGNING_CERT'
    mac     = 'THERMI_UPDATES_FROM, THERMI_UPDATES_RELEASE_PUB and THERMI_UPDATES_BACKUP_PUB'
    linux   = 'THERMI_UPDATES_FROM and THERMI_REPOSITORY_PUB'
}

$errors = @(
    if ($keys.Count -eq 1) { "$keys is set without the other public key of the channel." }
    if ($keys -and -not $from) { 'The channel''s public keys are set without THERMI_UPDATES_FROM, the channel they sign.' }
    if ($signers -and $keys.Count -lt 2) { 'THERMI_UPDATES_SIGNERS is set without the channel it signs for.' }
    if ($signers -and -not $certificate) { 'THERMI_UPDATES_SIGNERS is set without THERMI_SIGNING_CERT, which signs every version it takes.' }
    if ($repository -and -not $from) { 'THERMI_REPOSITORY_PUB is set without THERMI_UPDATES_FROM, where the repositories are served.' }
    if ((Test-Set 'AUR_HOST_KEY') -and -not $repository) { 'AUR_HOST_KEY is set without THERMI_REPOSITORY_PUB, whose tarballs the AUR''s package downloads.' }
    if ($from -and -not $keys -and -not $repository) { 'THERMI_UPDATES_FROM is set, and no platform''s keys are.' }
    foreach ($platform in $listed) {
        if ($platform -notin $set.Keys) { "THERMI_CHANNELS lists $platform, which is none of windows, mac and linux." }
        elseif (-not $set[$platform]) { "THERMI_CHANNELS lists $platform, whose channel needs $($needs[$platform]) set." }
    }
)
if ($errors) {
    $errors | ForEach-Object { "::error::$_ docs/RELEASES.md says how to set them up." }
    exit 1
}

foreach ($platform in $set.Keys) {
    $on = $platform -in $listed
    "$platform=$on".ToLowerInvariant() >> $env:GITHUB_OUTPUT
    if ($on) { continue }
    $said = "$platform's channel is off until THERMI_CHANNELS lists it, with $($needs[$platform]) set, " +
        'so this run publishes nothing for it: docs/RELEASES.md says how.'
    "::notice::$said"
    $said >> $env:GITHUB_STEP_SUMMARY
}
