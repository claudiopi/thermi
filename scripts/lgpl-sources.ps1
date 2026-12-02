#Requires -Version 7
<#
.SYNOPSIS
The source of each library a package carries under the LGPL, which asks that it be offered from the same place as the
binary, as scripts/notices.ps1 -Sources lists them: each one's archive in a folder, and the release notes' line for each.

.PARAMETER Out
Where each archive goes, for a release's assets or beside a version's zips in the update bucket: thermi's own copy, on
its latest release, or else GitHub's archive of the library's tag, either taken only with the SHA-256 notices.ps1 pins.

.PARAMETER Repository
owner/name on GitHub, whose latest release holds thermi's copy.
#>
param([Parameter(Mandatory)][string]$Out, [string]$Repository = 'claudiopi/thermi')

$ErrorActionPreference = 'Stop'
New-Item $Out -ItemType Directory -Force | Out-Null
foreach ($row in & (Join-Path $PSScriptRoot 'notices.ps1') -Sources) {
    $asset = "$($row.Name)-$($row.Version)-source.tar.gz"
    $file = Join-Path $Out $asset
    $from = "https://github.com/$Repository/releases/latest/download/$asset", ($row.Source -replace '/tree/([^/]+)$', '/archive/refs/tags/$1.tar.gz')
    $taken = $from | Where-Object {
        try { Invoke-WebRequest $_ -OutFile $file } catch { return $false }
        (Get-FileHash $file -Algorithm SHA256).Hash -eq $row.Sha256
    } | Select-Object -First 1
    if (-not $taken) {
        Remove-Item $file -ErrorAction SilentlyContinue
        throw "No copy of $asset has the SHA-256 $($row.Sha256) scripts/notices.ps1 pins, at $($from -join ' or '): read what changed."
    }
    ("The source of $($row.Name) $($row.Version), which thermi carries under $($row.License), is ``$asset`` in this release's assets, " +
        "as at [its tag]($($row.Source)) upstream; its license is in ``THIRD-PARTY-NOTICES.md`` beside the programs.")
}
