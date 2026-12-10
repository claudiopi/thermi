#Requires -Version 7
<#
.SYNOPSIS
Deletes from the R2 bucket the files of the versions no channel needs any more (docs/RELEASES.md): each beta's zips, its
Mac app, and its Linux tarballs and packages, which a day of betas grew by gigabytes.

.DESCRIPTION
Keeps every stable version's files, the last three betas', any file younger than three days, which a PC that read an
index or a manifest since may still fetch, and what each channel's history needs: on Windows and the Mac, the version it
offers, the one a rollback offers instead (Levers.RollBack) and the Mac app the cask installs (ChannelHistory.MacApp); on
Linux, the versions of its last two states, whose packages its levers check (Get-LeverFiles), and the one a rollback
packs again. A key of no shape it knows, a manifest, a history or an index, is never deleted.
Run after a publish, by the job that holds the bucket's credentials, on the channels folder scripts/channel-sync.ps1
fetched, histories included. Writes what it deletes to the run's summary; -DryRun deletes nothing. The bucket's
credentials come from AWS_ACCESS_KEY_ID, AWS_SECRET_ACCESS_KEY and R2_ACCOUNT_ID.
#>
param(
    [string]$Folder = 'channels',
    [string]$Bucket = 'thermi-updates',
    [switch]$MacOS,
    [switch]$Linux,
    [switch]$DryRun)

$ErrorActionPreference = 'Stop'

# How many betas keep their files, beside every stable version, and for how long any file stays: a rollback of beta
# reaches the one before, and dnf keeps an index two days.
$KeptBetas = 3
$KeptDays = 3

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

# A version as Core orders them, a release above its betas; null for one of another shape, as a rollback's .really.
function ConvertTo-SemVer([string]$Version) {
    $parsed = $null
    if ([System.Management.Automation.SemanticVersion]::TryParse($Version, [ref]$parsed)) { $parsed }
}

# The versions whose files stay, of $Versions an area holds: every one not a beta, the last $KeptBetas betas, and those
# the channels' histories need, $Needed.
function Get-KeptVersions([string[]]$Versions, [string[]]$Needed) {
    $betas = @($Versions | Where-Object { $_ -match '^\d+\.\d+\.\d+-beta\.\d+$' } | Sort-Object { ConvertTo-SemVer $_ })
    @($Versions | Where-Object { $_ -notin $betas })
    @($betas | Select-Object -Last $KeptBetas)
    @($Needed | Where-Object { $_ })
}

# The keys of $Objects, as the bucket lists them with Key and LastModified, of an area's files of a version it no longer
# keeps, and older than $KeptDays at $Now.
function Select-Expired([object[]]$Objects, [string]$Area, [string[]]$Needed, [DateTimeOffset]$Now) {
    $versions = @($Objects | ForEach-Object { Get-KeyVersion $_.Key $Area } | Where-Object { $_ } | Sort-Object -Unique)
    $kept = @(Get-KeptVersions $versions $Needed)
    @($Objects | Where-Object {
            ($version = Get-KeyVersion $_.Key $Area) -and $version -notin $kept -and [DateTimeOffset]$_.LastModified -lt $Now.AddDays(-$KeptDays)
        }).Key
}

# The versions a channel's history of Windows or the Mac needs: the one it offers, the one before it no rollback withdrew,
# which a rollback offers, and the newest Mac app up to it not withdrawn, which the cask installs.
function Get-ManifestsNeeded([object[]]$Published) {
    $current = $Published[-1]
    if (-not $current.version) { return }
    $offered = ConvertTo-SemVer $current.version
    $withdrawn = @($current.withdrawn) + $current.version
    $current.version
    @($Published | Where-Object { $_.version -and $_.version -notin $withdrawn -and (ConvertTo-SemVer $_.version) -lt $offered })[-1].version
    @($Published | Where-Object { $_.mac -and $_.version -notin @($current.withdrawn) -and (ConvertTo-SemVer $_.version) -le $offered })[-1].version
}

