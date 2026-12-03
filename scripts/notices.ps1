#Requires -Version 7
<#
.SYNOPSIS
    Writes THIRD-PARTY-NOTICES.md from the lock files: every package that ships in thermi-sensors and thermi, on Windows,
    Linux and macOS, in the MSIs and in the settings window's page, the .NET runtime each program carries, and what a
    package carries inside its DLLs, with its license, its source, and its license's text with every copyright line it
    carries. -Check only compares, as scripts/check.ps1 runs it, so a package added, removed or updated updates the
    notices in the same change. It reads the license files of the NuGet packages a restore downloaded and of the page's
    packages the build installed, never the network. A package that holds no license file gets SPDX's text of the
    license it names, from scripts/licenses, with the copyright its package states, or else the one its source's license
    states, and the notices say so. -Sources returns only the rows of the LGPL libraries a package carries, for scripts/lgpl-sources.ps1.
#>
param([switch]$Check, [switch]$Sources)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$notices = Join-Path $root 'THIRD-PARTY-NOTICES.md'
$nuget = $env:NUGET_PACKAGES ?? (Join-Path $HOME '.nuget' 'packages')
$web = Join-Path $root 'src' 'Thermi.Settings.Web'
$templates = Join-Path $PSScriptRoot 'licenses'

# What ships, each with its table's title and lead, in the notices' order. A program under src that is neither here nor
# in $tools fails the script.
$programs = [ordered]@{
    'Thermi.Sensors.Windows' = 'thermi-sensors on Windows', 'The sensor service.'
    'Thermi.Windows' = 'thermi on Windows', 'The overlay, the settings window and thermi-cli.'
    'Thermi.Sensors.Linux' = 'thermi-sensors on Linux', 'The sensor service.'
    'Thermi.Linux' = 'thermi on Linux', 'The overlay, the settings window and thermi-cli.'
    'Thermi.Sensors.MacOS' = 'thermi-sensors on macOS', 'The sensor service, inside thermi.app.'
    'Thermi.MacOS' = 'thermi on macOS', 'thermi.app: the overlay, the menu bar''s items and the settings window.'
    'Thermi.MacOS.Cli' = 'thermi-cli on macOS', 'The agents'' command line, inside thermi.app.'
    'Thermi.Installer' = 'The MSIs', 'The custom actions each MSI carries and runs while it installs, and the pages it shows.'
}
# The owner's levers on the update channels, and the build's writer of the page's types, which run on no user's PC.
$tools = 'Thermi.Releases', 'Thermi.Settings.Types'

# Packages whose nuspec points to a license file or link instead of naming it, as read in that file. A new one fails
# the script until a person reads its license and adds it here.
$declared = @{
    'HidSharp' = 'Apache-2.0'
    'Microsoft.Web.WebView2' = 'BSD-3-Clause'
    'Mono.Posix.NETStandard' = 'MIT'
}

# Packages that hold no license file and state no copyright, with the copyright line of the license in their source, or
# none where it states none.
$copyrights = @{
    'GirCore.*' = 'Copyright (c) 2020 Gir-Core'
    'Serilog.Extensions.Logging' = ''
    'Serilog.Sinks.File' = ''
}

