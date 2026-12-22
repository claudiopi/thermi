<#
.SYNOPSIS
Packs thermi's Linux packages from one build per processor, on Linux: thermi-sensors and thermi, as .deb and .rpm for
amd64 and arm64, the build's tarball for each, and the AUR's PKGBUILD that installs the same files from it.

.DESCRIPTION
Each processor's build is one trimmed dotnet publish of thermi, which brings the service with it, self-contained, so a PC needs no .NET,
staged as the packages install it: thermi-sensors' tree, with thermi-cli and the service's units, user and rule from
src/Thermi.Sensors.Linux/Packaging; thermi's, with the overlay's launcher, its user unit and launcher's entry from
src/Thermi.Linux/Packaging, the icons of src/Thermi.Windows/thermi.ico, the GNOME Shell extension of src/Thermi.Gnome, and
thermi's Vulkan layer, which the publish builds with a C compiler for each processor the package holds, and its manifests.
The tarball, thermi-<version>-linux-<processor>.tar.gz, is both trees and, in packaging/, each package's nfpm.yaml and
scripts, and the .deb's AppArmor profile; nfpm (scripts/nfpm.ps1) packs each package from it with them, and signs the .rpm, which dnf checks
(docs/adr/0019-linux.md). The .deb's and the .rpm's thermi hold both trees, a desktop's one file, and thermi-sensors
the service's alone (docs/adr/0023-one-linux-package-for-the-desktop.md); the AUR's thermi-bin needs thermi-sensors-bin.
A rollback packs a tarball again with the packaging it holds, as that version shipped.

.PARAMETER Version
The build's version, as Directory.Build.props writes it; a beta's "-beta.<n>" packs as "~beta.<n>", which sorts before
the release in apt and dnf. pacman has no such sort, and the AUR takes only releases, so a beta writes no PKGBUILD.

.PARAMETER PackageVersion
The packages' version when it is not the build's, as a rollback's, which offers the build before under a higher number.

.PARAMETER From
A folder with a build's tarballs, which are packed again at PackageVersion instead of building: a rollback's, or a
release's as served, whose PKGBUILD a run again of the release pushes to the AUR.

.PARAMETER Key
The OpenPGP secret key, armored, that thermi's repository is signed with: it signs the .rpm, and its public half goes in
the packages, which add the repository with it. Without one, the build makes a key of its own in <Output>/key, and the
levers (scripts/updates.ps1) given its packages sign with it.

.PARAMETER UpdatesFrom
Where the update channels are served, ending in /v1/, as the Windows build's -UpdatesFrom: the repositories are under
its linux/. Without one, the repository the packages add is the one scripts/updates.ps1 serve answers on this PC.

.PARAMETER TellsReleases
A build that asks GitHub for thermi's latest release, as scripts/publish.ps1's: the workflows' that build a release alone. Packing
again From tarballs builds nothing, so it keeps what their build was.

.PARAMETER NoRepository
Packages that add no repository, for a preview a person installs by hand: their updates come from no channel, and the
AUR's PKGBUILD takes the tarballs beside it. A repository of 127.0.0.1 would fail every apt update on a PC that serves none.

.PARAMETER Channel
The channel the packages' repository follows until a person changes it in its file: stable, as for every package a
channel offers, beta's too, which promote offers on stable as they are.

.PARAMETER Output
Where the packages go: artifacts/linux, where the Linux tests install them from.
#>
param(
    [string]$Version,
    [string]$PackageVersion,
    [string]$From,
    [string]$Key,
    [string]$UpdatesFrom = 'http://127.0.0.1:8765/v1/',
    [switch]$TellsReleases,
    [switch]$NoRepository,
    [ValidateSet('stable', 'beta')]
    [string]$Channel = 'stable',
    [string]$Output = (Join-Path $PSScriptRoot '..' 'artifacts' 'linux')
)

