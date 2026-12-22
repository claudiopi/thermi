#Requires -Version 7
<#
.SYNOPSIS
Watches thermi's processes for hours and fails when one of them grows, or holds more than its budget: the check that thermi
leaks nothing before a release.

.DESCRIPTION
thermi runs all day, so a leak of 20 kB a minute is most of a gigabyte in a month: a run of 60 s, as measure.ps1's,
cannot see it. Once every -Every seconds for -Minutes, it writes one line per part of thermi to -Out, a CSV: the processes
it found, their private and resident memory, handles (on Linux, open files), threads, and on Windows GDI and USER objects,
on Linux Pss. A part is every process of one role, summed, so a child the host replaces, as the GPUs' process each 10
minutes, or a window opened again, stays one series.

Windows parts: the overlay, the settings window, its WebView2 processes, the sensor host, the thermi-sensors service or
a per-user one, its GPUs' and CPU's processes, the thermi-elevated service and its helper while they run a fix, and thermi-cli, as
an agent's MCP server. GDI and USER objects are read only in the session it runs in. Linux parts: the overlay, the
settings window, its WebKit processes, the service and thermi-cli; the service's memory and open files are read with
`sudo -n` when this user may not read them.

With -Window it opens the settings window every 5 minutes and closes it 2 minutes later, as a person does: in the session
that shows the overlay, since a window opened from a service's or SSH's session draws on no desktop, and on Windows
unelevated, as thermi refuses to start elevated.

The verdict, which -Judge gives again on a CSV already written: after -WarmUp minutes, each part's each counter must stay
flat. A least squares line over the last -Fit minutes may grow, over those minutes, no more than the counter's noise:
2 MB of memory, 20 handles or files, 5 GDI or USER objects, 3 threads, 2 % of its mean, or three standard errors of
the line when more; and the median of the last 30 minutes may pass that of the 30 before by no more than that, or
three standard deviations of the samples around the line; and the overlay's, the service's and its children's
private memory, that last half hour, must stay within its budget. A part started again once or twice, as the service restarted
by hand, is judged from -WarmUp minutes after its last start; the overlay or the service started more often, or gone
before the end, may have crashed of a leak, and fails. Exits 1 when one grows or holds past its budget, or when the overlay, the service or
with -Window the window was not watched long enough, or their memory could not be read.
#>
param(
    [int]$Minutes = 210,
    [int]$Every = 60,
    [string]$Out = (Join-Path ([IO.Path]::GetTempPath()) "thermi-soak-$(Get-Date -Format 'yyyyMMdd-HHmmss').csv"),
    # The thermi whose overlay and window are watched; by default the one installed.
    [string]$Exe = $(if ($IsWindows) { Join-Path $env:ProgramFiles 'thermi\thermi.exe' } else { '/usr/lib/thermi/thermi' }),
    # Open the settings window every 5 minutes, and close it 2 minutes later.
    [switch]$Window,
    # Judge a CSV a run wrote, without watching.
    [string]$Judge,
    # How long thermi takes to settle: on Linux its processes grow for up to an hour, as .NET tiers its code up and
    # glibc's arenas fill.
    [int]$WarmUp = 60,
    [int]$Fit = 120
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'thermi-processes.ps1')
$counters = 'PrivateMB', 'ResidentMB', 'PssMB', 'Handles', 'Gdi', 'User', 'Threads'
$floors = @{ PrivateMB = 2; ResidentMB = 2; PssMB = 2; Handles = 20; Gdi = 5; User = 5; Threads = 3 }
$share = 0.02
# How many standard errors, or deviations, a change must pass to be more than the samples' scatter.
$sure = 3
$recent = 30
# Private megabytes each part may hold once settled: on Windows measure.ps1's for each process; on Linux what each
# held flat on a 24-core PC, with a margin: the overlay 84 MB after 100 minutes, and the service up to 76 in soaks of hours,
# as it grows by a few MB at once, now and then, in its first hours, then holds. Linux counts more as private than Windows: the JIT's
# code twice, as W^X maps it, and the libraries' pages it relocated.
$budgets = @{
    Windows = @{ Overlay = 48; Service = 80; 'GPU process' = 48; 'CPU process' = 30 }
    Linux = @{ Overlay = 92; Service = 80 }
}