# What a package's DLLs carry as resources that is a package's own: the trimmer's instructions and WebView2's toolbox icons.
$ownResources = 'ILLink.*.xml', 'Microsoft.Web.WebView2.*.bmp'
$pawnIO = @(
    'AMDFamily0F', 'AMDFamily10', 'AMDFamily17', 'IntelMSR', 'IsaBridgeEC', 'LpcACPIEC', 'LpcCrOSEC', 'LpcIO', 'RyzenSMU', 'SmbusI801',
    'SmbusNCT6793', 'SmbusPIIX4'
)
# Every other resource of a package's DLLs, by the package and version it was read in, with what it holds. One no entry
# names fails the script until a person reads it and adds it here.
$embedded = @{
    # The PawnIO modules it loads into the driver, each copyright of their sources, and of the code they were ported
    # from. The helpers they include are 0BSD, which asks for no notice.
    'LibreHardwareMonitorLib 0.9.6' = @{
        Resources = @($pawnIO | ForEach-Object { "LibreHardwareMonitor.Resources.PawnIo.$_.bin" })
        Rows = @(
            [pscustomobject]@{
                Name = 'PawnIO.Modules'; Version = '0.2.2'; License = 'LGPL-2.1-or-later'; Source = 'https://github.com/namazso/PawnIO.Modules/tree/0.2.2'
                Licenses = @(); Notices = @(); Note = 'inside LibreHardwareMonitorLib, its source beside each version''s download'
                # The SHA-256 of GitHub's archive of the tag, which scripts/lgpl-sources.ps1 attaches to each release.
                Sha256 = '27a6c0bb267f5dce3ebbb4b316501bfcbe7b1b1cf8bd3b21c7fa562520c73053'
                Copyright = @(
                    'Copyright (C) 2023 namazso <admin@namazso.eu>', 'Copyright (C) 2025 namazso <admin@namazso.eu>'
                    'Copyright (C) 2025 Steve-Tech <me@stevetech.au>', 'Copyright (C) 2025 Adam Honse <calcprogrammer1@gmail.com>'
                    ('Copyright (c) 1998 - 2002 Frodo Looijaard <frodol@dds.nl>, Philip Edelbrock <phil@netroedge.com>, and Mark D. ' +
                    'Studebaker <mdsxyz123@yahoo.com>, in Linux''s i2c-i801.c (GPL-2.0-or-later), which SmbusI801 was ported from')
                    'Copyright (C) 2007 - 2014 Jean Delvare <jdelvare@suse.de>, in Linux''s i2c-i801.c, which SmbusI801 was ported from'
                    ('Copyright (C) 2010 Intel Corporation, David Woodhouse <dwmw2@infradead.org>, in Linux''s i2c-i801.c, ' +
                    'which SmbusI801 was ported from')
                    ('Copyright (c) 1998 - 2002 Frodo Looijaard <frodol@dds.nl> and Philip Edelbrock <phil@netroedge.com>, in ' +
                    'Linux''s i2c-piix4.c (GPL-2.0-or-later), which SmbusPIIX4 was ported from')
                )
            }
            [pscustomobject]@{
                Name = 'ChromiumOS EC'; Version = ''; License = 'BSD-3-Clause'; Source = 'https://chromium.googlesource.com/chromiumos/platform/ec/'
                Licenses = @(Join-Path $templates 'ChromiumOS-EC.txt'); Notices = @(); Note = 'which PawnIO.Modules'' LpcCrOSEC was ported from'
            }
        )
    }
    # The PCI and USB ID databases, each taken under BSD-3-Clause of the two licenses it offers. The USB one states no
    # copyright, in the file or on its site.
    'DiskInfoToolkit 1.1.2' = @{
        Resources = 'DiskInfoToolkit.Resources.pci.ids.gz', 'DiskInfoToolkit.Resources.usb.ids.gz'
        Rows = @(
            [pscustomobject]@{
                Name = 'pci.ids'; Version = '2025.11.16'; License = 'GPL-2.0-or-later OR BSD-3-Clause'; Text = 'BSD-3-Clause'
                Source = 'https://pci-ids.ucw.cz/'; Licenses = @(); Notices = @(); Note = 'inside DiskInfoToolkit'
                Copyright = 'Martin Mares and Albert Pool'
            }
            [pscustomobject]@{
                Name = 'usb.ids'; Version = '2025.09.15'; License = 'GPL-2.0-or-later OR BSD-3-Clause'; Text = 'BSD-3-Clause'
                Source = 'http://www.linux-usb.org/usb-ids.html'; Licenses = @(); Notices = @(); Note = 'inside DiskInfoToolkit'
            }
        )
    }
}

