#Requires -Version 7
<#
.SYNOPSIS
    The one quality check: restore, format, Release build, the third-party notices, the test-count ratchet, tests, the
    coverage floors of Thermi.Tests' projects and the app's coverage; then the settings window's page: lint, react-doctor, unit tests,
    dead code and the page's tests with axe, its type check in its build; and the owner's dashboard, which ships to no user:
    its build with its type check, lint, unit tests and its page's tests with axe.
    Here it runs only what the change can affect (scripts/check-scope.ps1), with the .NET half, the page's and the owner's dashboard's side by side
    and the steps that need nothing of each other at once; -Full runs every step. The CI runs every step of this same
    script, each part in a job of its own, the parts a pull request's change can affect (scripts/ci-plan.ps1), so nothing
    merges red.
    On Linux it builds and runs Thermi.Tests and the Linux tests, and on a Mac Thermi.Tests and the macOS tests.
    Prints one line per step; on failure, only the errors and how to fix them.
#>
param(
    # CI mode: every step, and packages must match the committed lock files exactly.
    [switch]$Ci,
    # Then the mutation score of the tests of the halves run, too slow for every run: Stryker.NET on Thermi.Core and
    # Thermi.Cli (scripts/mutation.ps1) and StrykerJS on the page's logic, each with the cases that hold nothing of their own
    # (scripts/redundant.ps1).
    [switch]$Mutation,
    # One part alone. DotNet is Core, Windows and WindowsAlone: Core's tests with the build's own checks, the Windows tests
    # that run in parallel, and those that run alone. On Linux it is LinuxCore and Linux: Thermi.Tests and the Linux tests;
    # the page's half runs there only as Web, its tests in Chromium and in WebKit, where on Windows they run in the Edge
    # that Windows ships. On a Mac it is MacCore and MacOS: Thermi.Tests, and the macOS tests with thermi.app's build. The
    # CI runs each part in a job of its own. Admin is the owner's dashboard, src/Thermi.Admin, on any OS: its page's tests run
    # in the Edge that Windows ships, and elsewhere in Playwright's Chromium.
    [ValidateSet('All', 'DotNet', 'Core', 'Windows', 'WindowsAlone', 'Web', 'Admin', 'LinuxCore', 'Linux', 'MacCore', 'MacOS')]
    [string]$Part = 'All',
    # Every step, as the CI runs them, whatever the change.
    [switch]$Full,
    # On Linux and a Mac, the OS's tests but those marked [Trait("Page", "None")], which show no settings window: what a
    # change to the page alone can break there, as the CI runs it for a pull request that changes nothing else.
    [switch]$PageOnly,
    # Where the change is measured from while this worktree has no green check of its own.
    [string]$Base = 'main',
    # Given by a check of both halves to the page's half it starts: whether the .NET build just built the page.
    [switch]$FromCheck,
    [switch]$PageBuilt
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$results = Join-Path $root 'TestResults'
$web = Join-Path $root 'src' 'Thermi.Settings.Web'
$admin = Join-Path $root 'src' 'Thermi.Admin'
$appResults = Join-Path $results 'app'
$everything = $Ci -or $Full
$half = @{ Web = 'web'; Admin = 'admin' }[$Part] ?? 'dotnet'
# Each OS builds its own projects: the Windows ones target Windows, the Linux tests start what only Linux has, and the
# macOS ones build with Xcode.
if (-not $IsLinux -and $Part -in 'LinuxCore', 'Linux') { throw "-Part $Part runs on Linux." }
if (-not $IsMacOS -and $Part -in 'MacCore', 'MacOS') { throw "-Part $Part runs on macOS." }
if (-not $IsWindows -and $Part -in 'Core', 'Windows', 'WindowsAlone') { throw "-Part $Part runs on Windows." }
Set-Location $root

. (Join-Path $PSScriptRoot 'check-lock.ps1')
. (Join-Path $PSScriptRoot 'check-scope.ps1')
. (Join-Path $PSScriptRoot 'check-steps.ps1')

# A thermi built from this repo and still running locks its own files and breaks the build.
# An installed thermi (the one you use every day) runs from elsewhere and is left alone.
function Stop-RepoThermi {
    Get-Process thermi -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith("$root$([IO.Path]::DirectorySeparatorChar)", [StringComparison]::OrdinalIgnoreCase) } |
        ForEach-Object {
            Write-Host "stop thermi.exe $($_.Id), built from this repo"
            Stop-Process -Id $_.Id -Force
        }
}

