# Dot-sourced by scripts/check.ps1. Here, a check runs only what the change can affect: each half takes the files that
# differ from the last tree this worktree checked green in that half, or else from where the branch left its base. What
# a file can affect comes from the projects' references and from what Settings.Types writes; a file this does not know
# runs everything. The CI plans its jobs coarser, in scripts/ci-plan.ps1, which takes the patterns below, and runs each one
# whole.

# What shapes every build or every step: a change to one runs the whole check.
$wholeCheck = @(
    'Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props', 'global.json', 'nuget.config', 'thermi.slnx',
    'Thermi.globalconfig', 'SonarLint.xml', 'BannedSymbols.txt', '.editorconfig', '.gitattributes', 'src/*.targets', 'src/*.props',
    'scripts/check.ps1', 'scripts/check-*.ps1', 'scripts/test-count.ps1', 'scripts/rows.ps1', 'scripts/sources.ps1'
)
# Read by the Windows tests as files, beside their projects' own: the install, notices, CI's plan, release's gates, plan
# and levers scripts and Linux's, the CI's workflow, and the pictures of the mark, the MSIs', the Mac's icon, its .dmg's and the README's.
$windowsReads = @(
    'scripts/install.ps1', 'scripts/notices.ps1', 'scripts/ci-plan.ps1', 'scripts/release-gates.ps1', 'scripts/release-plan.ps1',
    'scripts/release-levers.ps1', 'scripts/linux-ready.ps1', 'src/Thermi.Installer/*.bmp',
    'src/Thermi.MacOS/thermi.icns', 'src/Thermi.MacOS/Dmg/*', 'docs/images/thermi-*.png', '.github/workflows/ci.yml'
)
# Read by the Linux tests as files, whichever project holds them: the GNOME Shell extension, which their Shell loads as it
# is, the Vulkan layer, which thermi's Linux build compiles, the levers' script, the script that packs what they install
# and the icon it packs, the CI's plan and its workflow, run where its job runs, the recorded trees they replay and the
# settings files they read.
$linuxReads = @(
    'src/Thermi.Gnome/*', 'src/Thermi.Frames.Layer/*', 'scripts/updates.ps1', 'scripts/linux-packages.ps1', 'src/Thermi.Windows/thermi.ico',
    'scripts/ci-plan.ps1', '.github/workflows/ci.yml', 'tests/Thermi.Tests/Recordings/Trees/*', 'tests/Thermi.Tests/Configs/*'
)
# Read by the macOS tests as files: the levers' script, the Mac's recordings they replay and the settings files they read;
# and the script they run through, which measures the app with coverlet's console, a tool of the repo's, and reads the
# measured build's mark as the publish does.
$macReads = @(
    'scripts/updates.ps1', 'tests/Thermi.Tests/Recordings/Mac/*', 'tests/Thermi.Tests/Configs/*', 'scripts/macos-coverage.ps1', 'scripts/publish.ps1',
    '.config/dotnet-tools.json'
)
# What only the repo rules of Thermi.Tests read: docs, agent briefs, workflows, tools and the scripts no step runs.
$rulesOnly = @('*.md', 'docs/*', '.claude/*', '.github/*', '.config/*', 'scripts/*', 'LICENSE', '.gitignore', 'renovate.json')
$notices = @('THIRD-PARTY-NOTICES.md', 'scripts/notices*.ps1', 'scripts/licenses/*', '*packages.lock.json', 'src/Thermi.Settings.Web/package*.json')
$page = 'src/Thermi.Settings.Web/'
# The owner's dashboard, an npm project that ships to no user and that no other project reads: its own half alone checks it.
$admin = 'src/Thermi.Admin/'
# What the build of Settings.Types writes into the repo: the page's bridge, and the contract's schemas.
$generated = @("$($page)src/bridge/*", 'docs/agents/schema/*')
# The tests of the settings window, the only ones that load the page, which thermi.exe embeds.
$pageTests = 'Thermi.Windows.Tests.Window'

# The working tree as a git tree, untracked files too, written through an index of its own so git's is never touched: one
# a process, as the halves of a check write theirs at once.
function Get-WorkTree {
    $index = git rev-parse --path-format=absolute --git-path "thermi-check-$PID.index"
    Copy-Item (git rev-parse --path-format=absolute --git-path index) $index
    $env:GIT_INDEX_FILE = $index
    try {
        git add --all 2>$null
        git write-tree
    }
    finally {
        Remove-Item Env:GIT_INDEX_FILE
        Remove-Item $index -ErrorAction SilentlyContinue
    }
}

function Get-GreenFile([string]$Half) { git rev-parse --path-format=absolute --git-path "thermi-check-green-$Half" }

# A half that passed records the tree it checked, in this worktree's own git folder.
function Save-Green([string]$Half, [string]$Tree) { Set-Content (Get-GreenFile $Half) $Tree -NoNewline }