if ($Sources) { return $embedded.Values.Rows | Where-Object { $_.License -like 'LGPL-*' } }

$licenseFile = '^(LICEN[CS]E|COPYING)([.-][\w.-]*)?$'
$noticeFile = '^NOTICE(\.(txt|md))?$'
# A line that states a copyright, not one of a license's sentences about copyright holders or notices.
$copyrightLine = '^\s*(copyright\b(?!\s+(holders?|owners?|notices?|and|or|license|law|statement)\b)|\(c\)\s*\d|©)'
# A line of the license's own text: a template's blank, as the Apache and LGPL licenses' appendices show how to apply
# them, or the FSF's copyright on the LGPL's text, which it asks to keep unchanged.
$ofLicense = '<year>|\[yyyy\]|<owner>|<copyright holders>|year\s+name of author|Free Software Foundation'

function Assert-Programs {
    foreach ($project in Get-ChildItem (Join-Path $root 'src') -Recurse -Filter *.csproj) {
        $kind = ([xml](Get-Content $project.FullName -Raw)).SelectSingleNode('//OutputType').InnerText
        if ($kind -match 'Exe$' -and $project.BaseName -notin @($programs.Keys) + $tools) {
            throw "$($project.BaseName) is a program the notices do not read: add it to `$programs in scripts/notices.ps1, or to `$tools if it ships to no one."
        }
    }
}

# Analyzers and code generators, referenced with PrivateAssets="all", run in the build and ship nothing; nor does the
# trimmer the SDK references itself for a program it trims, as .NET for macOS's app.
function Get-BuildOnly([string]$Folder) {
    'Microsoft.NET.ILLink.Tasks'
    foreach ($file in @(Join-Path $root 'Directory.Build.props') + @(Get-ChildItem $Folder -Filter *.csproj | ForEach-Object FullName)) {
        ([xml](Get-Content $file -Raw)).SelectNodes('//PackageReference[@PrivateAssets="all"]') | ForEach-Object Include
    }
}

function Get-NuGetRows([string]$Project) {
    $folder = Join-Path $root 'src' $Project
    $targets = (Get-Content (Join-Path $folder 'packages.lock.json') -Raw | ConvertFrom-Json -AsHashtable).dependencies
    $graph = @{}
    foreach ($package in $targets[@($targets.Keys | Where-Object { $_ -notmatch '/' })[0]].GetEnumerator()) { $graph[$package.Key] = $package.Value }
    $buildOnly = @(Get-BuildOnly $folder)
    $systems = @(Get-ChildItem $folder -Filter *.csproj | ForEach-Object { ([xml](Get-Content $_.FullName -Raw)).SelectSingleNode('//RuntimeIdentifiers') }
        | Where-Object { $_ } | ForEach-Object { $_.InnerText -split ';' })
    $queue = [Collections.Generic.Queue[string]]::new()
    # A project it references, as Thermi.App, brings its own packages, which ship with it.
    $graph.Keys | Where-Object { $graph[$_].type -in 'Direct', 'Project' -and $_ -notin $buildOnly } | ForEach-Object { $queue.Enqueue($_) }
    $seen = @{}
    while ($queue.Count) {
        $id = $queue.Dequeue()
        if ($seen[$id]) { continue }
        $seen[$id] = $true
        # A package for one system ships only where the program is built for it; runtime.native.* ships nothing of its own,
        # and only leads to those.
        if ($id -match '^runtime\.([^.]+)\.' -and $Matches[1] -notin @($systems) + 'native') { continue }
        $entry = $graph[$id]
        if ($entry.dependencies) { foreach ($dependency in $entry.dependencies.Keys) { $queue.Enqueue($dependency) } }
        if ($entry.type -ne 'Project' -and $id -notlike 'runtime.native.*') { Get-NuGetRow $id $entry.resolved }
    }
}

