#Requires -Version 7
<#
.SYNOPSIS
Packs thermi for Apple silicon on a Mac, with Xcode and .NET's macos workload: thermi.app with thermi-sensors and
thermi-cli beside thermi in Contents/MacOS, signed and checked, in thermi-<version>-macos-arm64.dmg, beside a link to
/Applications to drag it onto.

.DESCRIPTION
The app is the build of src/Thermi.MacOS; thermi-sensors and thermi-cli are each one self-contained file, as
Contents/MacOS holds code alone: codesign takes any other file there for code, which it cannot sign. Every piece of code in the
bundle is signed before what holds it, as a signature seals what is inside: codesign's --deep signs only what sits where
Apple puts nested code, and .NET's runtime sits in Contents/MonoBundle.

.PARAMETER Version
The build's version, as Directory.Build.props writes it.

.PARAMETER Identity
What codesign signs with: "-", ad hoc, until thermi has a Developer ID, which signs with the hardened runtime, the one
entitlement .NET's JIT needs and a secure timestamp, as notarizing asks (docs/adr/0021-macos.md).

.PARAMETER Output
Where the .dmg goes.
#>
param(
    [string]$Version,
    [string]$Identity = '-',
    [string]$Output = (Join-Path $PSScriptRoot '..' 'artifacts' 'macos')
)