function Get-HalfScope([string]$Tree) {
    if ($everything) { return Get-Scope $root $null }
    Get-Scope $root (Get-ChangedFiles $half $Tree $Base)
}

function Invoke-DotNet($Scope) {
    $core = $Part -in 'All', 'DotNet', 'Core'
    $windows = $Scope.WindowsTests -and $Part -in 'All', 'DotNet', 'Windows'
    $alone = $Scope.WindowsTests -and $Part -in 'All', 'DotNet', 'WindowsAlone'
    # Core's job builds all, for the count lists every test project and the Linux and macOS projects build here too, but
    # thermi.app, which builds on a Mac alone; the Windows jobs build what their tests run.
    $built = if (-not $core) { 'tests/Thermi.Windows.Tests' }
        elseif ($Scope.WindowsTests -or $Scope.LinuxTests -or $Scope.MacTests -or $Scope.TestCount) { 'thermi.slnx' }
        else { 'tests/Thermi.Tests' }
    # Thermi.Windows' build writes what the page builds from and builds it, so the page's half waits for it.
    $script:buildsPage = $built -ne 'tests/Thermi.Tests'
    if ($Part -eq 'All' -and -not $buildsPage) { Start-WebHalf }
    $locked = if ($Ci) { '--locked-mode' }
    $missing = git ls-files '*.csproj' | Where-Object { -not (Test-Path (Join-Path (Split-Path $_ -Parent) 'obj' 'project.assets.json')) }
    if ($Scope.All -or $Scope.Restore -or $missing) {
        # The installer too, which thermi.slnx lists but never builds, whose custom actions' package the notices list.
        Invoke-Step 'restore' {
            dotnet restore thermi.slnx $locked
            if ($LASTEXITCODE -eq 0 -and $core) { dotnet restore src/Thermi.Installer $locked }
        }
    }
    if ($core) {
        # A file's whitespace depends on it and .editorconfig alone, so every C# file is checked as a folder's: the same
        # errors as through the solution, without loading it, in a second instead of a minute.
        Invoke-Step 'format' {
            dotnet format whitespace --folder --verify-no-changes --exclude '**/bin/**' '**/obj/**' '**/node_modules/**' '.claude/**' artifacts TestResults
        } -Explain { Write-Host '  Fix it with: dotnet format whitespace thermi.slnx' }
    }
    Invoke-Step 'build Release' { dotnet build $built -c Release --no-restore }
    if ($Part -eq 'All' -and $buildsPage) { Start-WebHalf }

    # Beside the page's half, the tests take half the PC's threads, which leaves its browsers the other half: past that,
    # the page's tests wait past their timeouts.
    $share = @(if ($Part -eq 'All') { '--max-threads', '0.5x' })
    # The ratchet lists the tests from the bins whose assemblies the tests' coverlet rewrites in place while they run: a
    # listing that loads one meanwhile finds it missing, and xUnit's runner then hangs. So it counts before they start, and
    # its failure stops the check once they ran, as a step beside them would.
    $counted = -not ($core -and $Scope.TestCount) -or
        (Invoke-Together @(New-Step 'test count' 'pwsh', '-NoProfile', '-File', 'scripts/test-count.ps1', '-Part', 'DotNet') -Continue)
    $together = @()
    if ($core) {
        # From the lock files, the packages the restore just downloaded and the page's, which the build installs.
        if ($Scope.Notices) {
            $together += New-Step 'third-party notices' 'pwsh', '-NoProfile', '-File', 'scripts/notices.ps1', '-Check'
        }
        # The .NET SDK's package, as a release publishes it, so one that no longer packs fails here and not then.
        if ($Scope.Pack) {
            $together += New-Step 'pack the SDK' 'dotnet', 'pack', 'src/Thermi.Client', '-c', 'Release', '--no-build', '-o', 'artifacts/packages', '--nologo'
        }
        # Coverage counts only Thermi.Tests: the Windows tests would inflate Core's and the CLI's numbers by counting code
        # they run only in passing. Each project's floor is gated once the tests passed.
        $measured = @($coverageMeasured['Thermi.Tests'].Keys | ForEach-Object { '--coverlet-include', "[$_]*" })
        $together += New-Step 'tests and coverage' (@('dotnet', 'test', '--project', 'tests/Thermi.Tests', '-c', 'Release', '--no-build',
                '--results-directory', $results, '--', '--coverlet') + $measured + @('--coverlet-output-format', 'cobertura') + $share)
    }
    $split = Get-AloneClasses
    if ($windows) { $together += New-WindowsStep 'Windows tests' $Scope.WindowsFilter $split 'rest' $share }
    Invoke-Together $together
    if (-not $counted) { exit 1 }
    if ($core) { Assert-Coverage }
    # The tests that run alone paint ten thousand rounds of overlays, and the page's tests beside them time out: those
    # wait for the page's half.
    if ($alone -and $webHalf) { $webHalf.WaitForExit() }
    Invoke-Together @(if ($alone) { New-WindowsStep 'Windows tests alone' $Scope.WindowsFilter $split 'alone' })
    Invoke-Together @(if ($alone) { New-WindowsStep 'Windows tests under load' $Scope.WindowsFilter $split 'load' })
    if ($windows -and $alone -and -not $Scope.WindowsFilter) { Show-AppCoverage }
    elseif ($windows -and $Ci) { Show-AppCoverage -Partial }
    if ($Mutation) {
        pwsh -NoProfile -File scripts/mutation.ps1
        if ($LASTEXITCODE -ne 0) { exit 1 }
    }
}