function Get-NuGetRow([string]$Id, [string]$Version) {
    $lower = $Id.ToLowerInvariant()
    $folder = Join-Path $nuget $lower $Version
    $metadata = ([xml](Get-Content (Join-Path $folder "$lower.nuspec") -Raw)).package.metadata
    $license = if ($metadata.license.type -eq 'expression') { $metadata.license.'#text' } else { $declared[$metadata.id] }
    if (-not $license) { throw "$($metadata.id) $Version names no license expression: read its license and add it to `$declared in scripts/notices.ps1." }
    $source = if ($metadata.repository.url) { $metadata.repository.url } else { $metadata.projectUrl }
    $files = if ($metadata.license.type -eq 'file') { @(Join-Path $folder $metadata.license.'#text') } else { @(Find-Files $folder $licenseFile) }
    $copyright = $metadata.copyright
    if (-not $files -and -not $copyright) {
        $key = @($copyrights.Keys | Where-Object { $metadata.id -like $_ })
        if (-not $key) {
            throw "$($metadata.id) $Version holds no license file and states no copyright: read its license and add it to `$copyrights in scripts/notices.ps1."
        }
        $copyright = $copyrights[$key[0]]
    }
    [pscustomobject]@{
        Name = $metadata.id; Version = $Version; License = $license; Source = $source -replace '^git://', 'https://' -replace '\.git$', ''
        Licenses = $files; Notices = @(Find-Files $folder $noticeFile); Copyright = $copyright
    }
    Get-EmbeddedRows "$($metadata.id) $Version" $folder
}

# What the package's DLLs carry beyond their own: each one's manifest resources, but the translations .NET builds.
function Get-EmbeddedRows([string]$Package, [string]$Folder) {
    $names = [Collections.Generic.HashSet[string]]::new()
    foreach ($dll in Get-ChildItem (Join-Path $Folder 'lib'), (Join-Path $Folder 'runtimes') -Recurse -Filter *.dll -ErrorAction Ignore) {
        # The reader owns the stream it reads, and closes it with itself.
        $pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($dll.FullName))
        try {
            if (-not $pe.HasMetadata) { continue }
            $reader = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            foreach ($handle in $reader.ManifestResources) { [void]$names.Add($reader.GetString($reader.GetManifestResource($handle).Name)) }
        }
        finally { $pe.Dispose() }
    }
    $carried = @($names | Where-Object { $name = $_; $_ -notmatch '\.resources$' -and -not ($ownResources | Where-Object { $name -like $_ }) })
    if (-not $carried) { return }
    $unread = @($carried | Where-Object { $_ -notin $embedded[$Package].Resources } | Sort-Object)
    if ($unread) { throw "$Package carries $($unread -join ', '): read what it holds and add it to `$embedded in scripts/notices.ps1." }
    $embedded[$Package].Rows
}

# Each program is published self-contained (scripts/publish.ps1, scripts/linux-packages.ps1, scripts/macos-app.ps1), so it carries the runtime
# of the SDK global.json pins, and Windows Forms' with it where it uses them.
function Get-RuntimeRows([string]$Project) {
    $file = Get-ChildItem (Join-Path $root 'src' $Project) -Filter *.csproj -ErrorAction Ignore | Select-Object -First 1
    if (-not $file) { return }
    $csproj = [xml](Get-Content $file.FullName -Raw)
    if ($csproj.SelectSingleNode('//OutputType').InnerText -notmatch 'Exe$') { return }
    $desktop = @($csproj.SelectNodes('//FrameworkReference') | Where-Object { $_.Include -like 'Microsoft.WindowsDesktop.App*' })
    foreach ($framework in @('Microsoft.NETCore.App') + @(if ($desktop) { 'Microsoft.WindowsDesktop.App' })) {
        [pscustomobject]@{
            Name = $framework; Version = $runtime; License = 'MIT'; Source = "https://github.com/dotnet/dotnet/tree/v$runtime"
            Licenses = @(); Notices = @(); Note = 'the .NET runtime, self-contained'; Copyright = '.NET Foundation and Contributors'
        }
    }
    # An app of .NET for macOS carries its bindings, from the workload, of the macOS its lock file's target names. Read
    # from the lock file, as the workload is on a Mac alone.
    $targets = (Get-Content (Join-Path $file.DirectoryName 'packages.lock.json') -Raw | ConvertFrom-Json -AsHashtable).dependencies.Keys
    $macOS = @($targets | Where-Object { $_ -match '^net[\d.]+-macos([\d.]+)$' } | ForEach-Object { $Matches[1] })
    if ($macOS) {
        [pscustomobject]@{
            Name = 'Microsoft.macOS'; Version = $macOS[0]; License = 'MIT'; Source = 'https://github.com/dotnet/macios'
            Licenses = @(); Notices = @(); Note = '.NET for macOS, self-contained'; Copyright = '.NET Foundation and Contributors'
        }
    }
}

