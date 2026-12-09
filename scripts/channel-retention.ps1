#Requires -Version 7
<#
.SYNOPSIS
Deletes from the R2 bucket the files of the versions no channel needs any more (docs/RELEASES.md): each beta's zips, its
Mac app, and its Linux tarballs and packages, which a day of betas grew by gigabytes.

.DESCRIPTION
Keeps every stable version's files, the last three betas', what each channel offers, and what a rollback of each takes it
back to: the version it published before, which no rollback withdrew. On Linux, also the version the history's state
before names, which its levers check. A key of no shape it knows, a manifest, a history or an index, is never deleted.
Run after a publish, by the job that holds the bucket's credentials, on the channels folder scripts/channel-sync.ps1
fetched: Windows' and the Mac's manifests, or with -Linux the repositories' histories. Writes what it deletes to the run's
summary; -DryRun deletes nothing. The bucket's credentials come from AWS_ACCESS_KEY_ID, AWS_SECRET_ACCESS_KEY and
R2_ACCOUNT_ID.
#>
param(
    [string]$Folder = 'channels',
    [string]$Bucket = 'thermi-updates',
    [switch]$MacOS,
    [switch]$Linux,
    [switch]$DryRun)

$ErrorActionPreference = 'Stop'

# How many betas keep their files, beside every stable version: a rollback of beta reaches the one before, and a PC that
# read yesterday's index fetches the package it named.
$KeptBetas = 3

# The version a key holds a file of, in its own area; null for any other key.
function Get-KeyVersion([string]$Key, [string]$Area) {
    $patterns = switch ($Area) {
        'windows' { '^v1/(zips|msis)/(?<v>[^/]+)/' }
        'macos' { '^v1/macos/zips/(?<v>[^/]+)/' }
        'linux' {
            '^v1/linux/tarballs/(?<v>[^/]+)/'
            '^v1/linux/apt/pool/[^/]+/thermi(-sensors)?_(?<v>[^_/]+)_[^_/]+\.deb$'
            '^v1/linux/rpm/[^/]+/packages/thermi(-sensors)?-(?<v>\d[^-/]*)-1\.[^./]+\.rpm$'
        }
    }
    foreach ($pattern in $patterns) {
        # A package names a beta with ~, as dpkg and rpm sort it below its release.
        if ($Key -match $pattern) { return $Matches.v -replace '~', '-' }
    }
}

# A beta's version, as <major>.<minor>.<patch>-beta.<run>, to sort by; null for a stable version or any other, all kept.
function ConvertTo-Beta([string]$Version) {
    if ($Version -match '^(?<core>\d+\.\d+\.\d+)-beta\.(?<run>\d+)$') { [pscustomobject]@{ Core = [version]$Matches.core; Run = [int]$Matches.run } }
}

# The versions whose files stay, of $Versions an area holds: every one not a beta, the last $KeptBetas betas, and each
# channel's in $Channels, as @{ Offered; Before; Withdrawn }: what it offers, what its levers read before it, and, when it
# offers a beta, what a rollback takes it back to, the highest version below that no rollback withdrew.
function Get-KeptVersions([string[]]$Versions, [object[]]$Channels) {
    $betas = @($Versions | Where-Object { ConvertTo-Beta $_ } | Sort-Object { ConvertTo-Order $_ })
    @($Versions | Where-Object { -not (ConvertTo-Beta $_) })
    @($betas | Select-Object -Last $KeptBetas)
    foreach ($channel in $Channels | Where-Object { $_.Offered }) {
        $channel.Offered
        $channel.Before
        if (-not (ConvertTo-Beta $channel.Offered)) { continue }
        $offered = ConvertTo-Order $channel.Offered
        @($Versions | Where-Object { $_ -notin @($channel.Withdrawn) -and (ConvertTo-Order $_) -lt $offered } |
                Sort-Object { ConvertTo-Order $_ } | Select-Object -Last 1)
    }
}

# A version as a string that sorts as versions do, a release above its betas.
function ConvertTo-Order([string]$Version) {
    if ($Version -notmatch '^(?<core>\d+\.\d+\.\d+)(-beta\.(?<run>\d+))?') { return '' }
    $core = ([version]$Matches.core).ToString(3) -split '\.' | ForEach-Object { $_.PadLeft(6, '0') }
    "$($core -join '.')-$(if ($Matches.run) { $Matches.run.PadLeft(9, '0') } else { 'z' })"
}

