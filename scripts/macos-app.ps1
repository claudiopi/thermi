#Requires -Version 7
<#
.SYNOPSIS
Packs thermi for Apple silicon on a Mac, with Xcode and .NET's macos workload: thermi.app with thermi-sensors and
thermi-cli beside thermi in Contents/MacOS, signed and checked, in thermi-<version>-macos-arm64.dmg, beside a link to
/Applications to drag it onto; and the same app in thermi-<version>-macos-arm64.zip, as an update carries it, with a tap
of the build's own in tap/, whose cask installs that zip.

.DESCRIPTION
The app is the build of src/Thermi.MacOS; thermi-sensors and thermi-cli are each one self-contained file, as
Contents/MacOS holds code alone: codesign takes any other file there for code, which it cannot sign. Every piece of code in the
bundle is signed before what holds it, as a signature seals what is inside: codesign's --deep signs only what sits where
Apple puts nested code, and .NET's runtime sits in Contents/MonoBundle.

The .dmg's window is laid out by Finder, driven through osascript, and its volume's icon marked with SetFile: in a
signed-in session whose terminal may control Finder, as the CI's runner is. Over SSH Finder refuses, and the .dmg opens
a plain window, with a warning; on the CI, where CI is true, that fails the build.

With -DeveloperId, the app and the .dmg are signed with thermi's Developer ID and notarized, each ticket stapled, and
Gatekeeper must accept both: the app is sent to Apple's notary service first, so the .dmg and the zip hold it stapled, then
the .dmg (scripts/macos-signing.ps1).

.PARAMETER Version
The build's version, as Directory.Build.props writes it.

.PARAMETER Identity
What codesign signs with: "-", ad hoc, or a Developer ID in the person's keychain, which signs with the hardened runtime,
the one entitlement .NET's JIT needs and a secure timestamp, as notarizing asks (docs/adr/0021-macos.md), and notarizes
nothing.

.PARAMETER DeveloperId
Signs with the Developer ID in the environment's secrets, which scripts/macos-signing.ps1 names, and notarizes, in place
of -Identity.

.PARAMETER UpdatesFrom
The update channels' address a release build checks, as scripts/publish.ps1's; with -DeveloperId alone, as the build then
takes only apps of the Developer ID's team, which it names as ThermiUpdatesTeam (docs/adr/0036-mac-updates-that-go-back.md).

.PARAMETER UpdatesKeys
The folder with the channels' public keys, release.pub.pem and backup.pub.pem.

.PARAMETER TellsReleases
A build that asks GitHub for thermi's latest release, as scripts/publish.ps1's: the workflows' that build a release alone.

.PARAMETER Output
Where the .dmg, the zip and the tap go.
#>
param(
    [string]$Version,
    [string]$Identity = '-',
    [switch]$DeveloperId,
    [string]$UpdatesFrom,
    [string]$UpdatesKeys,
    [switch]$TellsReleases,
    [string]$Output = (Join-Path $PSScriptRoot '..' 'artifacts' 'macos')
)

$ErrorActionPreference = 'Stop'
if (-not $IsMacOS) { throw 'thermi.app is packed on a Mac, where Xcode builds it and codesign signs it.' }
. (Join-Path $PSScriptRoot 'macos-signing.ps1')
. (Join-Path $PSScriptRoot 'publish.ps1')