$ErrorActionPreference = 'Stop'
if (-not $IsLinux) { throw 'The Linux packages are packed on Linux, where their file modes and links are.' }
. (Join-Path $PSScriptRoot 'nfpm.ps1')
. (Join-Path $PSScriptRoot 'gpg.ps1')

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $Version) {
    $Version = @(([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ })[0]
}
if (-not $PackageVersion) { $PackageVersion = $Version.Replace('-', '~') }
New-Item -ItemType Directory -Force $Output | Out-Null
$Output = (Resolve-Path $Output).Path
if (-not $Key) { $Key = New-RepositoryKey (Join-Path $Output 'key') "thermi, a build's own" }
$nfpm = Get-Nfpm
$processors = [ordered]@{ 'x64' = 'amd64'; 'arm64' = 'arm64' }
$stages = Join-Path $root 'artifacts' 'linux-build' $PackageVersion

$packages = @{ Name = 'thermi-sensors'; Project = 'Thermi.Sensors.Linux' }, @{ Name = 'thermi'; Project = 'Thermi.Linux' }

# A file of the package with its text as Linux reads it, LF line endings, and its mode.
function Write-Text([string]$Text, [string]$Path, [string]$Mode = '644') {
    New-Item -ItemType Directory -Force (Split-Path $Path) | Out-Null
    [IO.File]::WriteAllText($Path, ($Text -replace "`r`n", "`n"))
    chmod $Mode $Path
}

function Copy-Text([string]$From, [string]$To, [string]$Mode = '644') { Write-Text (Get-Content $From -Raw) $To $Mode }

function Publish-Build([string]$Rid, [string]$Lib) {
    $told = @(if ($TellsReleases) { '-p:ThermiTellsReleases=true' })
    # One trimmed publish of thermi, which brings thermi-sensors, so both share the one runtime they use
    # (docs/adr/0048-the-linux-packages-carry-only-the-runtime-thermi-uses.md). The packages' versions as the lock files
    # hold them, as the Windows build's are.
    $project = Join-Path $root 'src' 'Thermi.Linux'
    dotnet restore $project --locked-mode -p:SelfContained=true --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Restoring thermi failed." }
    dotnet publish $project -c Release -r $Rid --self-contained --no-restore -o $Lib -p:Version=$Version -p:DebugType=none `
        --nologo -v quiet @told
    if ($LASTEXITCODE -ne 0) { throw "Publishing thermi for $Rid failed." }
    # What a build leaves beside the programs, which runs nothing.
    Remove-Item (Join-Path $Lib '*.xml')
}

# thermi's Vulkan layer, which the overlay's package brings, beside thermi's programs so it keeps out of them: each
# processor's library with its manifest in the loader's folder, and the file whose owner, the service's user once the
# package is installed, is who the layer sends frames to (docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md).
function Move-Layer([string]$Lib, [string]$Usr) {
    $manifest = Get-Content (Join-Path $root 'src' 'Thermi.Frames.Layer' 'thermi_frames.json') -Raw
    foreach ($library in Get-ChildItem $Lib -Filter 'libthermi_frames*.so') {
        Move-Item $library.FullName (Join-Path $Usr 'lib' 'thermi' $library.Name)
        # Each library's word size, which a loader of the other skips it by.
        $bits = $library.BaseName.EndsWith('_32') ? '_32' : ''
        $text = $manifest.Replace('@NAME@', "VK_LAYER_THERMI_frames$bits").Replace('@LIBRARY@', "/usr/lib/thermi/$($library.Name)").
            Replace('@BITS@', $bits ? '32' : '64')
        Write-Text $text (Join-Path $Usr 'share' 'vulkan' 'implicit_layer.d' "thermi_frames$bits.json")
    }
    Write-Text '' (Join-Path $Usr 'lib' 'thermi' 'thermi-frames.owner')
}

# The icon at each size the desktop's icon theme has a folder for, the PNG frames thermi.ico holds as they are.
function Write-Icons([string]$Share) {
    $ico = [IO.File]::ReadAllBytes((Join-Path $root 'src' 'Thermi.Windows' 'thermi.ico'))
    for ($at = 0; $at -lt [BitConverter]::ToUInt16($ico, 4); $at++) {
        $entry = 6 + 16 * $at
        $size = $ico[$entry] -eq 0 ? 256 : $ico[$entry]
        if ($size -notin 16, 24, 32, 48, 64, 256) { continue }
        $png = Join-Path $Share 'icons' 'hicolor' "${size}x$size" 'apps' 'io.github.claudiopi.thermi.png'
        New-Item -ItemType Directory -Force (Split-Path $png) | Out-Null
        $length, $offset = [BitConverter]::ToUInt32($ico, $entry + 8), [BitConverter]::ToUInt32($ico, $entry + 12)
        [IO.File]::WriteAllBytes($png, $ico[$offset..($offset + $length - 1)])
    }
}

# The release date is the commit's, or SOURCE_DATE_EPOCH's, so a build is reproducible.
function Write-Metainfo([string]$From, [string]$To) {
    $epoch = $env:SOURCE_DATE_EPOCH
    if (-not $epoch) {
        $epoch = git -C $root log -1 --format=%ct
        if ($LASTEXITCODE -ne 0) { throw 'The release date is the commit''s: pack from a clone, or set SOURCE_DATE_EPOCH.' }
    }
    $date = [DateTimeOffset]::FromUnixTimeSeconds([long]$epoch).UtcDateTime.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $text = (Get-Content $From -Raw).Replace('@VERSION@', $PackageVersion).Replace('@DATE@', $date).
        Replace('@TYPE@', $(if ($Version.Contains('-')) { 'development' } else { 'stable' }))
    Write-Text $text $To
}

function New-Trees([string]$Rid, [string]$Files) {
    $sensors, $thermi = (Join-Path $Files 'thermi-sensors'), (Join-Path $Files 'thermi')
    $lib = Join-Path $sensors 'usr' 'lib' 'thermi'
    Publish-Build $Rid $lib
    # The sensors' package runs thermi.dll as thermi-cli alone: the overlay's own launcher comes with thermi's.
    New-Item -ItemType Directory -Force (Join-Path $thermi 'usr' 'lib' 'thermi'), (Join-Path $sensors 'usr' 'bin'), (Join-Path $thermi 'usr' 'bin') | Out-Null
    Move-Item (Join-Path $lib 'thermi') (Join-Path $thermi 'usr' 'lib' 'thermi' 'thermi')
    Move-Layer $lib (Join-Path $thermi 'usr')
    ln -s ../lib/thermi/thermi-cli (Join-Path $sensors 'usr' 'bin' 'thermi-cli')
    ln -s ../lib/thermi/thermi (Join-Path $thermi 'usr' 'bin' 'thermi')

    $packaging = Join-Path $root 'src' 'Thermi.Sensors.Linux' 'Packaging'
    Copy-Text (Join-Path $packaging 'thermi-sensors.socket') (Join-Path $sensors 'usr/lib/systemd/system/thermi-sensors.socket')
    Copy-Text (Join-Path $packaging 'thermi-sensors.service') (Join-Path $sensors 'usr/lib/systemd/system/thermi-sensors.service')
    Copy-Text (Join-Path $packaging 'thermi-sensors.conf') (Join-Path $sensors 'usr/lib/sysusers.d/thermi-sensors.conf')
    Copy-Text (Join-Path $packaging '60-thermi-sensors.rules') (Join-Path $sensors 'usr/lib/udev/rules.d/60-thermi-sensors.rules')
    foreach ($policy in 'io.github.claudiopi.thermi.fans.policy', 'io.github.claudiopi.thermi.updates.policy') {
        Copy-Text (Join-Path $packaging $policy) (Join-Path $sensors "usr/share/polkit-1/actions/$policy")
    }

    $packaging = Join-Path $root 'src' 'Thermi.Linux' 'Packaging'
    Copy-Text (Join-Path $packaging 'thermi.service') (Join-Path $thermi 'usr/lib/systemd/user/thermi.service')
    Copy-Text (Join-Path $packaging 'io.github.claudiopi.thermi.desktop') (Join-Path $thermi 'usr/share/applications/io.github.claudiopi.thermi.desktop')
    $signIn = 'io.github.claudiopi.thermi-sign-in.desktop'
    Copy-Text (Join-Path $packaging $signIn) (Join-Path $thermi "etc/xdg/autostart/$signIn")
    Copy-Text (Join-Path $packaging '60-thermi.conf') (Join-Path $thermi 'etc/sway/config.d/60-thermi.conf')
    $metainfo = 'io.github.claudiopi.thermi.metainfo.xml'
    Write-Metainfo (Join-Path $packaging $metainfo) (Join-Path $thermi "usr/share/metainfo/$metainfo")
    Write-Icons (Join-Path $thermi 'usr' 'share')
    # The extension's own files, not its README or its lint's settings.
    $extension = Join-Path $thermi 'usr/share/gnome-shell/extensions/thermi@claudiopi.github.io'
    Get-ChildItem (Join-Path $root 'src' 'Thermi.Gnome') -File |
        Where-Object { $_.Extension -in '.js', '.json', '.css' -and $_.Name -ne 'eslint.config.js' } |
        ForEach-Object { Copy-Text $_.FullName (Join-Path $extension $_.Name) }
    foreach ($package in $sensors, $thermi) {
        $doc = Join-Path $package 'usr' 'share' 'doc' (Split-Path $package -Leaf)
        foreach ($file in 'LICENSE', 'THIRD-PARTY-NOTICES.md') { Copy-Text (Join-Path $root $file) (Join-Path $doc $file) }
    }
    foreach ($package in $packages) {
        Get-ChildItem (Join-Path $root 'src' $package.Project 'Packaging') -File |
            Where-Object { $_.Name -eq 'nfpm.yaml' -or $_.Extension -in '.sh', '.apparmor' } |
            ForEach-Object { Copy-Text $_.FullName (Join-Path $Files 'packaging' $package.Project $_.Name) }
    }
    # The build host's umask, which a package does not keep.
    chmod -R u=rwX,go=rX $Files
}


$repository = if ($NoRepository) { '' } else { "${UpdatesFrom}linux/" }

function Get-Script([string]$Path) { (Get-Content $Path -Raw).Replace('@REPOSITORY@', $repository).Replace('@CHANNEL@', $Channel) }

# The .deb's and the .rpm's thermi holds the service too (docs/adr/0023-one-linux-package-for-the-desktop.md): each of
# its scripts runs the service's and the overlay's, but a removal stops the overlay before the service it reads. The
# .rpm's post-transaction ends with the service's post-install, run again once every other script of the swap has.
$thermiSteps = [ordered]@{
    'preinstall.sh' = @('Thermi.Linux/preinstall.sh')
    'postinstall.sh' = 'Thermi.Sensors.Linux/postinstall.sh', 'Thermi.Linux/postinstall.sh'
    'preremove.sh' = 'Thermi.Linux/preremove.sh', 'Thermi.Sensors.Linux/preremove.sh'
    'postremove.sh' = 'Thermi.Sensors.Linux/postremove.sh', 'Thermi.Linux/postremove.sh'
    'pretrans.sh' = @('Thermi.Linux/pretrans.sh')
    'posttrans.sh' = 'Thermi.Linux/posttrans.sh', 'Thermi.Sensors.Linux/postinstall.sh'
}

function New-Inputs([string]$Stage, [string]$Files) {
    Write-Text (Get-PublicKey $Key) (Join-Path $Stage 'key' 'thermi.asc')
    Get-ChildItem (Join-Path $Files 'packaging' 'Thermi.Sensors.Linux') -Filter '*.sh' | ForEach-Object {
        Write-Text (Get-Script $_.FullName) (Join-Path $Stage 'scripts' 'thermi-sensors' $_.Name) '755'
    }
    foreach ($step in $thermiSteps.GetEnumerator()) {
        $scripts = @($step.Value | ForEach-Object { Join-Path $Files 'packaging' $_ })
        # A rollback's version may be from before the step, which its nfpm.yaml then does not name.
        if (-not ($scripts | Where-Object { Test-Path $_ })) { continue }
        $parts = @(foreach ($script in $scripts) { Get-Script $script })
        # One shell runs them in turn, so only the first keeps its shebang.
        $joined = for ($at = 0; $at -lt $parts.Count; $at++) { $at -eq 0 ? $parts[$at] : ($parts[$at] -replace '\A#![^\n]*\n', '') }
        Write-Text ($joined -join "`n") (Join-Path $Stage 'scripts' 'thermi' $step.Key) '755'
    }
}