if ($IsWindows) {
    Add-Type -Namespace ThermiSoak -Name Native -MemberDefinition (
        '[DllImport("kernel32.dll")] public static extern System.IntPtr OpenProcess(uint access, bool inherit, int id);' +
        '[DllImport("kernel32.dll")] public static extern bool CloseHandle(System.IntPtr handle);' +
        '[DllImport("user32.dll")] public static extern uint GetGuiResources(System.IntPtr process, uint flags);')
}

function Get-WindowsParts {
    $found = Find-Thermi $Exe
    $elevated = (Get-CimInstance Win32_Service -Filter "Name='thermi-elevated'" -ErrorAction SilentlyContinue).ProcessId
    # The elevated service's helper, the thermi.exe beside it that runs its fixes.
    $helpers = $found.All | Where-Object { $_.Name -eq 'thermi.exe' -and $_.CommandLine -match '\selevated(\s|$)' } | ForEach-Object { [int]$_.ProcessId }
    [ordered]@{
        Overlay = $found.Overlay
        Window = $found.Window
        WebView2 = $found.Tree
        Service = @($found.Service | Where-Object { $_ })
        'GPU process' = @($found.Gpus.ProcessId | Where-Object { $_ })
        'CPU process' = @($found.Cpu.ProcessId | Where-Object { $_ })
        Elevated = @(@($elevated) + @($helpers) | Where-Object { $_ })
        Agent = @($found.All | Where-Object Name -EQ 'thermi-cli.exe' | ForEach-Object { [int]$_.ProcessId })
    }
}

function Get-LinuxParts {
    $all = Get-ChildItem /proc -Directory | Where-Object Name -Match '^\d+$' | ForEach-Object {
        $status = Get-Content "/proc/$($_.Name)/status" -Raw -ErrorAction SilentlyContinue
        if ($status -notmatch '(?m)^Name:\s+(\S+)[\s\S]*^PPid:\s+(\d+)[\s\S]*^Uid:\s+(\d+)') { return }
        $arguments = "$(Get-Content "/proc/$($_.Name)/cmdline" -Raw -ErrorAction SilentlyContinue)" -split "`0"
        # What runs: the file itself where this user may read it, else the path it was started by.
        $path = (Get-Item "/proc/$($_.Name)/exe" -ErrorAction SilentlyContinue).LinkTarget ?? $arguments[0]
        [pscustomobject]@{
            ProcessId = [int]$_.Name; ParentProcessId = [int]$Matches[2]; Name = $Matches[1]; Line = $arguments -join ' '; User = [int]$Matches[3]; Path = $path
        }
    }
    # This person's thermi of -Exe alone: another signed-in account's overlay is another overlay, and a build's under test
    # another program.
    $me = [int](& id -u)
    $mine = @($all | Where-Object { $_.Path -eq $Exe -and $_.User -eq $me })
    $sensors = Join-Path (Split-Path $Exe) 'thermi-sensors'
    $service = [int](& systemctl show -p MainPID --value thermi-sensors.service)
    $window = @($mine | Where-Object Line -Match '\ssettings(\s|$)' | ForEach-Object ProcessId)
    [ordered]@{
        # The verbs that start no overlay, as the sign-in's, which only starts its unit, and show and hide, which ask it.
        Overlay = @($mine | Where-Object Line -NotMatch '\s(settings|preview|cpu-load|sign-in|show|hide)(\s|$)' | ForEach-Object ProcessId)
        Window = $window
        WebKit = @(Get-Descendants $all $window)
        # The one systemd runs: a test, or a person, may start the same file for a while.
        Service = @($all | Where-Object { $_.Path -eq $sensors -and $_.ProcessId -eq $service } | ForEach-Object ProcessId)
        Agent = @($all | Where-Object { $_.Name -eq 'thermi-cli' -and $_.User -eq $me } | ForEach-Object ProcessId)
    }
}

