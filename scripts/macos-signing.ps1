#Requires -Version 7
<#
.SYNOPSIS
thermi's Developer ID on a Mac, for scripts/macos-app.ps1, which dot-sources it: the certificate in a keychain of its own,
App Store Connect's key for notarytool, the notarizing and stapling, and Gatekeeper's verdict. Run with -Remove, it deletes
the keychain and the key, as the CI does after every job that signed, whatever became of it.

.DESCRIPTION
The secrets come from the environment, as the CI's secrets hold them (docs/RELEASES.md): MACOS_CERT_P12, the .p12 in
base64, and MACOS_CERT_PASSWORD; APPLE_API_KEY_P8, the key's text, APPLE_API_KEY_ID and APPLE_API_ISSUER_ID; and
APPLE_TEAM_ID, the team the certificate must be of. Read-SigningSecrets takes them out of the environment, so no program
the build then runs reads them, and nothing here prints one.

.PARAMETER Remove
Deletes the keychain and the key files, and takes the keychain off the search list.
#>
param([switch]$Remove)

$SigningNames = 'MACOS_CERT_P12', 'MACOS_CERT_PASSWORD', 'APPLE_API_KEY_P8', 'APPLE_API_KEY_ID', 'APPLE_API_ISSUER_ID', 'APPLE_TEAM_ID'
# Under the runner's temporary folder, which the CI empties after each job, or the person's own.
$SigningFolder = Join-Path ($env:RUNNER_TEMP ? $env:RUNNER_TEMP : [IO.Path]::GetTempPath()) 'thermi-signing'
$SigningKeychain = Join-Path $SigningFolder 'thermi.keychain-db'

# The secrets, taken out of the environment: all six, or a run that would sign with some of them fails rather than ship
# an app half signed.
function Read-SigningSecrets {
    $missing = @($SigningNames | Where-Object { -not [Environment]::GetEnvironmentVariable($_) })
    if ($missing) { throw "Signing with the Developer ID needs $($missing -join ', ') in the environment (docs/RELEASES.md)." }
    $secrets = @{}
    foreach ($name in $SigningNames) {
        $secrets[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $null)
    }
    if ($secrets.APPLE_TEAM_ID -notmatch '^[A-Z0-9]{10}$') { throw 'APPLE_TEAM_ID is no team''s ten letters and digits.' }
    $secrets
}