# The lines of a list in a package's nfpm.yaml at a path of keys, as overrides.deb.depends.
function Get-ListItems([string]$Yaml, [string]$Path) {
    $keys = [Collections.Generic.List[object]]::new()
    $items, $at = [Collections.Generic.List[string]]::new(), -1
    foreach ($line in $Yaml -split "`r?`n") {
        $indent = $line.Length - $line.TrimStart().Length
        if ($at -ge 0) {
            if ($line.Trim() -and $indent -le $at) { break }
            $items.Add($line)
        }
        elseif ($line -match '^ *([a-z_]+):\s*$') {
            while ($keys.Count -and $keys[$keys.Count - 1].Indent -ge $indent) { $keys.RemoveAt($keys.Count - 1) }
            $keys.Add(@{ Indent = $indent; Key = $Matches[1] })
            if ((@($keys | ForEach-Object { $_.Key }) -join '.') -eq $Path) { $at = $indent }
        }
    }
    if ($at -lt 0) { throw "thermi-sensors' nfpm.yaml has no $Path." }
    ($items -join "`n").TrimEnd()
}

function Invoke-Nfpm([string]$Stage, [string]$Files, [string]$Arch) {
    $tokens = @{ THERMI_VERSION = $PackageVersion; THERMI_ARCH = $Arch; THERMI_STAGE = $Stage; THERMI_FILES = $Files; THERMI_KEY = $Key }
    $sensors = Get-Content (Join-Path $Files 'packaging' 'Thermi.Sensors.Linux' 'nfpm.yaml') -Raw
    foreach ($package in $packages) {
        $config = Get-Content (Join-Path $Files 'packaging' $package.Project 'nfpm.yaml') -Raw
        $config = [regex]::Replace($config, "(?m)^ *# thermi-sensors' ([a-z.]+)\r?$", { param($found) Get-ListItems $sensors $found.Groups[1].Value })
        foreach ($token in $tokens.GetEnumerator()) { $config = $config.Replace("`${$($token.Key)}", $token.Value) }
        $yaml = Join-Path $Stage "$($package.Name).yaml"
        Write-Text $config $yaml
        foreach ($format in 'deb', 'rpm') {
            # The key has no passphrase, which nfpm still asks for.
            $env:NFPM_RPM_PASSPHRASE = ''
            & $nfpm package --config $yaml --packager $format --target $Output | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "nfpm did not pack $($package.Name)'s .$format for $Arch." }
        }
    }
}