# The keys of $Keys an area holds the files of a version it no longer keeps in.
function Select-Expired([string[]]$Keys, [string]$Area, [object[]]$Channels) {
    $versions = @($Keys | ForEach-Object { Get-KeyVersion $_ $Area } | Where-Object { $_ } | Sort-Object -Unique)
    $kept = @(Get-KeptVersions $versions $Channels | Where-Object { $_ })
    @($Keys | Where-Object { ($version = Get-KeyVersion $_ $Area) -and $version -notin $kept })
}

# Each channel of the folder's, as Get-KeptVersions takes them: from Windows' or the Mac's signed manifests, whose
# envelope holds the manifest in base64, or from the repositories' histories.
function Read-Channels([string]$Folder, [string]$Area) {
    foreach ($name in 'stable', 'beta') {
        if ($Area -eq 'linux') {
            $file = Join-Path $Folder 'linux' 'history' "$name.json"
            if (-not (Test-Path $file)) { continue }
            $history = Get-Content $file -Raw | ConvertFrom-Json
            $states = @($history.states)
            @{ Offered = $states[-1].version; Before = $states.Count -gt 1 ? $states[-2].version : $null; Withdrawn = @($history.withdrawn) }
            continue
        }
        $file = Join-Path $Folder ($Area -eq 'macos' ? 'macos' : '') "$name.json"
        if (-not (Test-Path $file)) { continue }
        $envelope = Get-Content $file -Raw | ConvertFrom-Json
        $manifest = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($envelope.manifest)) | ConvertFrom-Json
        @{ Offered = $manifest.version; Before = $null; Withdrawn = @($manifest.withdrawn) }
    }
}

if ($MyInvocation.InvocationName -eq '.') { return }

$area = $Linux ? 'linux' : $MacOS ? 'macos' : 'windows'
$channels = @(Read-Channels $Folder $area)
if (-not $channels) { throw "The channels folder $Folder holds no channel of ${area}: scripts/channel-sync.ps1 down fetches them first." }
$endpoint = "https://$($env:R2_ACCOUNT_ID).r2.cloudflarestorage.com"
$prefix = @{ windows = 'v1/'; macos = 'v1/macos/'; linux = 'v1/linux/' }[$area]
$listed = aws s3api list-objects-v2 --bucket $Bucket --prefix $prefix --query 'Contents[].[Key,Size]' --output json --endpoint-url $endpoint --region auto
if ($LASTEXITCODE -ne 0) { throw "aws s3api list-objects-v2 failed (exit code $LASTEXITCODE)." }
$sizes = @{}
foreach ($pair in @($listed | ConvertFrom-Json)) { $sizes[$pair[0]] = [long]$pair[1] }
$expired = @(Select-Expired @($sizes.Keys) $area $channels | Sort-Object)

$freed = ($expired | ForEach-Object { $sizes[$_] } | Measure-Object -Sum).Sum
$summary = @("### Retention of $area's files$($DryRun ? ', a dry run' : '')", '',
    "$($expired.Count) files of $($sizes.Count), $([Math]::Round($freed / 1GB, 2)) GB, of the versions no channel keeps:", '')
$summary += $expired | ForEach-Object { "- ``$_``" }
if ($env:GITHUB_STEP_SUMMARY) { $summary | Add-Content $env:GITHUB_STEP_SUMMARY -Encoding utf8 } else { $summary }
if ($DryRun -or -not $expired) { return }

# A thousand keys a request, as S3's DeleteObjects takes.
for ($first = 0; $first -lt $expired.Count; $first += 1000) {
    $batch = $expired[$first..([Math]::Min($first + 999, $expired.Count - 1))]
    $request = Join-Path ([IO.Path]::GetTempPath()) "thermi-retention-$([guid]::NewGuid().ToString('N')).json"
    @{ Objects = @($batch | ForEach-Object { @{ Key = $_ } }); Quiet = $true } | ConvertTo-Json -Depth 4 | Set-Content $request
    $failed = aws s3api delete-objects --bucket $Bucket --delete "file://$request" --output json --endpoint-url $endpoint --region auto
    $code = $LASTEXITCODE
    Remove-Item $request
    if ($code -ne 0 -or ($failed | ConvertFrom-Json).Errors) { throw "aws s3api delete-objects failed: $failed" }
}