# The files that differ from what the half last checked green, or from where HEAD left $Base; $null when git cannot tell.
function Get-ChangedFiles([string]$Half, [string]$Tree, [string]$Base) {
    $green = Get-GreenFile $Half
    $from = if (Test-Path $green) { (Get-Content $green -Raw).Trim() }
    if ($from) { git cat-file -e "$from^{tree}" 2>$null }
    if (-not $from -or $LASTEXITCODE -ne 0) {
        $from = git merge-base HEAD $Base 2>$null
        if ($LASTEXITCODE -ne 0 -or -not $from) { return $null }
    }
    , @(git diff --name-only --no-renames $from $Tree)
}

# Every project, the projects it references, through the files it imports too, and the files outside its folder it
# compiles or copies.
# Read once a run: the CI's plan asks for each file's scope apart.
function Get-Projects([string]$Root) {
    if ($script:projectsOf -and $script:projectsOf.Root -eq $Root) { return $script:projectsOf.Projects }
    $projects = @{}
    foreach ($file in git -C $Root ls-files '*.csproj') {
        $folder = Split-Path (Join-Path $Root $file) -Parent
        $text = Get-ProjectText (Join-Path $Root $file)
        $properties = @{}
        foreach ($m in [regex]::Matches($text, '<(\w+)(?: [^>]*)?>([^<]*)</\1>')) { $properties[$m.Groups[1].Value] = $m.Groups[2].Value }
        $references = foreach ($m in [regex]::Matches($text, '<ProjectReference Include="([^"]+)"')) {
            $path = [regex]::Replace($m.Groups[1].Value, '\$\((\w+)\)', { param($p) $properties[$p.Groups[1].Value] })
            # Written with Windows' separator, which .NET off Windows takes for part of a name.
            [IO.Path]::GetFileNameWithoutExtension($path.Replace('\', '/'))
        }
        $links = foreach ($m in [regex]::Matches($text, '<(?:Compile|None|Content|EmbeddedResource|AdditionalFiles) Include="(\.\.[^"$]+)"')) {
            foreach ($each in $m.Groups[1].Value -split ';') {
                [IO.Path]::GetRelativePath($Root, [IO.Path]::GetFullPath((Join-Path $folder $each))).Replace('\', '/').Replace('**', '*')
            }
        }
        $projects[[IO.Path]::GetFileNameWithoutExtension($file)] = @{
            Folder = [IO.Path]::GetRelativePath($Root, $folder).Replace('\', '/') + '/'
            References = @($references)
            Links = @($links)
        }
    }
    $script:projectsOf = @{ Root = $Root; Projects = $projects }
    $projects
}

# A project's text with that of the files it imports by a relative path.
function Get-ProjectText([string]$Path) {
    $text = Get-Content $Path -Raw
    $imports = foreach ($m in [regex]::Matches($text, '<Import Project="([^"$]+)"')) {
        $imported = Join-Path (Split-Path $Path -Parent) $m.Groups[1].Value
        if (Test-Path $imported) { Get-ProjectText $imported }
    }
    (@($text) + $imports) -join "`n"
}

function Test-Like([string]$Path, [string[]]$Patterns) { @($Patterns | Where-Object { $Path -like $_ }).Count -gt 0 }

# What the changed files can affect; everything when git cannot tell, or a file says so.
function Get-Scope([string]$Root, [string[]]$Changed) {
    $scope = [pscustomobject]@{
        All = $true; Files = @($Changed).Count; Restore = $true; Notices = $true; Pack = $true; TestCount = $true
        CoreTests = $true; CoreReached = $true; WindowsTests = $true; WindowsFilter = $null; LinuxTests = $true; MacTests = $true; Web = $true
        Admin = $true
    }
    if ($null -eq $Changed) { return $scope }
    $scope.All = $false
    $scope.Restore = $scope.Notices = $scope.Pack = $scope.TestCount = $scope.CoreTests = $scope.CoreReached = $scope.WindowsTests = $false
    $scope.LinuxTests = $scope.MacTests = $scope.Web = $scope.Admin = $false
    if ($scope.Files -eq 0) { return $scope }

    $projects = Get-Projects $Root
    $touched = [Collections.Generic.HashSet[string]]::new()
    $pageChanged = $false
    foreach ($file in $Changed) {
        if (Test-Like $file $wholeCheck) { return Get-Scope $Root $null }
        if (Test-Like $file $notices) { $scope.Notices = $true }
        if ($file -like '*.md') { continue }
        if ($file -like '*.csproj' -or $file -like '*packages.lock.json') { $scope.Restore = $true }
        if ($file -like 'tests/*') { $scope.TestCount = $true }
        $owners = @($projects.Keys | Where-Object {
                $file.StartsWith($projects[$_].Folder, [StringComparison]::OrdinalIgnoreCase) -or (Test-Like $file $projects[$_].Links)
            })
        foreach ($owner in $owners) { [void]$touched.Add($owner) }
        $linuxRead = Test-Like $file $linuxReads
        if ($linuxRead) { [void]$touched.Add('Thermi.Linux.Tests') }
        $macRead = Test-Like $file $macReads
        if ($macRead) { [void]$touched.Add('Thermi.MacOS.Tests') }
        $windowsRead = Test-Like $file $windowsReads
        if ($windowsRead) { [void]$touched.Add('Thermi.Windows.Tests') }
        # The extension is linted with the page's ESLint, in the page's half.
        if ($file -like 'src/Thermi.Gnome/*') { $scope.Web = $true }
        if ($owners -or $linuxRead -or $macRead -or $windowsRead) { continue }
        if ($file.StartsWith($page, [StringComparison]::OrdinalIgnoreCase)) { $scope.Web = $pageChanged = $true }
        elseif ($file.StartsWith($admin, [StringComparison]::OrdinalIgnoreCase)) { $scope.Admin = $true }
        elseif ($file -like 'src/Thermi.Installer/*') { $scope.Restore = $scope.Notices = $true }
        # The AppKit tests' entry is counted with the macOS tests, and the admin's in its own half.
        elseif ($file -eq 'tests/test-count.json') { $scope.Web = $scope.Admin = $true; [void]$touched.Add('Thermi.MacOS.AppKit.Tests') }
        elseif (-not (Test-Like $file ($rulesOnly + $notices))) { return Get-Scope $Root $null }
    }

    # What each touched project reaches through the projects that reference it.
    $affected = [Collections.Generic.HashSet[string]]::new($touched)
    do {
        $grew = $false
        foreach ($name in @($projects.Keys)) {
            $reaches = @($projects[$name].References | Where-Object { $affected.Contains($_) }).Count -gt 0
            if ($reaches -and $affected.Add($name)) { $grew = $true }
        }
    } while ($grew)

    # The repo rules read every file, so Thermi.Tests runs for any change; whether its own code changed, the CI's plan asks.
    $scope.CoreTests = $true
    $scope.CoreReached = $affected.Contains('Thermi.Tests')
    $scope.WindowsTests = $affected.Contains('Thermi.Windows.Tests') -or $pageChanged
    $scope.LinuxTests = $affected.Contains('Thermi.Linux.Tests')
    # thermi.app is no test project's reference, as the macOS tests start it built, so a change to it runs them too; and
    # the AppKit tests, an app of their own, run with the macOS tests.
    $scope.MacTests = $affected.Contains('Thermi.MacOS.Tests') -or $affected.Contains('Thermi.MacOS') -or $affected.Contains('Thermi.MacOS.AppKit.Tests')
    if (-not $affected.Contains('Thermi.Windows.Tests') -and $pageChanged) { $scope.WindowsFilter = $pageTests }
    $scope.Pack = $affected.Contains('Thermi.Client')
    $scope
}

# What the half's record holds once it passes: the tree it began from, or the one after the build when the build changed
# only what Settings.Types writes, which the tests then ran with.
function Get-CheckedTree([string]$Before, [string]$After) {
    if ($Before -eq $After) { return $Before }
    $built = @(git diff --name-only --no-renames $Before $After)
    if ($built | Where-Object { -not (Test-Like $_ $generated) }) { $Before } else { $After }
}

function Format-Scope($Scope, [string]$Half) {
    $name = @{ web = "the page's half"; admin = "the admin's half" }[$Half] ?? 'the .NET half'
    if ($Scope.All) { return "$($name): everything" }
    if ($Scope.Files -eq 0) { return "$($name): nothing changed since its last green check" }
    if ($Half -eq 'web') { return "$($name): $(Format-Files $Scope.Files), $(if ($Scope.Web) { 'the page among them' } else { 'none the page reads' })" }
    if ($Half -eq 'admin') { return "$($name): $(Format-Files $Scope.Files), $(if ($Scope.Admin) { 'the admin among them' } else { 'none the admin reads' })" }
    $parts = @('Thermi.Tests')
    if ($Scope.WindowsTests) { $parts += if ($Scope.WindowsFilter) { "the Windows tests of $($Scope.WindowsFilter)" } else { 'the Windows tests' } }
    if ($Scope.LinuxTests) { $parts += 'the Linux projects' }
    if ($Scope.MacTests) { $parts += 'the macOS projects' }
    if ($Scope.Notices) { $parts += 'the notices' }
    "$($name): $(Format-Files $Scope.Files), for $($parts -join ', ')"
}

function Format-Files([int]$Count) { if ($Count -eq 1) { '1 file changed' } else { "$Count files changed" } }
