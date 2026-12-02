#Requires -Version 7
<#
.SYNOPSIS
The source of each library a package carries under the LGPL, which asks that it be offered from the same place as the
binary: the release notes' line for each, as scripts/notices.ps1 -Sources lists them.

.PARAMETER Out
Where GitHub's archive of each one's tag goes, checked against the SHA-256 notices.ps1 pins beside it, for a release's
assets and the update bucket beside a version's zips.
#>
param([string]$Out)

$ErrorActionPreference = 'Stop'
foreach ($row in & (Join-Path $PSScriptRoot 'notices.ps1') -Sources) {
    $asset = "$($row.Name)-$($row.Version)-source.tar.gz"
    if ($Out) {
        New-Item $Out -ItemType Directory -Force | Out-Null
        $file = Join-Path $Out $asset
        Invoke-WebRequest ($row.Source -replace '/tree/([^/]+)$', '/archive/refs/tags/$1.tar.gz') -OutFile $file
        $hash = (Get-FileHash $file -Algorithm SHA256).Hash
        if ($hash -ne $row.Sha256) {
            Remove-Item $file
            throw "$asset's SHA-256 is $hash, not the $($row.Sha256) scripts/notices.ps1 pins: read what changed upstream."
        }
    }
    ("The source of $($row.Name) $($row.Version), which thermi carries under $($row.License), is ``$asset`` in this release's assets, " +
        "as at [its tag]($($row.Source)) upstream; its license is in ``THIRD-PARTY-NOTICES.md`` beside the programs.")
}
