<#
.SYNOPSIS
Readies a preview's or a release's files for GitHub (.github/workflows/preview.yml): names GitHub keeps as they are,
the source of each LGPL library inside (scripts/lgpl-sources.ps1), SHA256SUMS over them, and the release notes, a table
of each system's files and the command that installs them.

.PARAMETER Folder
The MSIs, the .deb and .rpm packages, the tarballs, and the Mac's .dmg with its app zipped, as the workflow's jobs built
them.

.PARAMETER Tag
The release's tag, v<version>.

.PARAMETER Commit
The commit the files were built from.

.PARAMETER Repository
owner/name on GitHub, which the files' links point into.

.PARAMETER Notes
Where the notes go.

.PARAMETER Stable
A release rather than a preview: each file also under its name with no version, which a link to
/releases/latest/download/<name> finds whatever the version.

.PARAMETER Signed
The Windows files were signed on Living (docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md).

.PARAMETER MacSigned
The Mac's app was signed with thermi's Developer ID and notarized (scripts/macos-app.ps1).

.PARAMETER Updates
The systems whose files were built for their update channel, as "Windows, macOS", which a release's notes name
(docs/adr/0041-each-platform-releases-on-its-own.md).
#>
param(
    [Parameter(Mandatory)][string]$Folder,
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$Commit,
    [Parameter(Mandatory)][string]$Repository,
    [Parameter(Mandatory)][string]$Notes,
    [switch]$Stable,
    [switch]$Signed,
    [switch]$MacSigned,
    [string]$Updates
)

$ErrorActionPreference = 'Stop'
$version = $Tag.Substring(1)

# apt and dnf sort a preview's "~" before the release, but GitHub renames an asset with one, so the files take the tag's "-".
Get-ChildItem $Folder -File | Where-Object { $_.Name.Contains('~') } | ForEach-Object { Rename-Item $_.FullName $_.Name.Replace('~', '-') }
$files = @(Get-ChildItem $Folder -File | Where-Object { $_.Name -match '\.(msi|deb|rpm|tar\.gz|dmg|zip)$' } | Sort-Object Name)
if ($Stable -and -not $MacSigned) { throw 'A release''s Mac app goes out notarized: give -MacSigned.' }

function Find-File([string]$Pattern) {
    $found = @($files | Where-Object { $_.Name -match $Pattern })
    if ($found.Count -ne 1) { throw "$Folder holds $($found.Count) files like $Pattern, not 1." }
    $found[0].Name
}

function Get-Link([string]$Name, [string]$Text = $Name) { "[$Text](https://github.com/$Repository/releases/download/$Tag/$Name)" }

$msi = @{}
foreach ($processor in 'x64', 'arm64') {
    $msi[$processor] = Find-File "-$processor\.msi$"
    $msi["$processor-user"] = Find-File "-$processor-user\.msi$"
}
# A desktop's one file, thermi, which holds the service too; thermi-sensors alone is a box's with no screen.
$deb = @{ sensors = Find-File '^thermi-sensors_.*_amd64\.deb$'; thermi = Find-File '^thermi_.*_amd64\.deb$' }
$debArm = @{ thermi = Find-File '^thermi_.*_arm64\.deb$' }
$rpm = @{ sensors = Find-File '^thermi-sensors-.*\.x86_64\.rpm$'; thermi = Find-File '^thermi-[0-9].*\.x86_64\.rpm$' }
$rpmArm = @{ thermi = Find-File '^thermi-[0-9].*\.aarch64\.rpm$' }
$tarball = @{ x64 = Find-File '-linux-x64\.tar\.gz$'; arm64 = Find-File '-linux-arm64\.tar\.gz$' }
$dmg = Find-File '-macos-arm64\.dmg$'
[void](Find-File '-macos-arm64\.zip$')

# The version and an rpm's release number out of each name: thermi-1.2.3-x64.msi, thermi_1.2.3_amd64.deb and
# thermi-1.2.3-1.x86_64.rpm are thermi-x64.msi, thermi_amd64.deb and thermi.x86_64.rpm.
if ($Stable) {
    $versioned = "[-_]$([regex]::Escape($version))(-\d+)?"
    $files = @($files) + @(foreach ($file in $files) {
            $bare = $file.Name -replace $versioned, ''
            if ($bare -eq $file.Name) { throw "$($file.Name) does not name version $version." }
            Copy-Item $file.FullName (Join-Path $Folder $bare) -PassThru
        })
}

# The source of each LGPL library inside, which goes up with the release's files, as that license asks.
$sources = @(& (Join-Path $PSScriptRoot 'lgpl-sources.ps1') -Out $Folder -Repository $Repository)
$files = @($files) + @(Get-ChildItem $Folder -Filter '*-source.tar.gz')

$sums = foreach ($file in $files) { "$((Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($file.Name)" }
[IO.File]::WriteAllText((Join-Path $Folder 'SHA256SUMS'), ($sums -join "`n") + "`n")