# The .NET half on Linux and on a Mac: Thermi.Tests, whose Core and rules hold on every OS, and the OS's own tests, each
# project restored and built alone, as the Windows projects build on Windows only; on a Mac, with thermi.app, which the
# macOS tests start, and the tests that run thermi's AppKit code in their own process, an app that builds on a Mac alone,
# so its cases are counted here, in their own entry of the ratchet.
function Invoke-Unix($Scope) {
    $os = if ($IsMacOS) { @{ Name = 'macOS'; Core = 'MacCore'; Tests = 'MacOS'; Project = 'Thermi.MacOS.Tests'; Scoped = $Scope.MacTests } }
        else { @{ Name = 'Linux'; Core = 'LinuxCore'; Tests = 'Linux'; Project = 'Thermi.Linux.Tests'; Scoped = $Scope.LinuxTests } }
    $own = $os.Scoped -and $Part -in 'All', 'DotNet', $os.Tests
    $appKit = 'tests/Thermi.MacOS.AppKit.Tests'
    $projects = @(if ($Part -in 'All', 'DotNet', $os.Core) { 'tests/Thermi.Tests' }) + @(if ($own) { "tests/$($os.Project)" }) +
        @(if ($own -and $IsMacOS) { 'src/Thermi.MacOS', $appKit })
    $locked = @(if ($Ci) { '--locked-mode' })
    Invoke-Step 'restore' { foreach ($project in $projects) { dotnet restore $project @locked; if ($LASTEXITCODE -ne 0) { break } } }
    # The tests' build of thermi.app ends the runtime as it ends, so coverlet writes what it ran (scripts/macos-coverage.ps1);
    # a page-only run measures nothing.
    $measured = @(if (-not $PageOnly) { '-p:ThermiMeasured=true' })
    Invoke-Step 'build Release' {
        foreach ($project in $projects) {
            $properties = @(if ($project -eq 'src/Thermi.MacOS') { $measured })
            if ($project -eq 'src/Thermi.MacOS') { Build-ChannelApp $measured; if ($LASTEXITCODE -ne 0) { break } }
            dotnet build $project -c Release --no-restore @properties
            if ($LASTEXITCODE -ne 0) { break }
        }
    }
    if ($projects -contains $appKit) {
        Invoke-Step 'AppKit test count' { pwsh -NoProfile -File (Join-Path $PSScriptRoot 'test-count.ps1') -Part AppKit }
    }
    # The Linux tests install the packages, as a person does, in containers of each distribution, and update them to a
    # build of a newer version, which says so, packed with the same key, as the next release would be.
    if ($projects -contains 'tests/Thermi.Linux.Tests') {
        $packages = Join-Path $root 'artifacts' 'linux'
        $props = [xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)
        $version = [System.Management.Automation.SemanticVersion]@($props.Project.PropertyGroup.Version | Where-Object { $_ })[0]
        Invoke-Step 'Linux packages' { pwsh -NoProfile -File (Join-Path $PSScriptRoot 'linux-packages.ps1') -Output $packages }
        Invoke-Step 'Linux packages, newer' {
            pwsh -NoProfile -File (Join-Path $PSScriptRoot 'linux-packages.ps1') -Version "$($version.Major).$($version.Minor).$($version.Patch + 1)" `
                -Output (Join-Path $packages 'newer') -Key (Join-Path $packages 'key' 'thermi.key.asc')
        }
        # The levers given the newer packages sign with the build's own key, as they do given the build's.
        Copy-Item (Join-Path $packages 'key') (Join-Path $packages 'newer') -Recurse -Force
        $packed = Get-ChildItem $packages -File | Where-Object { $_.Name -match '\.(deb|rpm|tar\.gz)$' }
        Save-Stats 'packages' @{ files = @($packed | ForEach-Object { @{ name = $_.Name; megabytes = $_.Length / 1MB } }) }
    }
    # The OS's tests measure what they run of thermi's programs and Thermi.App in their own process, as the Windows tests
    # do on Windows, and on a Mac in the app they start too (scripts/macos-coverage.ps1), which the CI's dashboard holds to
    # their floors. Each filter is one argument with its option: PowerShell off Windows expands a program's argument that
    # matches files, as [thermi]* matches tests and thermi.slnx.
    $coverage = @('--coverlet') + @($coverageMeasured[$os.Project].Keys | ForEach-Object { "--coverlet-include=[$_]*" }) +
        @('--coverlet-single-hit', '--coverlet-output-format', 'json', '--coverlet-file-prefix', $os.Project)
    # On Linux and macOS, a run in which no test started or ended for 25 minutes hangs, as each test ends within Bound.Test; so does one still
    # going near the CI job's end (ci.yml). It then writes the tests still running and a dump of the test host beside the
    # results, and ends, so the job, which loses its log when it runs out of time, says which.
    $hang = if ($IsLinux -or $IsMacOS) { '--hangdump', '--hangdump-timeout', '25m', '--hangdump-type', 'Mini' } else { @() }
    $shown = if ($PageOnly) { '--filter-not-trait', 'Page=None' } else { @() }
    Invoke-Together @(foreach ($project in $projects) {
            if ($project -eq 'tests/Thermi.Tests') {
                New-Step "tests on $($os.Name)" 'dotnet', 'test', '--project', $project, '-c', 'Release', '--no-build', '--results-directory', $results
            }
            # The bundle's program is xunit's runner. It shows no page, so a change to the page alone skips it.
            elseif ($project -eq $appKit) {
                if (-not $PageOnly) { New-Step 'AppKit tests' (Get-BundleProgram $appKit) }
            }
            elseif ($project -like 'tests/*') {
                $tests = @('dotnet', 'test', '--project', $project, '-c', 'Release', '--no-build', '--results-directory', $appResults) +
                    @('--') + $coverage + $hang + $shown
                # A page-only run starts too little of the app to measure.
                if ($IsMacOS -and -not $PageOnly) {
                    $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -Compress -InputObject $tests)))
                    $tests = 'pwsh', '-NoProfile', '-File', (Join-Path $PSScriptRoot 'macos-coverage.ps1'), '-Results', $appResults, '-Run', $encoded
                }
                New-Step "$($os.Name) tests" $tests
            }
        })
}

# The tests' measured app as a build with an update channel makes it, here on this Mac's own address with keys of the run,
# for the tests of what only a build that updates itself shows, as About's line for an app the person cannot replace,
# which shows the page, so a page-only run builds it too. It is built before the tests' own, which takes its folder, and
# kept, in a measured run, with the linker's output it is measured from (scripts/macos-coverage.ps1).
function Build-ChannelApp([string[]]$Measured) {
    $project = Join-Path $root 'src' 'Thermi.MacOS'
    $channel = Join-Path $root 'artifacts' 'macos-channel'
    Remove-Item $channel -Recurse -Force -ErrorAction Ignore
    $keys = foreach ($name in 'release', 'backup') {
        $key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
        "-p:ThermiUpdates$(if ($name -eq 'backup') { 'Backup' })Key=$([Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo()))"
    }
    dotnet build $project -c Release --no-restore @Measured '-p:ThermiUpdatesFrom=http://127.0.0.1:8765/v1/' @keys
    if ($LASTEXITCODE -ne 0) { return }
    ditto (Join-Path $project 'bin' 'Release' 'net10.0-macos' 'osx-arm64' 'thermi.app') (Join-Path $channel 'thermi.app')
    if (-not $Measured) { return }
    $linked = New-Item -ItemType Directory -Force (Join-Path $channel 'linked')
    foreach ($file in 'thermi.dll', 'thermi.pdb', 'Thermi.App.dll', 'Thermi.App.pdb') {
        Copy-Item (Join-Path $project 'obj' 'Release' 'net10.0-macos' 'osx-arm64' 'linked' $file) $linked
    }
}

# The program inside a test project's app bundle, as .NET for macOS builds it.
function Get-BundleProgram([string]$Project) {
    $name = Split-Path $Project -Leaf
    Join-Path $root $Project 'bin' 'Release' 'net10.0-macos' 'osx-arm64' "$name.app" 'Contents' 'MacOS' $name
}

# The page's half, of the same check, in a process of its own beside this one, once the .NET build wrote what the page
# builds from; its lines print as they come.
function Start-WebHalf {
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $arguments = '-NoProfile', '-File', $PSCommandPath, '-Part', 'Web', '-Base', $Base, '-FromCheck'
    $arguments += @(if ($Full) { '-Full' }) + @(if ($Mutation) { '-Mutation' }) + @(if ($buildsPage) { '-PageBuilt' })
    foreach ($each in $arguments) { $start.ArgumentList.Add($each) }
    $start.UseShellExecute = $false
    $script:webHalf = [Diagnostics.Process]::Start($start)
}

# The page's checks, each an npm script of src/Thermi.Settings.Web: all at once, then its tests, which take the most
# cores and time out when others take them.
# Its build type-checks it, so nothing else does; installs never run a package's scripts.
function Invoke-Web {
    # npm's record of what it installed starts with a dot, which hides it from Get-Item on Linux without -Force, here and
    # in Test-PageBuilt.
    $installed = Join-Path $web 'node_modules' '.package-lock.json'
    if ($Ci -or -not (Test-Path $installed) -or
        (Get-Item (Join-Path $web 'package-lock.json')).LastWriteTimeUtc -gt (Get-Item -Force $installed).LastWriteTimeUtc) {
        Invoke-Step 'web install' { npm ci --prefix $web --ignore-scripts --no-audit --no-fund }
    }
    if (-not $PageBuilt -and ($Ci -or -not (Test-PageBuilt))) { Invoke-Step 'web typecheck and build' { npm run build --prefix $web } }
    $npm = 'npm', 'run', '--prefix', $web
    $steps = @(
        New-Step 'web test count' 'pwsh', '-NoProfile', '-File', 'scripts/test-count.ps1', '-Part', 'Web'
        New-Step 'web lint' ($npm + 'lint')
        # The GNOME Shell extension, by its own config, which needs no packages of its own.
        New-Step 'gnome extension lint' 'node', (Join-Path $web 'node_modules' 'eslint' 'bin' 'eslint.js'), '--max-warnings', '0', 'src/Thermi.Gnome'
        New-Step 'web doctor' ($npm + 'doctor')
        New-Step 'web unit tests' ($npm + 'test:unit', '--', '--coverage')
        New-Step 'web dead code' ($npm + 'deadcode') -Explain { Write-Host '  Delete what nothing uses, or say in knip.jsonc why it stays.' }
    )
    Invoke-Together $steps
    # Playwright with axe, against the built page in the Edge that Windows ships, which counts what the page runs.
    $env:THERMI_WEB_COVERAGE = '1'
    Invoke-Step 'web page tests' { npm run test:e2e --prefix $web }
    Show-WebCoverage
    if ($Mutation) {
        pwsh -NoProfile -File scripts/mutation.ps1 -Web
        if ($LASTEXITCODE -ne 0) { exit 1 }
    }
}

# The admin's half, of the same check, in a process of its own beside the others from the start, as it needs nothing of
# them; its lines print as they come.
function Start-AdminHalf {
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $arguments = @('-NoProfile', '-File', $PSCommandPath, '-Part', 'Admin', '-Base', $Base, '-FromCheck') + @(if ($Full) { '-Full' })
    foreach ($each in $arguments) { $start.ArgumentList.Add($each) }
    $start.UseShellExecute = $false
    $script:adminHalf = [Diagnostics.Process]::Start($start)
}

# The owner's dashboard's checks, each an npm script of src/Thermi.Admin: its build, which type-checks it, beside its lint,
# unit tests and test count, then its page's tests. The CI's job installs it before, and Playwright's browser with it.
function Invoke-Admin {
    $installed = Join-Path $admin 'node_modules' '.package-lock.json'
    if (-not (Test-Path $installed) -or
        (Get-Item (Join-Path $admin 'package-lock.json')).LastWriteTimeUtc -gt (Get-Item -Force $installed).LastWriteTimeUtc) {
        Invoke-Step 'admin install' { npm ci --prefix $admin --ignore-scripts --no-audit --no-fund }
    }
    $npm = 'npm', 'run', '--prefix', $admin
    Invoke-Together @(
        New-Step 'admin typecheck and build' ($npm + 'build')
        New-Step 'admin lint' ($npm + 'lint')
        New-Step 'admin unit tests' ($npm + 'test:unit')
        New-Step 'admin test count' 'pwsh', '-NoProfile', '-File', 'scripts/test-count.ps1', '-Part', 'Admin'
    )
    Invoke-Step 'admin page tests' { npm run test:e2e --prefix $admin }
}

# Whether the page's dist is newer than everything it builds from, as thermi's .NET build tells.
function Test-PageBuilt {
    $index = Join-Path $web 'dist' 'index.html'
    if (-not (Test-Path $index)) { return $false }
    $inputs = @(Get-ChildItem (Join-Path $web 'src'), (Join-Path $web 'tests') -Recurse -File) + @(Get-ChildItem $web -File) +
        @(Get-Item -Force (Join-Path $web 'node_modules' '.package-lock.json') -ErrorAction SilentlyContinue)
    -not ($inputs | Where-Object { $_.LastWriteTimeUtc -gt (Get-Item $index).LastWriteTimeUtc })
}

try {
    if (-not $Ci) { Enter-Check $half }
    if (-not $FromCheck) {
        Stop-RepoThermi
        Remove-Item $results -Recurse -Force -ErrorAction SilentlyContinue
    }
    $tree = if (-not $Ci) { Get-WorkTree }
    if ($Part -eq 'All' -and $IsWindows) { Start-AdminHalf }
    $scope = Get-HalfScope $tree
    if (-not $everything) { Write-Host (Format-Scope $scope $half) }
    if ($half -eq 'web') {
        if ($scope.Web) { Invoke-Web }
    }
    elseif ($half -eq 'admin') {
        if ($scope.Admin) { Invoke-Admin }
    }
    elseif (-not $IsWindows) {
        if ($scope.CoreTests) { Invoke-Unix $scope }
    }
    elseif ($scope.CoreTests) {
        Invoke-DotNet $scope
    }
    elseif ($Part -eq 'All') {
        $script:buildsPage = $false
        Start-WebHalf
    }
    if (-not $Ci -and $Part -in 'All', 'DotNet', 'Web', 'Admin') { Save-Green $half (Get-CheckedTree $tree (Get-WorkTree)) }
    foreach ($other in @($webHalf, $adminHalf) | Where-Object { $_ }) {
        $other.WaitForExit()
        if ($other.ExitCode -ne 0) { exit 1 }
    }
}
finally {
    foreach ($other in @($webHalf, $adminHalf) | Where-Object { $_ -and -not $_.HasExited }) { $other.WaitForExit() }
    if (-not $Ci) { Exit-Check }
    $titles = @{
        All = 'Check'; DotNet = '.NET'; Core = 'Build and Thermi.Tests'; Windows = 'Windows tests'; WindowsAlone = 'Windows tests alone'; Web = 'Settings page'
        Admin = "Owner's dashboard"
        LinuxCore = 'Thermi.Tests on Linux'; Linux = 'Linux tests'; MacCore = 'Thermi.Tests on macOS'; MacOS = 'macOS tests'
    }
    Write-Summary $titles[$Part] $Part
}