# One process's counters on Windows, zero for what it may not read: GDI and USER objects need a handle that may query it.
function Get-WindowsCounters([int]$Id) {
    $process = Get-Process -Id $Id -ErrorAction SilentlyContinue
    if (-not $process) { return $null }
    # A process that ends as it is read is not there, rather than the end of the run.
    try { $null = $process.PrivateMemorySize64, $process.HandleCount, $process.Threads.Count } catch { return $null }
    $queryLimited = 0x1000
    $handle = [ThermiSoak.Native]::OpenProcess($queryLimited, $false, $Id)
    $gdi = $user = 0
    if ($handle -ne [IntPtr]::Zero) {
        $gdi = [ThermiSoak.Native]::GetGuiResources($handle, 0)
        $user = [ThermiSoak.Native]::GetGuiResources($handle, 1)
        $null = [ThermiSoak.Native]::CloseHandle($handle)
    }
    @{
        PrivateMB = $process.PrivateMemorySize64 / 1MB; ResidentMB = $process.WorkingSet64 / 1MB; PssMB = 0
        Handles = $process.HandleCount; Gdi = $gdi; User = $user; Threads = $process.Threads.Count
    }
}

# A file of /proc another user's process keeps from this one is read through sudo, which must not ask a password.
function Read-Proc([int]$Id, [string]$File) {
    $path = "/proc/$Id/$File"
    $text = Get-Content $path -Raw -ErrorAction SilentlyContinue
    if ($null -eq $text) { $text = (& sudo -n cat $path 2>$null) -join "`n" }
    $text
}

function Get-LinuxCounters([int]$Id) {
    $status = Read-Proc $Id 'status'
    if (-not $status) { return $null }
    $rollup = Read-Proc $Id 'smaps_rollup'
    $kb = { param($text, $name) if ($text -match "(?m)^${name}:\s+(\d+) kB") { [double]$Matches[1] / 1KB } else { 0 } }
    $files = @(Get-ChildItem "/proc/$Id/fd" -ErrorAction SilentlyContinue).Count
    if ($files -eq 0) { $files = @(& sudo -n ls "/proc/$Id/fd" 2>$null).Count }
    @{
        PrivateMB = (& $kb $rollup 'Private_Clean') + (& $kb $rollup 'Private_Dirty'); ResidentMB = & $kb $status 'VmRSS'
        PssMB = & $kb $rollup 'Pss'; Handles = $files; Gdi = 0; User = 0
        Threads = if ($status -match '(?m)^Threads:\s+(\d+)') { [int]$Matches[1] } else { 0 }
    }
}

function Write-Sample([datetime]$Start) {
    $at = Get-Date
    $parts = if ($IsWindows) { Get-WindowsParts } else { Get-LinuxParts }
    foreach ($part in $parts.Keys) {
        $sums = @{}; $counters | ForEach-Object { $sums[$_] = 0.0 }
        $read = @(foreach ($id in $parts[$part]) {
                $each = if ($IsWindows) { Get-WindowsCounters $id } else { Get-LinuxCounters $id }
                if (-not $each) { continue }
                $counters | ForEach-Object { $sums[$_] += $each[$_] }
                $id
            })
        # Numbers are written as -Judge reads them, with a point, whatever this PC's culture.
        $number = { param($value) ([Math]::Round($value, 2)).ToString([cultureinfo]::InvariantCulture) }
        $row = [ordered]@{ Time = $at.ToString('o'); Minute = & $number ($at - $Start).TotalMinutes; Part = $part; Processes = $read.Count }
        $counters | ForEach-Object { $row[$_] = & $number $sums[$_] }
        $row.Ids = $read -join ' '
        [pscustomobject]$row | Export-Csv $Out -Append
    }
}

function Get-WindowIds { @($(if ($IsWindows) { Get-WindowsParts } else { Get-LinuxParts }).Window) }

# The process started may only ask the running overlay, which starts the window as a child of its own.
function Open-Window { $null = Start-Process $Exe -ArgumentList 'settings' }

# Closed as a person closes it: its window on Windows, SIGTERM on Linux, which thermi takes as its own close. Says how
# many windows did not close, which stops the cycle the run was to test.
function Close-Window {
    $stuck = 0
    foreach ($id in Get-WindowIds) {
        $process = Get-Process -Id $id -ErrorAction SilentlyContinue
        if (-not $process) { continue }
        if ($IsWindows) { $null = $process.CloseMainWindow() } else { & kill -TERM $id }
        if (-not $process.WaitForExit(30000)) {
            Write-Host "The settings window $id did not close in 30 s."
            $stuck++
        }
    }
    $stuck
}