# The certificate in a keychain only this job unlocks, with a password of its own, which codesign may use with no prompt;
# and the API key in a file only the person reads. Gives the identity's SHA-1, which names one certificate where its name
# could match another's.
function Import-DeveloperId([hashtable]$Secrets) {
    Remove-DeveloperId
    New-Item -ItemType Directory -Force $SigningFolder | Out-Null
    chmod 700 $SigningFolder
    $password = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    Invoke-Native 'Making the keychain' { security create-keychain -p $password $SigningKeychain }
    Invoke-Native 'Unlocking the keychain' { security unlock-keychain -p $password $SigningKeychain }
    # Locked again only after six hours, longer than any job signs and notarizes.
    Invoke-Native 'Setting the keychain''s lock' { security set-keychain-settings -lut 21600 $SigningKeychain }
    $p12 = Join-Path $SigningFolder 'thermi.p12'
    try {
        [IO.File]::WriteAllBytes($p12, [Convert]::FromBase64String($Secrets.MACOS_CERT_P12))
        Invoke-Native 'Importing the certificate' { security import $p12 -k $SigningKeychain -P $Secrets.MACOS_CERT_PASSWORD -T /usr/bin/codesign | Out-Null }
    }
    finally { Remove-Item $p12 -Force -ErrorAction SilentlyContinue }
    Invoke-Native 'Letting codesign use the key' {
        security set-key-partition-list -S 'apple-tool:,apple:,codesign:' -s -k $password $SigningKeychain | Out-Null
    }
    $searched = @(security list-keychains -d user | ForEach-Object { $_.Trim().Trim('"') } | Where-Object { $_ -and $_ -ne $SigningKeychain })
    Invoke-Native 'Adding the keychain to the search list' { security list-keychains -d user -s $SigningKeychain @searched }
    $found = (security find-identity -v -p codesigning $SigningKeychain) -join "`n"
    $team = [regex]::Escape($Secrets.APPLE_TEAM_ID)
    $identities = @([regex]::Matches($found, "\b([0-9A-F]{40}) `"Developer ID Application: [^`"]+ \($team\)`""))
    if ($identities.Count -ne 1) {
        throw "MACOS_CERT_P12 holds $($identities.Count) valid Developer ID Application identities of team $($Secrets.APPLE_TEAM_ID), not 1."
    }
    Write-Expiry ((security find-certificate -c 'Developer ID Application' -p $SigningKeychain | openssl x509 -noout -enddate) -join '')
    $key = Join-Path $SigningFolder 'notary.p8'
    [IO.File]::WriteAllText($key, $Secrets.APPLE_API_KEY_P8)
    chmod 600 $key
    [pscustomobject]@{
        Identity = $identities[0].Groups[1].Value
        Team = $Secrets.APPLE_TEAM_ID
        Notary = @('--key', $key, '--key-id', $Secrets.APPLE_API_KEY_ID, '--issuer', $Secrets.APPLE_API_ISSUER_ID)
    }
}

# When the certificate ends, as openssl writes it, "notAfter=Jan  2 12:00:00 2028 GMT", with a warning in the run 60 days
# before, as the Windows signing gives: a new one goes into MACOS_CERT_P12 before then, or the next build fails to sign.
function Write-Expiry([string]$Said) {
    $text = ($Said -replace '^notAfter=', '' -replace '\s+', ' ').Trim()
    $ends = [datetime]::ParseExact($text, 'MMM d HH:mm:ss yyyy \G\M\T', [Globalization.CultureInfo]::InvariantCulture)
    $days = [int]($ends - [datetime]::UtcNow).TotalDays
    Write-Host "thermi's Developer ID certificate lasts until $($ends.ToString('yyyy-MM-dd')), $days days from now."
    if ($days -le 60) { Write-Host "::warning::thermi's Developer ID certificate ends in $days days: docs/RELEASES.md says how to renew it." }
}

function Remove-DeveloperId {
    if (Test-Path $SigningKeychain) { security delete-keychain $SigningKeychain 2>$null }
    Remove-Item $SigningFolder -Recurse -Force -ErrorAction SilentlyContinue
}

function Invoke-Native([string]$What, [scriptblock]$Run) {
    & $Run
    if ($LASTEXITCODE -ne 0) { throw "$What failed with $LASTEXITCODE." }
}

# Apple's notary service checks every piece of code in what it is sent and keeps a ticket for each. A refusal prints the
# service's log, which names each file it refused and why.
function Invoke-Notarize([string]$Path, [string[]]$Notary) {
    $answer = (xcrun notarytool submit $Path @Notary --wait --timeout 45m --output-format json) -join "`n"
    $submitted = try { $answer | ConvertFrom-Json } catch { $null }
    if ($submitted.status -ne 'Accepted') {
        if ($submitted.id) { xcrun notarytool log $submitted.id @Notary | Write-Host }
        throw "Apple's notary service answered '$($submitted.status)' for $Path$(if (-not $submitted) { ": $answer" })."
    }
    Write-Host "Notarized $Path, submission $($submitted.id)."
}

# The ticket fastened to the app or the .dmg, so Gatekeeper and the updater check it with no network. It reaches
# stapler's servers a little after the notary service accepts.
function Invoke-Staple([string]$Path) {
    foreach ($try in 1..6) {
        xcrun stapler staple $Path
        if ($LASTEXITCODE -eq 0) { break }
        if ($try -eq 6) { throw "Stapling $Path failed with $LASTEXITCODE." }
        Start-Sleep -Seconds 20
    }
    Invoke-Native "Validating $Path's ticket" { xcrun stapler validate $Path }
}

# What Gatekeeper says of a download: an app it runs and a .dmg it opens, each for its notarized Developer ID. spctl says
# accepted, whatever it was given, on a Mac whose assessments are off, so its source is checked too.
function Test-Gatekeeper([string]$App, [string]$Dmg) {
    Assert-Accepted $App (spctl -a -vv -t exec $App 2>&1)
    Assert-Accepted $Dmg (spctl -a -vv -t open --context context:primary-signature $Dmg 2>&1)
}

function Assert-Accepted([string]$Path, [object[]]$Said) {
    $said = $Said -join "`n"
    Write-Host $said
    if ($LASTEXITCODE -ne 0 -or $said -notmatch 'source=Notarized Developer ID') { throw "Gatekeeper refuses $Path." }
}

if ($Remove) { Remove-DeveloperId }