# The versions a channel's history of Linux's repositories needs: its last two states', whose packages its levers check,
# and the one published before the offered one that no rollback withdrew, which a rollback packs again.
function Get-StatesNeeded([pscustomobject]$History) {
    $states = @($History.states)
    @($states | Select-Object -Last 2).version
    $current = $states[-1].version
    if (-not $current) { return }
    $published = @($History.published)
    $at = [array]::IndexOf($published, $current)
    if ($at -ge 1) { @($published[0..($at - 1)] | Where-Object { $_ -notin @($History.withdrawn) })[-1] }
}

# What each channel's history in the folder needs, from the signed histories scripts/channel-sync.ps1 fetched; Windows' and
# the Mac's hold their manifests in base64.
function Read-Needed([string]$Folder, [string]$Area) {
    $histories = Join-Path ($Area -eq 'windows' ? $Folder : (Join-Path $Folder $Area)) 'history'
    foreach ($file in 'stable.json', 'beta.json' | ForEach-Object { Join-Path $histories $_ } | Where-Object { Test-Path $_ }) {
        $read = Get-Content $file -Raw | ConvertFrom-Json
        if ($Area -eq 'linux') { Get-StatesNeeded $read; continue }
        Get-ManifestsNeeded @(([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($read.manifest)) | ConvertFrom-Json).published)
    }
}

if ($MyInvocation.InvocationName -eq '.') { return }

$area = $Linux ? 'linux' : $MacOS ? 'macos' : 'windows'
$needed = @(Read-Needed $Folder $area | Where-Object { $_ })
if (-not $needed) { throw "The channels folder $Folder holds no history of ${area}: scripts/channel-sync.ps1 down fetches them first." }
$endpoint = "https://$($env:R2_ACCOUNT_ID).r2.cloudflarestorage.com"
$prefix = @{ windows = 'v1/'; macos = 'v1/macos/'; linux = 'v1/linux/' }[$area]
$listed = aws s3api list-objects-v2 --bucket $Bucket --prefix $prefix --query 'Contents[].{Key: Key, Size: Size, LastModified: LastModified}' `
    --output json --endpoint-url $endpoint --region auto
if ($LASTEXITCODE -ne 0) { throw "aws s3api list-objects-v2 failed (exit code $LASTEXITCODE)." }
# A prefix with no objects lists null.
$objects = @($listed | ConvertFrom-Json | Where-Object { $_ })
$expired = @(Select-Expired $objects $area $needed ([DateTimeOffset]::UtcNow) | Sort-Object)

$freed = [long]($objects | Where-Object Key -in $expired | Measure-Object Size -Sum).Sum
$summary = @("### Retention of $area's files$($DryRun ? ', a dry run' : '')", '',
    "$($expired.Count) files of $($objects.Count), $([Math]::Round($freed / 1GB, 2)) GB, of the versions no channel keeps:", '')
$summary += $expired | ForEach-Object { "- ``$_``" }
if ($env:GITHUB_STEP_SUMMARY) { $summary | Add-Content $env:GITHUB_STEP_SUMMARY -Encoding utf8 } else { $summary }
# The job's log says it too, as the log is what one searches of a run, and the summary shows only on its page.
$deletes = $DryRun ? 'would delete' : 'deletes'
"Retention $deletes $($expired.Count) of $area's $($objects.Count) files, $freed bytes."
$expired | ForEach-Object { "  $_" }
if ($DryRun -or -not $expired) { return }

# A thousand keys a request, as S3's DeleteObjects takes; quiet, it answers nothing unless a key failed.
for ($first = 0; $first -lt $expired.Count; $first += 1000) {
    $batch = $expired[$first..([Math]::Min($first + 999, $expired.Count - 1))]
    $request = Join-Path ([IO.Path]::GetTempPath()) "thermi-retention-$([guid]::NewGuid().ToString('N')).json"
    @{ Objects = @($batch | ForEach-Object { @{ Key = $_ } }); Quiet = $true } | ConvertTo-Json -Depth 4 | Set-Content $request
    $failed = aws s3api delete-objects --bucket $Bucket --delete "file://$request" --output json --endpoint-url $endpoint --region auto
    $code = $LASTEXITCODE
    Remove-Item $request
    if ($code -ne 0 -or ($failed -and ($failed | ConvertFrom-Json).Errors)) { throw "aws s3api delete-objects failed: $failed" }
}