function Get-RuntimeVersion {
    $sdk = (Get-Content (Join-Path $root 'global.json') -Raw | ConvertFrom-Json).sdk.version
    $folder = (dotnet --list-sdks | Where-Object { $_ -like "$sdk *" }) -replace '^\S+ \[(.*)\]$', '$1'
    if (-not $folder) { throw "The .NET SDK $sdk that global.json pins is not installed." }
    $props = [xml](Get-Content (Join-Path $folder $sdk 'Microsoft.NETCoreSdk.BundledVersions.props') -Raw)
    $props.SelectSingleNode('//*[local-name()="BundledNETCoreAppPackageVersion"]').InnerText
}

function Find-Files([string]$Folder, [string]$Pattern) {
    Get-ChildItem $Folder -File | Where-Object Name -Match $Pattern | Sort-Object Name | ForEach-Object FullName
}

# The page's dependencies, and theirs, without the ones only its build and tests use, and without type declarations,
# which hold no code. Each installed copy counts, as two versions of a package may carry different copyrights.
function Get-NpmRows {
    $lock = Get-Content (Join-Path $web 'package-lock.json') -Raw | ConvertFrom-Json -AsHashtable
    foreach ($package in $lock.packages.GetEnumerator()) {
        if (-not $package.Key -or $package.Value.dev) { continue }
        $name = $package.Key -replace '^.*node_modules/', ''
        if ($name -like '@types/*') { continue }
        if (-not $package.Value.license) { throw "$name names no license in package-lock.json: read its license before it ships." }
        $folder = Join-Path $web $package.Key
        $manifest = Join-Path $folder 'package.json'
        $installed = if (Test-Path $manifest) { (Get-Content $manifest -Raw | ConvertFrom-Json -AsHashtable).version }
        if ($installed -ne $package.Value.version) {
            throw "$name $($package.Value.version) of package-lock.json is not in node_modules: run npm ci --ignore-scripts in src/Thermi.Settings.Web."
        }
        $author = (Get-Content $manifest -Raw | ConvertFrom-Json -AsHashtable).author
        [pscustomobject]@{
            Name = $name; Version = $installed; License = $package.Value.license; Source = "https://www.npmjs.com/package/$name"
            Licenses = @(Find-Files $folder $licenseFile); Notices = @(Find-Files $folder $noticeFile)
            Copyright = if ($author -is [hashtable]) { $author.name } else { $author }
        }
    }
}

# A library that ships within another, or that no package names, is named with its version and what it is.
function Get-Label($Row) {
    if (-not $Row.Note) { return $Row.Name }
    "$($Row.Name)$(if ($Row.Version) { " $($Row.Version)" }), $($Row.Note)"
}