# The least squares line of $Y over $X: its slope per unit of $X, and how far the points scatter around it.
function Get-Fit([double[]]$X, [double[]]$Y) {
    $mx = ($X | Measure-Object -Average).Average
    $my = ($Y | Measure-Object -Average).Average
    $num = 0.0; $den = 0.0
    for ($i = 0; $i -lt $X.Count; $i++) { $num += ($X[$i] - $mx) * ($Y[$i] - $my); $den += ($X[$i] - $mx) * ($X[$i] - $mx) }
    $slope = if ($den -eq 0) { 0 } else { $num / $den }
    $squares = 0.0
    for ($i = 0; $i -lt $X.Count; $i++) { $squares += [Math]::Pow($Y[$i] - $my - $slope * ($X[$i] - $mx), 2) }
    $scatter = [Math]::Sqrt($squares / [Math]::Max(1, $X.Count - 2))
    [pscustomobject]@{ Slope = $slope; Scatter = $scatter; SlopeError = if ($den -eq 0) { 0 } else { $scatter / [Math]::Sqrt($den) } }
}

# When a part's processes settled: -WarmUp minutes after its last start, for one started again once or twice, as the
# service restarted by hand, whose warm-up would read as growth; from the run's start for one replaced as it runs, as
# the GPUs' process and the window.
function Get-Starts([object[]]$Rows) {
    @(for ($i = 1; $i -lt $Rows.Count; $i++) { if ($Rows[$i].Ids -ne $Rows[$i - 1].Ids) { [double]$Rows[$i].Minute } })
}

function Get-Settled([object[]]$Rows) {
    $starts = Get-Starts $Rows
    if ($starts.Count -ge 1 -and $starts.Count -le 2) { $starts[-1] + $WarmUp } else { $WarmUp }
}

# Why a part that must be judged cannot be: started three times or more, or gone ten minutes before the run's end, as a
# crash leaves it, or its memory unread, as when sudo asked for a password.
function Get-Unjudged([object[]]$Rows, [double]$Last) {
    $starts = (Get-Starts $Rows).Count
    if ($starts -gt 2) { return "started again $starts times" }
    if ([double]$Rows[-1].Minute -lt $Last - 10) { return "gone at minute $($Rows[-1].Minute)" }
    if (-not ($Rows | Where-Object { [double]$_.PrivateMB -gt 0 })) { return 'memory unread' }
}

# The median of $Values, by nearest rank, or null for none.
function Get-Middle([double[]]$Values) {
    if ($Values.Count -eq 0) { return $null }
    $sorted = [double[]]($Values | Sort-Object)
    $sorted[[Math]::Ceiling(0.5 * $sorted.Count) - 1]
}

