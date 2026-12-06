#Requires -Version 7
<#
.SYNOPSIS
Builds one version of thermi for one processor as it installs and updates: both programs self-contained in one folder,
with their launchers, thermi's license and the third-party notices inside. scripts/install.ps1, the pack and the MSI
of scripts/updates.ps1 dot-source it, so all three build the same files.
#>

# thermi's license, and the notices of what ships with each license's text, which go beside the programs as the LGPL-2.1
# of the PawnIO modules inside LibreHardwareMonitorLib asks of every copy: the MSI installs what the folder holds, and an
# update's zip is the folder.
$NoticeFiles = 'LICENSE', 'THIRD-PARTY-NOTICES.md'

# A public key's PEM holds its SubjectPublicKeyInfo in base64, which the service takes as it is.
function Get-PublicKey([string]$Folder, [string]$Name) {
    $pem = Get-Content (Join-Path $Folder $Name) -Raw
    if ($pem -notmatch '-----BEGIN PUBLIC KEY-----([A-Za-z0-9+/=\s]+)-----END PUBLIC KEY-----') { throw "$Name holds no public key." }
    $Matches[1] -replace '\s', ''
}

# The channel's two public keys, from the release workflows' variables, in the folder a build's -UpdatesKeys takes.
function Save-ChannelKeys([string]$Release, [string]$Backup) {
    $keys = New-Item (Join-Path ([IO.Path]::GetTempPath()) "thermi-keys-$PID") -ItemType Directory -Force
    Set-Content (Join-Path $keys release.pub.pem) $Release
    Set-Content (Join-Path $keys backup.pub.pem) $Backup
    $keys.FullName
}

function Get-Processor {
    switch ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture) {
        'X64' { 'x64' }
        'Arm64' { 'arm64' }
        default { throw "thermi runs on x64 or Arm64 Windows, not $_." }
    }
}

# Self-contained, with ReadyToRun for the processor, so both start with little left to compile. A build given a
# channel's address and keys checks it for updates; one given signers, SHA-256 certificate thumbprints separated by
# semicolons, takes only versions whose catalog one of them signed. -TellsReleases makes a release's, as the
# workflows that build a release make it, which asks GitHub for thermi's latest release. -CrashTest makes one that
# can be made to crash, for the release check "A crash report", which Assert-NoCrashTest keeps out of every release and update.
function Publish-Thermi([string]$Out, [string]$Processor, [string]$Version, [string]$UpdatesFrom, [string]$UpdatesKeys, [string]$Signers,
    [switch]$TellsReleases, [switch]$CrashTest) {
    $root = Split-Path $PSScriptRoot -Parent
    $properties = @('-p:DebugType=none', '-p:PublishDocumentationFile=false', '-p:PublishReferencesDocumentationFiles=false')
    if ($Version) { $properties += "-p:Version=$Version" }
    if ($TellsReleases) { $properties += '-p:ThermiTellsReleases=true' }
    if ($CrashTest) { $properties += '-p:ThermiCrashTest=true' }
    if ($UpdatesFrom) {
        if (-not $UpdatesKeys) { throw 'A build that checks for updates needs the folder with the channel''s public keys.' }
        $properties += "-p:ThermiUpdatesFrom=$UpdatesFrom", "-p:ThermiUpdatesKey=$(Get-PublicKey $UpdatesKeys release.pub.pem)",
            "-p:ThermiUpdatesBackupKey=$(Get-PublicKey $UpdatesKeys backup.pub.pem)"
        # MSBuild reads a semicolon in a property as a list's, so it goes escaped.
        if ($Signers) { $properties += "-p:ThermiUpdatesSigners=$($Signers -replace ';', '%3B')" }
    }

    Remove-Item $Out -Recurse -Force -ErrorAction SilentlyContinue
    foreach ($project in 'src/Thermi.Sensors.Windows', 'src/Thermi.Windows') {
        $path = Join-Path $root $project
        # Restored apart, for both processors the project lists and with the ReadyToRun compiler, which only a restore that
        # asks for ReadyToRun downloads: a publish's own restore would put its processor on Thermi.Core too, and rewrite
        # Core's lock file.
        dotnet restore $path --locked-mode -p:PublishReadyToRun=true -p:SelfContained=true --nologo -v quiet
        if ($LASTEXITCODE -ne 0) { throw "Restoring $project failed." }
        # Without symbols or API docs, which nothing installed reads.
        dotnet publish $path -c Release -r "win-$Processor" --self-contained true --no-restore -o $Out --nologo -v quiet @properties
        if ($LASTEXITCODE -ne 0) { throw "Publishing $project failed." }
    }

    Assert-VendorsSigned $Out
    foreach ($file in $NoticeFiles) { Copy-Item (Join-Path $root $file) $Out }

    # Every program and its launcher, as src/Thermi.Core/Install/InstallLayout.cs lists them: an update without one is refused.
    foreach ($program in 'thermi', 'thermi-cli', 'thermi-sensors') {
        foreach ($file in "$program.exe", "launchers/$program.exe") {
            if (-not (Test-Path (Join-Path $Out $file))) { throw "The publish has no $file." }
        }
    }
}

# Fails on a folder without the publish's copy of each: the MSIs and every update's catalog are made from a folder
# another step may have changed, as the signing on Living.
function Assert-Notices([string]$Folder) {
    foreach ($file in $NoticeFiles) {
        if (-not (Test-Path (Join-Path $Folder $file))) { throw "$Folder has no $file." }
    }
}