function Format-Table([string]$Title, [string]$Lead, $Rows) {
    "## $Title"
    ''
    $Lead
    ''
    '| Library | License | Source |'
    '| --- | --- | --- |'
    # A library installed in two versions shows its last one's license and source.
    $byLibrary = @{}
    foreach ($row in $Rows) { $byLibrary["$($row.Name) $($row.Version)"] = $row }
    $byName = @{}
    foreach ($library in Get-Sorted $byLibrary.Keys) { $byName[$byLibrary[$library].Name] = $byLibrary[$library] }
    foreach ($name in Get-Sorted $byName.Keys) { "| $(Get-Label $byName[$name]) | $($byName[$name].License) | $($byName[$name].Source) |" }
    ''
}

function Get-Sorted($Items) {
    $sorted = [Collections.Generic.List[string]]::new([string[]]@($Items))
    $sorted.Sort([StringComparer]::Ordinal)
    $sorted
}

# A license text's lines, without the trailing spaces, the runs of blank lines, the blank lines at either end, nor a
# line that only names the library, as Fluent's licenses each begin.
function Read-Text([string]$Path, [string]$Name) {
    $lines = (Get-Content $Path -Raw) -replace "`r", '' -split "`n" | ForEach-Object { $_.TrimEnd() } | Where-Object { $_.Trim() -ne $Name }
    (($lines -join "`n") -replace "`n{3,}", "`n`n").Trim("`n") -split "`n"
}

# Each license text once, keyed by its words without its copyright lines; each copyright line once, where it was said.
function Add-Text($Texts, [string]$Kind, [string[]]$Lines, [string]$Library, [string[]]$Copyrights) {
    # A notice's copyright lines each belong to the part they head, so a notice stays as it was written.
    $isCopyright = { param($line) $Kind -ne 'NOTICE' -and $line -match $copyrightLine -and $line -notmatch $ofLicense }
    $own = @($Lines | Where-Object { & $isCopyright $_ } | ForEach-Object Trim)
    $body = @($Lines | Where-Object { -not (& $isCopyright $_) })
    $body = ((($body -join "`n") -replace "`n{3,}", "`n`n").Trim("`n"))
    $key = "$Kind|$(($body -replace '\s+', ' ').Trim())"
    if (-not $Texts.ContainsKey($key)) {
        $Texts[$key] = [pscustomobject]@{
            Kind = $Kind; Body = $body
            Libraries = [Collections.Generic.HashSet[string]]::new(); Copyrights = [Collections.Generic.HashSet[string]]::new()
        }
    }
    [void]$Texts[$key].Libraries.Add($Library)
    $given = @($Copyrights | Where-Object { $_ } | ForEach-Object { if ($_ -match $copyrightLine) { $_ } else { "Copyright (c) $_" } })
    foreach ($line in $own + $given) { [void]$Texts[$key].Copyrights.Add(($line -replace '\s+', ' ').Trim()) }
}

function Get-Texts($Rows) {
    $texts = @{}
    foreach ($row in $Rows) {
        $library = $row.Name
        # A library under a choice of licenses shows the text of the one thermi takes.
        $kind = $row.Text ?? $row.License
        if ($row.Licenses.Count) {
            foreach ($file in $row.Licenses) { Add-Text $texts $kind (Read-Text $file $row.Name) (Get-Label $row) @() }
        }
        else {
            $template = Join-Path $templates "$kind.txt"
            if (-not (Test-Path $template)) { throw "$library holds no license file, and scripts/licenses has no $kind.txt: add SPDX's text of it." }
            $label = if ($row.Note) { Get-Label $row } else { "$library, whose package holds no license file" }
            Add-Text $texts $kind (Read-Text $template $row.Name) $label @($row.Copyright)
        }
        foreach ($file in $row.Notices) { Add-Text $texts 'NOTICE' (Read-Text $file $row.Name) $library @() }
    }
    $texts.Values
}

