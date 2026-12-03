#Requires -Version 7
<#
.SYNOPSIS
    Draws the program's icon, src/Thermi.Windows/thermi.ico, from thermi's mark, with the tray's own painter, at every size
    Windows shows a program's icon at; thermi.app's, src/Thermi.MacOS/thermi.icns, in macOS's rounded square at every size
    up to 1024 px; the README's logo, docs/images/thermi-light.png and thermi-dark.png; the MSIs' pictures,
    src/Thermi.Installer/thermi-banner.bmp and thermi-page.bmp; and the .dmg's background, src/Thermi.MacOS/Dmg, at 1x
    and 2x. Run it after changing the mark: the builds embed the icons and the pictures, and
    ProgramIconTests.TheProgramsIconIsTheMark fails while a file is not the mark.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:THERMI_WRITE_ICON = '1'
try {
    dotnet test --project (Join-Path $root 'tests' 'Thermi.Windows.Tests') -- --filter-method '*TheProgramsIconIsTheMark'
    if ($LASTEXITCODE -ne 0) { exit 1 }
}
finally {
    Remove-Item Env:THERMI_WRITE_ICON
}
$drawn = (Join-Path $root 'src' 'Thermi.Windows' 'thermi.ico'), (Join-Path $root 'src' 'Thermi.MacOS'), (Join-Path $root 'docs' 'images'),
    (Join-Path $root 'src' 'Thermi.Installer')
Write-Host "ok   $($drawn -join ', ')"
