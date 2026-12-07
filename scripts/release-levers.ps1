#Requires -Version 7
<#
.SYNOPSIS
The levers a run of .github/workflows/release.yml pulls on a folder of Windows' or the Mac's channels, from LEVER,
CHANNEL and ROLLOUT: each lever the words scripts/updates.ps1 takes before --folder.

.DESCRIPTION
A promotion takes its version from the channel it was given: beta's goes to stable, or stable's own reaches more PCs at
the new rollout, as Levers.Publish takes the same version with the same files. The monthly refresh signs again each
channel the folder published to, as one nothing was published to has nothing to sign. Any other lever acts on its channel.
#>
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'

# Each lever an array of its own, which the caller collects with @(): PowerShell would unroll a lone lever's words.
switch ($env:LEVER) {
    'refresh' {
        @($env:CHANNEL ? $env:CHANNEL : @('stable', 'beta')) | Where-Object { Test-Path "$Folder/history/$_.json" } |
            ForEach-Object { , @('refresh', '--channel', $_) }
    }
    'promote' { , @('promote', '--from', $env:CHANNEL, '--to', 'stable', '--rollout', $env:ROLLOUT) }
    default { , @($env:LEVER, '--channel', $env:CHANNEL) }
}