function Format-Texts($Rows) {
    '## License texts'
    ''
    ('Each text once, after the libraries under it and every copyright line they carry. A library whose package holds ' +
        'no license file has SPDX''s text of the license its package names, with the copyright its package states, or its author, ' +
        'or else the license in its source. So does a library inside another, with the copyright its source states.')
    ''
    $byKind = @{}
    foreach ($text in Get-Texts $Rows) {
        if (-not $byKind.ContainsKey($text.Kind)) { $byKind[$text.Kind] = @{} }
        $byKind[$text.Kind][@(Get-Sorted $text.Libraries)[0]] = $text
    }
    foreach ($kind in Get-Sorted $byKind.Keys) {
        $all = @(Get-Sorted $byKind[$kind].Keys | ForEach-Object { $byKind[$kind][$_] })
        for ($i = 0; $i -lt $all.Count; $i++) {
            $text = $all[$i]
            "### $kind$(if ($all.Count -gt 1) { ", text $($i + 1) of $($all.Count)" })"
            ''
            (Get-Sorted $text.Libraries) -join '; '
            ''
            '````text'
            Get-Sorted $text.Copyrights
            if ($text.Copyrights.Count) { '' }
            $text.Body -split "`n"
            '````'
            ''
        }
    }
}

Assert-Programs
$runtime = Get-RuntimeVersion
$tables = foreach ($project in $programs.Keys) {
    $title, $lead = $programs[$project]
    [pscustomobject]@{ Title = $title; Lead = $lead; Rows = @(Get-NuGetRows $project) + @(Get-RuntimeRows $project) }
}
$page = @(Get-NpmRows)
# Each library and version once, in one order, so the text a license shows, its first library's, is the same on every run.
$shipped = @{}
foreach ($row in @($tables.Rows) + $page) { $shipped["$($row.Name) $($row.Version)"] = $row }

$text = @(
    '# Third-party notices'
    ''
    '<!-- Written by scripts/notices.ps1 from the lock files; scripts/check.ps1 fails when it is out of date. -->'
    ''
    'thermi is MIT licensed. It ships these libraries unmodified; their sources are at the links below, and their licenses at the end.'
    ''
    foreach ($table in $tables) { Format-Table $table.Title $table.Lead $table.Rows }
    Format-Table 'The settings window''s page' (
        'Built into thermi.exe and thermi.app, and beside thermi on Linux; only what the page imports ends up in it.') $page
    ('What the .NET runtime includes from others is listed in the THIRD-PARTY-NOTICES.TXT its package carries, as ' +
        "https://github.com/dotnet/dotnet/blob/v$runtime/src/runtime/THIRD-PARTY-NOTICES.TXT, and Windows Forms' in " +
        "https://github.com/dotnet/dotnet/blob/v$runtime/src/winforms/THIRD-PARTY-NOTICES.TXT.")
    ''
    ('thermi does not ship the PawnIO driver that LibreHardwareMonitor uses, nor the WebView2 runtime: the driver comes from its own release ' +
        'when the installer or the window installs it (`docs/adr/0022-the-installer-brings-the-driver.md`), ' +
        'and the runtime with Windows or from Microsoft (`scripts/install.ps1`). On Linux, GTK, WebKitGTK and the other libraries ' +
        'GirCore binds come from the distribution, as the packages'' dependencies; on macOS, the frameworks .NET for macOS ' +
        'binds come with macOS.')
    ''
    Format-Texts @(Get-Sorted $shipped.Keys | ForEach-Object { $shipped[$_] })
) -join "`r`n"
$text = $text.TrimEnd() + "`r`n"

if (-not $Check) {
    [IO.File]::WriteAllText($notices, $text)
    return
}

$current = if (Test-Path $notices) { (Get-Content $notices -Raw) -replace "`r?`n", "`r`n" } else { '' }
if ($current -ne $text) {
    Write-Host 'THIRD-PARTY-NOTICES.md is out of date with the lock files or the SDK global.json pins. Write it again with: pwsh scripts/notices.ps1'
    exit 1
}
exit 0
