#Requires -Version 7
<#
.SYNOPSIS
The levers a run of .github/workflows/release.yml pulls on a folder of Windows' or the Mac's channels, or with -Linux on
Linux's repositories, from LEVER, CHANNEL, ROLLOUT and, for Linux, FROM: each lever the words scripts/updates.ps1 takes
before --folder or --repository.

.DESCRIPTION
A promotion takes its version from the channel it was given: beta's goes to stable, or stable's own reaches more PCs at
the new rollout, as Levers.Publish takes the same version with the same files. The repositories have no rollout, so
there stable already reaches every PC: a promotion from stable pulls nothing, rather than put beta's version on stable,
which nobody asked. The monthly refresh signs again each channel the folder published to, as one nothing was published
to has nothing to sign. Any other lever acts on its channel.
#>
param([Parameter(Mandatory)][string]$Folder, [switch]$Linux)
$ErrorActionPreference = 'Stop'

# Each lever an array of its own, which the caller collects with @(): PowerShell would unroll a lone lever's words.
switch ($env:LEVER) {
    'refresh' {
        @($env:CHANNEL ? $env:CHANNEL : @('stable', 'beta')) | Where-Object { Test-Path "$Folder/history/$_.json" } |
            ForEach-Object { , @(($Linux ? 'sign' : 'refresh'), '--channel', $_) }
    }
    'promote' {
        if (-not $Linux) { , @('promote', '--from', $env:CHANNEL, '--to', 'stable', '--rollout', $env:ROLLOUT) }
        elseif ($env:CHANNEL -eq 'beta') { , @('promote', '--from', 'beta', '--to', 'stable') }
        else { Write-Host "::notice::Linux's repositories have no rollout: stable already reaches every PC, so its promotion pulls nothing." }
    }
    default { , @(@($env:LEVER, '--channel', $env:CHANNEL) + @(if ($Linux) { '--updates-from', $env:FROM })) }
}