# The AUR's PKGBUILD for this version's tarballs, with its install scripts, the same as the .deb's and the .rpm's, and
# the tarballs beside it, where makepkg takes them before downloading.
function Write-Aur([hashtable]$Tarballs) {
    $aur = Join-Path $Output 'aur'
    Remove-Item -Recurse -Force $aur -ErrorAction SilentlyContinue
    $packaging = Join-Path $root 'src' 'Thermi.Linux' 'Packaging'
    $pkgbuild = (Get-Content (Join-Path $packaging 'PKGBUILD') -Raw).Replace('@VERSION@', $PackageVersion).
        Replace('@TARBALLS@', $(if ($NoRepository) { '' } else { "${repository}tarballs/$Version/" })).
        Replace('@SHA256_X64@', (Get-FileHash $Tarballs['x64'] -Algorithm SHA256).Hash.ToLowerInvariant()).
        Replace('@SHA256_ARM64@', (Get-FileHash $Tarballs['arm64'] -Algorithm SHA256).Hash.ToLowerInvariant())
    Write-Text $pkgbuild (Join-Path $aur 'PKGBUILD')
    foreach ($package in $packages) {
        Write-Text (Get-PacmanInstall (Join-Path $root 'src' $package.Project 'Packaging')) (Join-Path $aur "$($package.Name)-bin.install")
    }
    foreach ($tarball in $Tarballs.Values) { Copy-Item $tarball $aur }
}