# Taken before anything builds, so no program the build runs reads them.
$secrets = if ($DeveloperId) { Read-SigningSecrets }
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $Version) {
    $Version = @(([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ })[0]
}
$metadata = @()
if ($UpdatesFrom) {
    if (-not $DeveloperId) { throw 'A build that updates itself takes only apps of its Developer ID''s team: give -DeveloperId.' }
    if (-not $UpdatesKeys) { throw 'A build that checks for updates needs the folder with the channel''s public keys.' }
    $metadata = "-p:ThermiUpdatesFrom=$UpdatesFrom", "-p:ThermiUpdatesKey=$(Get-PublicKey $UpdatesKeys release.pub.pem)",
        "-p:ThermiUpdatesBackupKey=$(Get-PublicKey $UpdatesKeys backup.pub.pem)", "-p:ThermiUpdatesTeam=$($secrets.APPLE_TEAM_ID)"
}
if ($TellsReleases) { $metadata += '-p:ThermiTellsReleases=true' }
New-Item -ItemType Directory -Force $Output | Out-Null
$Output = (Resolve-Path $Output).Path
$stage = Join-Path $root 'artifacts' 'macos-build' $Version
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
$image = New-Item -ItemType Directory -Force (Join-Path $stage 'image')
$app = Join-Path $image 'thermi.app'
$programs = Join-Path $app 'Contents' 'MacOS'
$locked = @('--locked-mode', '--nologo', '-v', 'quiet')

function Build-App {
    $project = Join-Path $root 'src' 'Thermi.MacOS'
    $built = Join-Path $project 'bin' 'Release' 'net10.0-macos' 'osx-arm64' 'thermi.app'
    # Built whole again: a measured run of the tests that was stopped leaves its rewritten code in the bundle
    # (scripts/macos-coverage.ps1), which an incremental build would keep.
    Remove-Item $built -Recurse -Force -ErrorAction Ignore
    Invoke-Native 'Restoring Thermi.MacOS' { dotnet restore $project @locked }
    Invoke-Native 'Building thermi.app' { dotnet build $project -c Release --no-restore --nologo -v quiet "-p:Version=$Version" @metadata }
    # ditto keeps the bundle's links, modes and extended attributes, which cp does not all keep.
    Invoke-Native 'Copying thermi.app' { ditto $built $app }
    # What ships is never the tests' measured build, by its metadata, nor holds what their measured runs put in the bundle:
    # the symbols, and coverlet's tracker in thermi and Thermi.App, the two it rewrites.
    $bundle = Join-Path $app 'Contents' 'MonoBundle'
    if (Test-Metadata $bundle 'ThermiMeasured' 'thermi.dll') { throw 'thermi.app is the tests'' measured build (ThermiMeasured), so it never ships.' }
    $measured = @(Get-ChildItem $bundle -Filter '*.pdb') + @(Get-Item (Join-Path $bundle 'thermi.dll'), (Join-Path $bundle 'Thermi.App.dll') |
            Where-Object { Select-String -LiteralPath $_.FullName -Pattern 'Coverlet.Core.Instrumentation' -SimpleMatch -Quiet })
    if ($measured) { throw "thermi.app holds what a measured run of the tests put in it: $($measured.Name -join ', ')." }
    # thermi's license and the notices of what ships, with each license's text, inside the bundle, which seals them, as
    # Windows' and Linux's packages carry them beside the programs (scripts/publish.ps1).
    foreach ($file in $NoticeFiles) { Copy-Item (Join-Path $root $file) (Join-Path $app 'Contents' 'Resources' $file) }
}

# Restored apart, with the processor and self-contained, as a publish's own restore would rewrite the lock files.
function Publish-Helpers {
    $properties = "-p:Version=$Version", '-p:PublishSingleFile=true', '-p:DebugType=none', '-p:PublishDocumentationFile=false',
        '-p:PublishReferencesDocumentationFiles=false'
    $properties += $metadata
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
    if ($signing) {
        # The team the updater of a release build takes apps of, which must be the app's own.
        $said = (codesign -dv $app 2>&1) -join "`n"
        if ($said -notmatch "(?m)^TeamIdentifier=$($signing.Team)$") { throw "thermi.app is not signed by team $($signing.Team): $said" }
        $zip = Join-Path $stage 'thermi-notarize.zip'
        Invoke-Native "Zipping $app for the notary service" { ditto -c -k --keepParent $app $zip }
        Invoke-Notarize $zip $signing.Notary
        Invoke-Staple $app
        Remove-Item $zip
    }
}

# hdiutil fails now and then with "Resource busy" while the Mac indexes what it reads, and Finder's scripting times out
# while it starts; again each passes.
function Invoke-Retried([string]$What, [scriptblock]$Run) {
    foreach ($try in 1..3) {
        & $Run
        if ($LASTEXITCODE -eq 0) { return }
        if ($try -eq 3) { throw "$What failed with $LASTEXITCODE." }
        Start-Sleep -Seconds 5
    }
}

# The window a person sees on opening the .dmg, as the background's arrow and ProgramIconTests place it: thermi.app at
# (170, 190) and Applications at (470, 190), in a window of 640 by 400 points with no toolbar, sidebar or status bar, below
# its title bar. Finder alone writes that into the volume's .DS_Store, as create-dmg has it do, so the image is made
# writable, laid out, then compressed.
$layout = @'
on run argv
    tell application "Finder"
        tell disk (item 1 of argv)
            open
            set current view of container window to icon view
            set toolbar visible of container window to false
            set statusbar visible of container window to false
            set the bounds of container window to {200, 120, 840, 548}
            set viewOptions to the icon view options of container window
            set arrangement of viewOptions to not arranged
            set icon size of viewOptions to 128
            set text size of viewOptions to 13
            set background picture of viewOptions to file ".background:background.tiff"
            set position of item "thermi.app" of container window to {170, 190}
            set position of item "Applications" of container window to {470, 190}
            close
            open
            update without registering applications
            delay 2
            close
        end tell
    end tell
end run
'@

function Set-Layout([string]$Mounted) {
    $script = Join-Path $stage 'layout.applescript'
    [IO.File]::WriteAllText($script, $layout)
    Invoke-Retried 'Laying out the .dmg''s window' { osascript $script (Split-Path $Mounted -Leaf) }
    foreach ($try in 1..40) { if (Test-Path (Join-Path $Mounted '.DS_Store')) { break }; Start-Sleep -Milliseconds 500 }
    if (-not (Test-Path (Join-Path $Mounted '.DS_Store'))) { throw 'Finder wrote no .DS_Store for the .dmg''s window.' }
}

function Set-Look([string]$Mounted) {
    try { Set-Layout $Mounted }
    catch {
        # Over SSH, Finder refuses to be driven (-1743): a person's build still packs, with a plain window; the CI's never.
        if ($env:CI -eq 'true') { throw }
        Write-Warning "The .dmg opens a plain window, as Finder could not lay it out: $_"
    }
    # The volume shows thermi's icon, its .VolumeIcon.icns, once its root says it has a custom icon. Both are set on the
    # mounted volume, as hdiutil leaves a .VolumeIcon.icns of its source folder out, and after the layout, as Finder
    # rewrites the root's flags when it saves the window.
    Copy-Item (Join-Path $root 'src' 'Thermi.MacOS' 'thermi.icns') (Join-Path $Mounted '.VolumeIcon.icns')
    Invoke-Native 'Marking the volume''s icon' { SetFile -c icnC (Join-Path $Mounted '.VolumeIcon.icns') }
    Invoke-Native 'Marking the volume''s icon' { SetFile -a C $Mounted }
    Remove-Item (Join-Path $Mounted '.fseventsd') -Recurse -Force -ErrorAction SilentlyContinue
    sync
}

# The processes that have the image's disk open, or a file on its volume while mounted, as "mds (412)". Only root sees
# the system's own, which the CI's runner asks sudo for; elsewhere the person's own alone.
function Get-ImageHolder([string]$Device, [string]$Mounted) {
    $disk = Split-Path $Device -Leaf
    $where = @([IO.Directory]::GetFiles('/dev') | Where-Object { (Split-Path $_ -Leaf) -match "^r?$disk(s\d+)*$" })
    if (Test-Path $Mounted) { $where += '+D', $Mounted }
    sudo -n true 2>$null
    $said = if ($LASTEXITCODE -eq 0) { sudo -n lsof -F pc @where 2>$null } else { lsof -F pc @where 2>$null }
    $held = foreach ($line in $said) {
        if ($line -match '^p(\d+)$') { $process = $Matches[1] }
        elseif ($line -match '^c(.+)$') { "$($Matches[1]) ($process)" }
    }
    @($held | Select-Object -Unique)
}

# hdiutil detach unmounts the volume, then ejects its disk, which fails with "Resource busy" while a process still has the
# disk open, the volume by then gone. macOS's storagekitd, which looks over each disk that comes or changes, holds the raw
# disk for a second or two now and then, as the CI's runner showed. So the disk is detached by its device, never its mount
# point, again once what held it lets go, and what still holds it is named.
function Dismount-Image([string]$Device, [string]$Mounted) {
    $held = @()
    foreach ($try in 1..3) {
        hdiutil detach $Device
        if ($LASTEXITCODE -eq 0) { return }
        $held = Get-ImageHolder $Device $Mounted
        Write-Host "$Device is held by $(if ($held) { $held -join ', ' } else { 'no process this user sees' })."
        foreach ($wait in 1..20) {
            Start-Sleep -Milliseconds 500
            if (-not (Get-ImageHolder $Device $Mounted)) { break }
        }
    }
    throw "Ejecting $Device failed: it is held by $(if ($held) { $held -join ', ' } else { 'no process this user sees' })."
}

function New-Image([string]$Dmg) {
    Invoke-Native 'Linking /Applications' { ln -s /Applications (Join-Path $image 'Applications') }
    $art = Join-Path $root 'src' 'Thermi.MacOS'
    $background = New-Item -ItemType Directory -Force (Join-Path $image '.background')
    # One picture of both sizes, which Finder draws sharp on a Retina screen.
    Invoke-Native 'Joining the background' {
        $sizes = (Join-Path $art 'Dmg' 'background.png'), (Join-Path $art 'Dmg' 'background@2x.png')
        tiffutil -cathidpicheck @sizes -out (Join-Path $background 'background.tiff')
    }
    $writable = Join-Path $stage 'thermi-rw.dmg'
    # Room for the .DS_Store Finder writes.
    $megabytes = [int]((du -sm $image) -split '\s+')[0] + 32
    Invoke-Retried "Making $writable" { hdiutil create -volname thermi -srcfolder $image -fs HFS+ -format UDRW -size "${megabytes}m" -ov $writable }
    $attached = hdiutil attach -readwrite -noverify -noautoopen $writable
    if ($LASTEXITCODE -ne 0) { throw "hdiutil could not attach $writable." }
    $mounted = [regex]::Match(($attached -join "`n"), '/Volumes/.+$', 'Multiline').Value.Trim()
    $device = [regex]::Match(($attached -join "`n"), '^/dev/disk\d+', 'Multiline').Value
    try { Set-Look $mounted }
    finally { Dismount-Image $device $mounted }
    Remove-Item $Dmg -Force -ErrorAction SilentlyContinue
    # LZMA, which macOS reads since 10.15, makes the .dmg smaller than zlib does.
    Invoke-Retried "Compressing $Dmg" { hdiutil convert $writable -format ULMO -o $Dmg -ov }
    if ($Identity -ne '-') { Invoke-Native "Signing $Dmg" { codesign --force --sign $Identity --timestamp $Dmg } }
}

# The .dmg file shows thermi's icon in the Finder of the Mac that built it, from a resource fork, which a signature and a
# ticket inside the image leave alone. A download carries the file's bytes alone, so a browser's copy shows the generic
# disk image's icon, as every app's .dmg does; the volume shows thermi's once opened.
$fileIcon = @'
function run(argv) {
    ObjC.import('AppKit');
    const image = $.NSImage.alloc.initWithContentsOfFile(argv[0]);
    return $.NSWorkspace.sharedWorkspace.setIconForFileOptions(image, argv[1], 0);
}
'@

function Set-FileIcon([string]$Path) {
    $said = "$(osascript -l JavaScript -e $fileIcon (Join-Path $root 'src' 'Thermi.MacOS' 'thermi.icns') $Path)".Trim()
    if ($LASTEXITCODE -ne 0 -or $said -ne 'true') { throw "The Finder could not give $Path thermi's icon: $said." }
}

# What .NET's runtime needs under the hardened runtime: its JIT writes code into memory it maps. With LF alone, as the
# checkout gives this script CRLF and the kernel's reader of entitlements refuses a CR.
$jit = @'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>com.apple.security.cs.allow-jit</key>
	<true/>
</dict>
</plist>
'@
$entitlements = Join-Path $stage 'thermi.entitlements'
[IO.File]::WriteAllText($entitlements, ($jit -replace "`r", ''))

# The app zipped as an update and the cask carry it, with ditto, which keeps its modes and leaves out the resource forks
# and extended attributes a zip would hold as files of their own, inside the sealed bundle. Beside it, a tap of the
# build's own whose cask installs that zip, as thermi's tap's installs the release's.
function New-Zip([string]$Zip) {
    Remove-Item $Zip -Force -ErrorAction SilentlyContinue
    Invoke-Native "Zipping $app" { ditto -c -k --norsrc --noextattr --keepParent $app $Zip }
    $tap = Join-Path $Output 'tap'
    Invoke-Native 'Writing the cask' {
        pwsh -NoProfile -File (Join-Path $PSScriptRoot 'updates.ps1') cask --version $Version --app $Zip --url ([Uri]::new($Zip).AbsoluteUri) --tap $tap
    }
}

$signing = $null
$dmg = Join-Path $Output "thermi-$Version-macos-arm64.dmg"
try {
    Build-App
    Publish-Helpers
    # The certificate comes into a keychain only once the build is done.
    if ($DeveloperId) {
        $signing = Import-DeveloperId $secrets
        $Identity = $signing.Identity
    }
    Invoke-SignApp
    New-Image $dmg
    if ($signing) {
        Invoke-Notarize $dmg $signing.Notary
        Invoke-Staple $dmg
        Test-Gatekeeper $app $dmg
    }
    Set-FileIcon $dmg
}
finally { if ($DeveloperId) { Remove-DeveloperId } }
New-Zip (Join-Path $Output "thermi-$Version-macos-arm64.zip")
$how = if ($signing) { 'signed with the Developer ID and notarized' } elseif ($Identity -eq '-') { 'signed ad hoc' } else { "signed by $Identity" }
Write-Host "Packed thermi $Version, $how, into $dmg, $([Math]::Round((Get-Item $dmg).Length / 1MB)) MB, and its zip and cask beside it"
