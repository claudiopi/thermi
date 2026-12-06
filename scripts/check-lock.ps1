# Dot-sourced by scripts/check.ps1 and scripts/test.ps1.
# Several checks at once, each in a worktree of its own, make the PC slow to type on. So a check or a test run goes to
# idle priority, and so does all it starts, since Windows gives a child its parent's idle class: below normal would still
# outrank the apps that drop to idle while they wait in the background, as a terminal's renderer, which then answers
# the keyboard a second late once it comes back to the front. The page tests' browsers alone go to below normal, which
# playwright.config.ts explains. And one .NET half, one page's half and one admin's half run at a time on the machine, each
# under a name that is the same in every worktree, so a check of all runs its halves side by side. The CI's machine runs
# nothing else.
function Enter-Check([ValidateSet('dotnet', 'web', 'admin')][string]$Half) {
    $self = [Diagnostics.Process]::GetCurrentProcess()
    # Linux lets no one but root raise a priority again: a check run in a shell's own process would leave that shell at
    # idle, so it lowers only a process started for a script, which ends with it.
    if ($IsWindows -or ([Environment]::GetCommandLineArgs() -like '*.ps1')) {
        $script:priority = if ($IsWindows) { $self.PriorityClass }
        $self.PriorityClass = 'Idle'
    }
    $script:lock = [Threading.Mutex]::new($false, "Global\thermi-check-$Half")
    # Who holds the half, for the one who waits: a file of the user's, as Linux has no named shared memory.
    $script:holder = Join-Path ([IO.Path]::GetTempPath()) "thermi-check-holder-$Half"
    if (-not (Wait-Check 0)) {
        Write-Host "waiting for another check's $Half half ($(Get-Content $holder -Raw -ErrorAction SilentlyContinue))"
        # Short waits, so Ctrl+C still stops it.
        while (-not (Wait-Check 500)) { }
    }
    $script:held = $true
    Set-Content $holder "pid $PID, folder $(Split-Path $PSScriptRoot -Parent)" -NoNewline
    Limit-BuildServers
}

# The compiler server and MSBuild's reused nodes serve every build after the one that started them, at that one's
# priority: one a build at normal priority left running would compile this check's code at normal priority. They are
# lowered as the check starts; those the check starts are idle already. Lowering keeps them, and builds fast. Only the
# servers of the SDK in global.json serve the check, so Visual Studio's and other SDKs' keep the priority of the builds
# they serve. On Linux, which never raises them again, one lowered here would serve every later build at idle.
function Limit-BuildServers {
    if (-not $IsWindows) { return }
    Push-Location (Split-Path $PSScriptRoot -Parent)
    $sdk = [regex]::Escape("\sdk\$(dotnet --version)\")
    Pop-Location
    Get-CimInstance Win32_Process -Filter "Name = 'VBCSCompiler.exe' OR Name = 'dotnet.exe'" |
        Where-Object { $_.CommandLine -match $sdk -and ($_.Name -eq 'VBCSCompiler.exe' -or $_.CommandLine -match 'VBCSCompiler\.dll|/nodemode') } |
        ForEach-Object {
            $server = Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue
            # Another user's server, or one that just ended, is left as it is.
            try { if ($server -and $server.PriorityClass -ne 'Idle') { $server.PriorityClass = 'Idle' } }
            catch [ComponentModel.Win32Exception], [InvalidOperationException] { }
        }
}

function Wait-Check([int]$Milliseconds) {
    try { $lock.WaitOne($Milliseconds) }
    # A check that died without letting go has ended all the same.
    catch [Threading.AbandonedMutexException] { $true }
}

function Exit-Check {
    if ($held) { $lock.ReleaseMutex() }
    if ($lock) { $lock.Dispose() }
    if ($priority) { [Diagnostics.Process]::GetCurrentProcess().PriorityClass = $priority }
}