# pacman calls an install script's functions by the step, with no argument that says which: each runs the same script as
# the .rpm's step, with what rpm gives it, the count of the package left installed. pre_upgrade runs the package's
# preupgrade.sh where it has one, which only pacman needs: dpkg and rpm rename each file into place.
function Get-PacmanInstall([string]$Packaging) {
    $steps = [ordered]@{
        pre_upgrade = 'preupgrade', 2; post_install = 'postinstall', 1; post_upgrade = 'postinstall', 2; pre_remove = 'preremove', 0
        post_remove = 'postremove', 0
    }
    $functions = foreach ($step in $steps.GetEnumerator()) {
        $script = Join-Path $Packaging "$($step.Value[0]).sh"
        if (-not (Test-Path $script)) { continue }
        # Not indented, as a here-document's end must start its line.
        $body = (Get-Script $script) -split "`r?`n" | Where-Object { $_ -notmatch '^(#|set -e$)' }
        "$($step.Key)() {`nset -- $($step.Value[1])`n$(($body | Where-Object { $_ }) -join "`n")`n}`n"
    }
    "# pacman's install script, made by scripts/linux-packages.ps1 from the .deb's and the .rpm's.`n`n" + ($functions -join "`n")
}

Remove-Item -Recurse -Force $stages -ErrorAction SilentlyContinue
# What an earlier build packed here, so the folder holds one version's packages; its key stays, which they all trust.
if (-not $From) {
    Get-ChildItem $Output -File | Where-Object { $_.Name -match '\.(deb|rpm|tar\.gz)$' } | Remove-Item
}
$tarballs = @{}
foreach ($processor in $processors.GetEnumerator()) {
    $rid = "linux-$($processor.Key)"
    $stage = Join-Path $stages $rid
    $name = "thermi-$Version-$rid.tar.gz"
    New-Item -ItemType Directory -Force $stage | Out-Null
    if ($From) {
        $tarball = Get-ChildItem $From -Filter "thermi-*-$rid.tar.gz" | Select-Object -First 1
        if (-not $tarball) { throw "$From holds no tarball for $rid." }
        $tarballs[$processor.Key] = $tarball.FullName
        tar -xzf $tarball.FullName -C $stage
        if ($LASTEXITCODE -ne 0) { throw "$($tarball.Name) did not unpack." }
        $files = (Get-ChildItem $stage -Directory | Select-Object -First 1).FullName
    }
    else {
        $files = Join-Path $stage "thermi-$Version"
        New-Trees $rid $files
        $tarballs[$processor.Key] = Join-Path $Output $name
        tar --owner=0 --group=0 --numeric-owner -czf $tarballs[$processor.Key] -C $stage (Split-Path $files -Leaf)
        if ($LASTEXITCODE -ne 0) { throw "The tarball for $rid was not written." }
    }
    New-Inputs $stage $files
    Invoke-Nfpm $stage $files $processor.Value
}
# A release's own version, not a beta's nor a rollback's higher number, which the AUR never offers.
if ($PackageVersion -eq $Version -and -not $Version.Contains('-')) { Write-Aur $tarballs }
Remove-Item -Recurse -Force $stages
Write-Host "Packed thermi $PackageVersion into $Output"
