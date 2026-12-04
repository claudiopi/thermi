#Requires -Version 7
<#
.SYNOPSIS
Runs the macOS tests with what thermi.app runs measured, which the tests' own coverlet cannot see: the tests start the app,
a program of its own, whose AppKit their process never loads.

.DESCRIPTION
coverlet's console rewrites thermi and Thermi.App in the app's bundle, from the symbols the build's linker wrote, runs the
tests through this script with -Sealed, and once they end puts the build's back and writes what every process of the app
ran, as each wrote it at its end, into the tests' results. The app is signed again ad hoc, as the build signs it, once
rewritten and once put back, as the tests check its seal and thermi checks its own. Only the tests' build is measured:
the .dmg is packed from a build of its own (scripts/macos-app.ps1). The app is the tests' measured build, ThermiMeasured,
whose processes end the runtime as they end through Main, which writes what each ran; one that AppKit's Quit ends, or a
test kills, writes nothing.

.PARAMETER Results
The folder the app's coverage report goes in, beside the one the tests' coverlet writes.

.PARAMETER Sealed
As coverlet's target: signs the rewritten app, then runs the tests.

.PARAMETER Run
The tests' command and its arguments, as a JSON array in Base64, which PowerShell and coverlet hand on whole.
#>
param(
    [string]$Results,
    [switch]$Sealed,
    [string]$Run
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'publish.ps1')
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$build = Join-Path $root 'src' 'Thermi.MacOS' 'bin' 'Release' 'net10.0-macos' 'osx-arm64'
$app = Join-Path $build 'thermi.app'
$bundle = Join-Path $app 'Contents' 'MonoBundle'
$linked = Join-Path $root 'src' 'Thermi.MacOS' 'obj' 'Release' 'net10.0-macos' 'osx-arm64' 'linked'
$measured = 'thermi', 'Thermi.App'

# Ad hoc, keeping what the build's signature says, so the app is sealed whole again.
function Invoke-Seal {
    $said = codesign --force --sign - --timestamp=none --preserve-metadata=entitlements,flags $app 2>&1
    if ($LASTEXITCODE -ne 0) { throw "codesign could not seal $app again: $said" }
}

if ($Sealed) {
    Invoke-Seal
    # The first of the app's processes to end writes coverlet's files, which a process run as root, as a test of a start
    # under sudo, would leave the user's later ones unable to open: one run as the user writes them first.
    & (Join-Path $app 'Contents' 'MacOS' 'thermi') --help | Out-Null
    $program, $arguments = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Run)) | ConvertFrom-Json
    & $program @arguments
    exit $LASTEXITCODE
}

# The mark scripts/macos-app.ps1 refuses to pack, found here on every measured run.
if (-not (Test-Metadata $bundle 'ThermiMeasured' 'thermi.dll')) { throw "$app is not the tests' measured build: build it with -p:ThermiMeasured=true." }

# The bundle's assemblies are the linker's, whose symbols it leaves beside its output alone.
$symbols = foreach ($name in $measured) { Join-Path $bundle "$name.pdb" }
# coverlet hands its target one line of arguments, which .NET splits as Windows does: the script's path is quoted.
$line = "-NoProfile -File `"$PSCommandPath`" -Sealed -Run $Run"
# Each filter is one argument with its option, as check.ps1's: PowerShell off Windows expands one that matches files. A
# build of the CI's names its sources /_/src/..., which coverlet finds nowhere and would skip, and the reports' reader maps.
$options = @($measured | ForEach-Object { "--include=[$_]*" }) + @('--include-test-assembly', '--exclude-assemblies-without-sources', 'None') +
    @('--single-hit', '--format', 'json', '--output', (Join-Path $Results 'Thermi.MacOS.Tests.app.coverage.json'))
try {
    # The linker's output and its symbols, as the build copied them in: a measured run that was stopped left the bundle's
    # rewritten, which coverlet would rewrite again and keep.
    foreach ($name in $measured) {
        Copy-Item (Join-Path $linked "$name.dll") (Join-Path $bundle "$name.dll")
        Copy-Item (Join-Path $linked "$name.pdb") (Join-Path $bundle "$name.pdb")
    }
    dotnet tool restore | Out-Null
    dotnet tool run coverlet (Join-Path $bundle 'thermi.dll') @options --target pwsh --targetargs $line
    $code = $LASTEXITCODE
}
finally {
    Remove-Item $symbols -ErrorAction Ignore
    Invoke-Seal
}
exit $code