# Each part's each counter, flat or growing, and its private memory within its budget. The overlay and the service, and with -Window the window, must have run
# long enough to be judged, or nothing was watched; another part seen too little, as the elevated service, which ends
# with its fix, or an agent's command, is only said to be.
function Get-Verdict([string]$Csv) {
    $rows = @(Import-Csv $Csv | Where-Object { [int]$_.Processes -gt 0 })
    $last = ($rows | ForEach-Object { [double]$_.Minute } | Measure-Object -Maximum).Maximum
    $groups = @($rows | Group-Object Part)
    # The system the run watched: only Linux reads Pss.
    $system = if ($rows | Where-Object { $_.PssMB -and [double]$_.PssMB -gt 0 }) { 'Linux' } else { 'Windows' }
    $required = @('Overlay', 'Service') + @(if ($Window) { 'Window' })
    $required | Where-Object { $groups.Name -notcontains $_ } | ForEach-Object { [pscustomobject]@{ Part = $_; Counter = '-'; Verdict = 'missing' } }
    foreach ($group in $groups) {
        $settled = @($group.Group | Where-Object { [double]$_.Minute -ge (Get-Settled $group.Group) })
        $fitted = @($settled | Where-Object { [double]$_.Minute -ge $last - $Fit })
        # The window is opened again each cycle, and closed at the end, so only the processes that run on are held to it.
        $unjudged = if ($group.Name -in 'Overlay', 'Service') { Get-Unjudged $group.Group $last }
        if ($unjudged) {
            [pscustomobject]@{ Part = $group.Name; Counter = '-'; Verdict = $unjudged }
            continue
        }
        if ($fitted.Count -lt 10) {
            $seen = if ($required -contains $group.Name) { 'too few samples' } else { 'seen too little to judge' }
            [pscustomobject]@{ Part = $group.Name; Counter = '-'; Verdict = "$seen ($($fitted.Count))" }
            continue
        }
        $x = [double[]]@($fitted | ForEach-Object { [double]$_.Minute })
        $span = ($x | Measure-Object -Maximum).Maximum - ($x | Measure-Object -Minimum).Minimum
        foreach ($counter in $counters) {
            $y = [double[]]@($fitted | ForEach-Object { [double]$_.$counter })
            $mean = ($y | Measure-Object -Average).Average
            if (($y | Measure-Object -Maximum).Maximum -eq 0) { continue }
            # Noise is the counter's floor, its share of the mean, or what the samples' own scatter allows, as a window
            # opened again, whose processes are new each time, scatters more than one that runs on.
            $line = Get-Fit $x $y
            $noise = [Math]::Max([Math]::Max($floors[$counter], $share * $mean), $sure * $line.SlopeError * $span)
            $spread = [Math]::Max($noise, $sure * $line.Scatter)
            $growth = $line.Slope * $span
            # Each half hour's median, which a leak raises and a spike does not, as of a GPUs' process replaced or one window that
            # loaded more: their highest failed runs that held flat.
            $middle = { param($from, $to) Get-Middle @($settled | Where-Object { [double]$_.Minute -gt $from -and [double]$_.Minute -le $to } |
                        ForEach-Object { [double]$_.$counter }) }
            $now = & $middle ($last - $recent) $last
            $before = & $middle ($last - 2 * $recent) ($last - $recent)
            $flat = $growth -le $noise -and ($null -eq $before -or $now -le $before + $spread)
            $budget = if ($counter -eq 'PrivateMB') { $budgets[$system][$group.Name] }
            [pscustomobject]@{
                Part = $group.Name; Counter = $counter; AtWarmUp = [Math]::Round([double]$settled[0].$counter, 1)
                AtEnd = [Math]::Round([double]$settled[-1].$counter, 1); PerHour = [Math]::Round($growth / $span * 60, 2)
                Growth = [Math]::Round($growth, 2); Noise = [Math]::Round($noise, 2); HalfHourNow = $now; HalfHourBefore = $before
                Verdict = if ($budget -and $now -gt $budget) { "over its $budget MB" } elseif ($flat) { 'flat' } else { 'GROWS' }
            }
        }
    }
}

if (-not $Judge) {
    $start = Get-Date
    $end = $start.AddMinutes($Minutes)
    $cycle = 5
    $open = 2
    $stuck = 0
    Write-Host "Watching thermi for $Minutes minutes into $Out"
    try {
        while ((Get-Date) -lt $end) {
            # Sampled before the window opens, so no sample reads one still loading.
            Write-Sample $start
            $minute = ((Get-Date) - $start).TotalMinutes
            if ($Window) {
                $inCycle = $minute % $cycle
                $shown = (Get-WindowIds).Count -gt 0
                if ($inCycle -lt $open -and -not $shown) { Open-Window }
                elseif ($inCycle -ge $open -and $shown) { $stuck += Close-Window }
            }
            $next = $start.AddSeconds([Math]::Ceiling(((Get-Date) - $start).TotalSeconds / $Every) * $Every)
            Start-Sleep -Milliseconds ([Math]::Max(0, ($next - (Get-Date)).TotalMilliseconds))
        }
    }
    finally { if ($Window) { $stuck += Close-Window } }
    $Judge = $Out
}

$verdict = @(Get-Verdict $Judge)
$verdict | Format-Table -AutoSize | Out-Host
if ($stuck) { Write-Host "The settings window did not close $stuck times, so the run tested less than it was to." }
if ($stuck -or ($verdict | Where-Object { $_.Verdict -ne 'flat' -and $_.Verdict -notlike 'seen too little*' })) { exit 1 }