# Fails on an assembly the publish left unsigned but thermi's own, which its .deps.json files list as projects, and the
# packages' nuget.org ships unsigned, which Directory.Build.targets lists: ReadyToRun drops a vendor's signature, and
# Smart App Control then blocked WebView2's. It fails too on a listed one that is gone or now signed, so the list exempts
# no more than it must, and on one of those two kinds that ReadyToRun did not compile.
function Assert-VendorsSigned([string]$Folder) {
    # Whole, as .NET's own file calls resolve a relative path against the process's folder, not PowerShell's.
    $Folder = (Resolve-Path $Folder).Path
    $root = Split-Path $PSScriptRoot -Parent
    $upstream = @(([xml](Get-Content (Join-Path $root Directory.Build.targets) -Raw)).Project.ItemGroup.ThermiUnsignedUpstream.Include -split ';' |
        ForEach-Object { "$_.dll" })
    $own = foreach ($deps in Get-ChildItem $Folder -Filter *.deps.json) {
        $json = Get-Content $deps.FullName -Raw | ConvertFrom-Json
        $projects = $json.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'project' } | ForEach-Object Name
        foreach ($target in $json.targets.PSObject.Properties.Value) {
            foreach ($name in $projects) { $target.$name.runtime.PSObject.Properties.Name | Where-Object { $_ } | Split-Path -Leaf }
        }
    }
    $signed = @{}
    Get-ChildItem $Folder -Filter *.dll | ForEach-Object { $signed[$_.Name] = (Get-AuthenticodeSignature $_.FullName).Status -eq 'Valid' }
    $stripped = $signed.Keys | Where-Object { -not $signed[$_] -and $_ -notin $own -and $_ -notin $upstream } | Sort-Object
    if ($stripped) { throw "The publish left these unsigned: $($stripped -join ', ')." }
    $stale = $upstream | Where-Object { $signed[$_] -ne $false }
    if ($stale) { throw "Directory.Build.targets lists as unsigned what the publish holds signed or not at all: $($stale -join ', ')." }
    $interpreted = @($own) + $upstream | Sort-Object -Unique | Where-Object {
        $reader = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead((Join-Path $Folder $_)))
        try { $reader.PEHeaders.CorHeader.ManagedNativeHeaderDirectory.Size -eq 0 } finally { $reader.Dispose() }
    }
    if ($interpreted) { throw "ReadyToRun did not compile $($interpreted -join ', ')." }
}

# Whether the build in $Folder carries the metadata $Name in $File, whose name a project writes into its assembly only
# when its property is set, which a property of MSBuild's, an environment variable's too, could do.
function Test-Metadata([string]$Folder, [string]$Name, [string]$File = 'thermi-sensors.dll') {
    $bytes = [IO.File]::ReadAllBytes((Join-Path $Folder $File))
    [Text.Encoding]::ASCII.GetString($bytes).Contains($Name)
}

# Whether the build in $Folder can be made to crash.
function Test-CrashTest([string]$Folder) { Test-Metadata $Folder 'ThermiCrashTest' }

# Refuses a build that can be made to crash: no release or update ever ships one.
function Assert-NoCrashTest([string]$Folder) {
    if (Test-CrashTest $Folder) { throw "The build in $Folder can be made to crash (ThermiCrashTest), so it never ships." }
}

# What the first page's box of updates turns off in the build in $Folder: the checks of the channel it names, or with
# none the asks of GitHub's releases it tells; with neither, no box shows, as nothing is there to turn off.
function Get-UpdatesBox([string]$Folder) {
    if (Test-Metadata $Folder 'ThermiUpdatesFrom') { 'channel' } elseif (Test-Metadata $Folder 'ThermiTellsReleases') { 'releases' } else { 'no' }
}

# The MSI of the version published in $Folder, which Windows Installer takes only with a version of numbers alone:
# per machine, or with -PerUser the per-user one (docs/adr/0016-admin-on-demand.md). Its first page has the box of
# updates that Get-UpdatesBox finds, which -Updates channel or releases forces, for the CI to build each from a build with
# neither.
function Build-Msi([string]$Folder, [string]$Processor, [string]$Version, [string]$Out, [switch]$PerUser,
    [ValidateSet('channel', 'releases', 'no')][string]$Updates = (Get-UpdatesBox $Folder)) {
    Assert-Notices $Folder
    $root = Split-Path $PSScriptRoot -Parent
    $numbers = ($Version -split '-')[0]
    $scope, $suffix = if ($PerUser) { 'perUser', '-user' } else { 'perMachine', '' }
    $built = Join-Path $root "artifacts/msi/$Version-$Processor$suffix"
    $project = Join-Path $root 'src/Thermi.Installer'
    dotnet restore $project --locked-mode --nologo -v quiet "-p:Platform=$Processor"
    if ($LASTEXITCODE -ne 0) { throw 'Restoring the installer failed.' }
    # Built whole each time, so the other scope's build in obj\ is never taken for this one's.
    dotnet build $project -c Release -o $built --no-incremental --no-restore --nologo -v quiet "-p:Platform=$Processor" `
        "-p:ThermiVersion=$Version" "-p:ThermiMsiVersion=$numbers" "-p:ThermiPublishDir=$([IO.Path]::GetFullPath($Folder))\" "-p:ThermiScope=$scope" `
        "-p:ThermiUpdates=$Updates"
    if ($LASTEXITCODE -ne 0) { throw "Building the $scope MSI of $Version for $Processor failed." }
    Copy-Item (Join-Path $built "thermi-$Version-$Processor$suffix.msi") $Out -Force
}