$short = $Commit.Substring(0, 7)
$built = "Built from [``$short``](https://github.com/$Repository/commit/$Commit)"
$lines = @(
    if ($Stable) {
        $updating = $Updates ? "it updates itself on $Updates" : 'it does not update itself yet'
        '> [!NOTE]'; "> $built, $($Signed ? 'signed' : 'unsigned for now'), and $updating."
    }
    else { '> [!WARNING]'; "> **Preview build, not for production.** $built, $($Signed ? 'signed' : 'unsigned'), and it never updates itself." }
    ''
    '| System | Files | Install |'
    '| --- | --- | --- |'
    "| 🪟 Windows | $(Get-Link $msi.x64 'x64') · $(Get-Link $msi.arm64 'Arm64') | Run the ``.msi``. " +
    $(if (-not $Signed) { 'SmartScreen warns, as it is unsigned for now: **More info → Run anyway**. ' }) +
    "Without admin rights: $(Get-Link $msi['x64-user'] 'x64') · $(Get-Link $msi['arm64-user'] 'Arm64') for you alone. |"
    "| 🐧 Ubuntu 24.04+, Debian 13 | $(Get-Link $deb.thermi 'amd64') · $(Get-Link $debArm.thermi 'arm64') | " +
    "Open ``$($deb.thermi)``, the one file a desktop needs, or ``sudo apt install ./$($deb.thermi)``. " +
    "For a box with no screen, ``$($deb.sensors)`` alone. |"
    "| 🎩 Fedora | $(Get-Link $rpm.thermi 'x86_64') · $(Get-Link $rpmArm.thermi 'aarch64') | " +
    "Open ``$($rpm.thermi)``, or ``sudo dnf install ./$($rpm.thermi)``. For a box with no screen, ``$($rpm.sensors)`` alone. |"
    "| 🏔️ Arch | $(Get-Link $tarball.x64 'x86_64') · $(Get-Link $tarball.arm64 'aarch64') | Below: the AUR's ``thermi-bin`` takes signed releases only. |"
    if ($MacSigned) {
        # Opened from the .dmg itself, thermi registers nothing to start at login.
        "| 🍎 macOS 15+, Apple silicon | $(Get-Link $dmg 'arm64') | Open the ``.dmg``, drag thermi to Applications, " +
        'and open thermi from Applications, not from the `.dmg` window. |'
    }
    else {
        # Gatekeeper opens a downloaded app signed ad hoc only once the person allows it: taking the download's quarantine
        # off is one command, where macOS 15's settings take a refused open, an administrator's password and a second open.
        # Only before the first open: once Gatekeeper has refused the app, macOS keeps the bundle from changes, and holds its
        # next starts while the refusal's dialog is open. Opened from the .dmg itself, thermi registers nothing to start at
        # login.
        "| 🍎 macOS 15+, Apple silicon | $(Get-Link $dmg 'arm64') | Open the ``.dmg``, drag thermi to Applications and, " +
        'before you first open it, run `xattr -dr com.apple.quarantine /Applications/thermi.app` in Terminal, as it is unsigned for now. ' +
        'Then open thermi from Applications, not from the `.dmg` window. If macOS already refused it, choose ' +
        '**System Settings → Privacy & Security → Open Anyway**, or close its dialog, delete thermi and drag it to Applications again. |'
    }
    ''
    'On Arm64, take the same files with `arm64` or `aarch64` in their names. ' +
    'Check a download against `SHA256SUMS` with `sha256sum -c SHA256SUMS --ignore-missing`, ' +
    'on a Mac `shasum -a 256 -c SHA256SUMS --ignore-missing`.'
    ''
    "What thermi connects to, and how its releases are to be signed: the [code signing policy](https://github.com/$Repository#code-signing-policy)."
    ''
    $sources
    ''
    # The tarball's post-install scripts are the packages' own before linux-packages.ps1 writes a repository in: on Arch they
    # add none, as the key each source names is not there, which only a .deb or an .rpm installs.
    '<details><summary>Arch, from the tarball</summary>'
    ''
    'pacman does not track these files: remove them by hand, as installing `thermi-bin` over them later needs `--overwrite`.'
    ''
    '```sh'
    "tar -xzf $($tarball.x64)"
    'sudo pacman -Syu --needed gtk4 webkitgtk-6.0 gtk4-layer-shell pango cairo glib2 icu openssl-3'
    "sudo cp -rP --preserve=mode,links thermi-$version/thermi-sensors/. thermi-$version/thermi/. /"
    "sudo sh thermi-$version/packaging/Thermi.Sensors.Linux/postinstall.sh 1"
    "sudo sh thermi-$version/packaging/Thermi.Linux/postinstall.sh 1"
    '```'
    ''
    '</details>'
)
[IO.File]::WriteAllText($Notes, ($lines -join "`n") + "`n")