$ErrorActionPreference = 'Stop'
if (-not $IsMacOS) { throw 'thermi.app is packed on a Mac, where Xcode builds it and codesign signs it.' }

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $Version) {
    $Version = @(([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ })[0]
}
New-Item -ItemType Directory -Force $Output | Out-Null
$Output = (Resolve-Path $Output).Path
$stage = Join-Path $root 'artifacts' 'macos-build' $Version
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
$image = New-Item -ItemType Directory -Force (Join-Path $stage 'image')
$app = Join-Path $image 'thermi.app'
$programs = Join-Path $app 'Contents' 'MacOS'
$locked = @('--locked-mode', '--nologo', '-v', 'quiet')

function Invoke-Native([string]$What, [scriptblock]$Run) {
    & $Run
    if ($LASTEXITCODE -ne 0) { throw "$What failed with $LASTEXITCODE." }
}

function Build-App {
    $project = Join-Path $root 'src' 'Thermi.MacOS'
    Invoke-Native 'Restoring Thermi.MacOS' { dotnet restore $project @locked }
    Invoke-Native 'Building thermi.app' { dotnet build $project -c Release --no-restore --nologo -v quiet "-p:Version=$Version" }
    $built = Join-Path $project 'bin' 'Release' 'net10.0-macos' 'osx-arm64' 'thermi.app'
    # ditto keeps the bundle's links, modes and extended attributes, which cp does not all keep.
    Invoke-Native 'Copying thermi.app' { ditto $built $app }
}

# Restored apart, with the processor and self-contained, as a publish's own restore would rewrite the lock files.
function Publish-Helpers {
    $properties = "-p:Version=$Version", '-p:PublishSingleFile=true', '-p:DebugType=none', '-p:PublishDocumentationFile=false',
        '-p:PublishReferencesDocumentationFiles=false'
    foreach ($project in 'Thermi.Sensors.MacOS', 'Thermi.MacOS.Cli') {
        $path = Join-Path $root 'src' $project
        $published = Join-Path $stage $project
        Invoke-Native "Restoring $project" { dotnet restore $path @locked -p:SelfContained=true }
        Invoke-Native "Publishing $project" {
            dotnet publish $path -c Release -r osx-arm64 --self-contained --no-restore -o $published --nologo -v quiet @properties
        }
        foreach ($file in Get-ChildItem $published -File) {
            if (-not (Test-MachO $file.FullName)) { throw "$project published $($file.Name), which is no code for Contents/MacOS." }
            $into = Join-Path $programs $file.Name
            # Both helpers carry the same runtime's files, which one copy serves; a file of the same name that differs
            # would leave one of them with the other's.
            if ((Test-Path $into) -and (Get-FileHash $into).Hash -ne (Get-FileHash $file.FullName).Hash) {
                throw "$project's $($file.Name) differs from the one already in Contents/MacOS."
            }
            Copy-Item $file.FullName $into -Force
        }
    }
    # Exactly the three programs: anything else there would be signed and shipped as thermi's code.
    $held = @(Get-ChildItem $programs | ForEach-Object Name)
    if (Compare-Object @('thermi', 'thermi-sensors', 'thermi-cli') $held) { throw "thermi.app's Contents/MacOS holds $($held -join ', ')." }
}

function Test-MachO([string]$Path) {
    $head = [byte[]]::new(4)
    $stream = [IO.File]::OpenRead($Path)
    try { $read = $stream.Read($head, 0, 4) } finally { $stream.Dispose() }
    # A 64-bit, a 32-bit or a universal Mach-O, of 32-bit or 64-bit offsets, as its first bytes are on disk.
    $read -eq 4 -and [Convert]::ToHexString($head) -in 'CFFAEDFE', 'CEFAEDFE', 'CAFEBABE', 'CAFEBABF'
}

function Invoke-Sign([string]$Path, [switch]$Program) {
    $options = @('--force', '--sign', $Identity)
    if ($Identity -eq '-') { $options += '--timestamp=none' }
    else {
        $options += '--timestamp', '--options', 'runtime'
        if ($Program) { $options += '--entitlements', $entitlements }
    }
    Invoke-Native "Signing $Path" { codesign @options $Path }
}

# Inside out: a longer path is never what holds a shorter one, so each piece is signed before what seals it, and the
# bundle, with thermi, last.
function Invoke-SignApp {
    $main = Join-Path $programs 'thermi'
    $bundles = '.framework', '.bundle', '.app', '.appex', '.xpc'
    $nested = Get-ChildItem (Join-Path $app 'Contents') -Recurse |
        Where-Object { -not $_.LinkType -and $_.FullName -ne $main } |
        Where-Object { if ($_.PSIsContainer) { $_.Extension -in $bundles } else { Test-MachO $_.FullName } } |
        Sort-Object { $_.FullName.Length } -Descending
    foreach ($item in $nested) { Invoke-Sign $item.FullName -Program:((Split-Path $item.FullName) -eq $programs) }
    Invoke-Sign $app -Program
    Invoke-Native 'Checking thermi.app''s signature' { codesign --verify --deep --strict --verbose=2 $app }
}

function New-Image([string]$Dmg) {
    Invoke-Native 'Linking /Applications' { ln -s /Applications (Join-Path $image 'Applications') }
    Remove-Item $Dmg -Force -ErrorAction SilentlyContinue
    # hdiutil fails now and then with "Resource busy" while the Mac indexes the folder it reads; again it passes.
    foreach ($try in 1..3) {
        hdiutil create -volname thermi -srcfolder $image -format UDZO -ov $Dmg
        if ($LASTEXITCODE -eq 0) { break }
        if ($try -eq 3) { throw "hdiutil could not make $Dmg." }
        Start-Sleep -Seconds 5
    }
    if ($Identity -ne '-') { Invoke-Native "Signing $Dmg" { codesign --force --sign $Identity --timestamp $Dmg } }
}

# What .NET's runtime needs under the hardened runtime: its JIT writes code into memory it maps.
$entitlements = Join-Path $stage 'thermi.entitlements'
[IO.File]::WriteAllText($entitlements, @'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>com.apple.security.cs.allow-jit</key>
	<true/>
</dict>
</plist>
'@)

Build-App
Publish-Helpers
Invoke-SignApp
$dmg = Join-Path $Output "thermi-$Version-macos-arm64.dmg"
New-Image $dmg
Write-Host "Packed thermi $Version into $dmg"
