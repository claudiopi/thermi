#Requires -Version 7
<#
.SYNOPSIS
Watches thermi's processes for hours and fails when one of them grows: the check that thermi leaks nothing before a release.

.DESCRIPTION
thermi runs all day, so a leak of a few kilobytes a minute is gigabytes in a month: a run of 60 s, as measure.ps1's,
cannot see it. Once every -Every seconds for -Minutes, it writes one line per part of thermi to -Out, a CSV: the processes
it found, their private and resident memory, handles (on Linux, open files), threads, and on Windows GDI and USER objects,
on Linux Pss. A part is every process of one role, summed, so a child the host replaces, as the GPUs' process each 10
minutes, or a window opened again, stays one series.

Windows parts: the overlay, the settings window, its WebView2 processes, the thermi-sensors service, its GPUs' process,
and the thermi-elevated service while it runs. GDI and USER objects are read only in the session it runs in. Linux
parts: the overlay, the settings window, its WebKit processes, and the service; the service's Pss and open files are
read with `sudo -n` when this user may not read them.

With -Window it opens the settings window every 5 minutes and closes it 2 minutes later, as a person does: in the session
that shows the overlay, since a window opened from a service's or SSH's session draws on no desktop, and on Windows
unelevated, as thermi refuses to start elevated.

The verdict, which -Judge gives again on a CSV already written: after -WarmUp minutes, each part's each counter must stay
flat. A least squares line over the last -Fit minutes may grow, over those minutes, no more than the counter's noise:
2 MB of memory, 20 handles or files, 5 GDI or USER objects, 3 threads, 2 % of its mean, or three standard errors of
the line when more; and the median of the last 30 minutes may pass that of the 30 before by no more than that, or
three standard deviations of the samples around the line. A part started again once or twice, as the service restarted
by hand, is judged from -WarmUp minutes after its last start. Exits 1 when one grows.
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
$counters = 'PrivateMB', 'ResidentMB', 'PssMB', 'Handles', 'Gdi', 'User', 'Threads'
$floors = @{ PrivateMB = 2; ResidentMB = 2; PssMB = 2; Handles = 20; Gdi = 5; User = 5; Threads = 3 }
$share = 0.02
# How many standard errors, or deviations, a change must pass to be more than the samples' scatter.
$sure = 3
$recent = 30

if ($IsWindows) {
    Add-Type -Namespace ThermiSoak -Name Native -MemberDefinition (
        '[DllImport("kernel32.dll")] public static extern System.IntPtr OpenProcess(uint access, bool inherit, int id);' +
        '[DllImport("kernel32.dll")] public static extern bool CloseHandle(System.IntPtr handle);' +
        '[DllImport("user32.dll")] public static extern uint GetGuiResources(System.IntPtr process, uint flags);')
}

# Every process of $Roots and their children's children, by parent id.
function Get-Tree([object[]]$All, [int[]]$Roots) {
    $tree = [System.Collections.Generic.List[int]]::new()
    $Roots | Where-Object { $_ } | ForEach-Object { $tree.Add($_) }
    $grew = $true
    while ($grew) {
        $grew = $false
        foreach ($each in $All) {
            if ($tree.Contains([int]$each.Parent) -and -not $tree.Contains([int]$each.Id)) {
                $tree.Add([int]$each.Id)
                $grew = $true
            }
        }
    }
    @($tree | Where-Object { $Roots -notcontains $_ })
}

# The service's command lines are an administrator's to read: without, its one child is its GPUs' process, as in
# measure.ps1, and while an update's watchdog runs beside it, none is told apart.
function Get-GpuProcess([object[]]$All, $Service) {
    $children = @($All | Where-Object { $Service -and $_.Parent -eq $Service -and $_.Name -eq 'thermi-sensors.exe' })
    $named = @($children | Where-Object Line -Match '\s--gpus(\s|$)')
    if ($named.Count -eq 1) { $named[0].Id } elseif ($children.Count -eq 1 -and -not $children[0].Line) { $children[0].Id }
}

function Get-WindowsParts {
    $all = Get-CimInstance Win32_Process | ForEach-Object {
        [pscustomobject]@{ Id = [int]$_.ProcessId; Parent = [int]$_.ParentProcessId; Name = $_.Name; Path = $_.ExecutablePath; Line = "$($_.CommandLine)" }
    }
    $mine = @($all | Where-Object Path -EQ $Exe)
    $window = @($mine | Where-Object Line -Match '\ssettings(\s|$)' | ForEach-Object Id)
    $service = (Get-CimInstance Win32_Service -Filter "Name='thermi-sensors'" -ErrorAction SilentlyContinue).ProcessId
    $elevated = (Get-CimInstance Win32_Service -Filter "Name='thermi-elevated'" -ErrorAction SilentlyContinue).ProcessId
    [ordered]@{
        Overlay = @($mine | Where-Object Line -NotMatch '\s(settings|preview|cpu-load)(\s|$)' | ForEach-Object Id)
        Window = $window
        WebView2 = Get-Tree $all $window
        Service = @($service | Where-Object { $_ })
        'GPU process' = @(Get-GpuProcess $all $service)
        Elevated = @($elevated | Where-Object { $_ })
    }
}

function Get-LinuxParts {
    $all = Get-ChildItem /proc -Directory | Where-Object Name -Match '^\d+$' | ForEach-Object {
        $status = Get-Content "/proc/$($_.Name)/status" -Raw -ErrorAction SilentlyContinue
        if ($status -notmatch '(?m)^Name:\s+(\S+)[\s\S]*^PPid:\s+(\d+)') { return }
        $line = (Get-Content "/proc/$($_.Name)/cmdline" -Raw -ErrorAction SilentlyContinue) -replace "`0", ' '
        [pscustomobject]@{ Id = [int]$_.Name; Parent = [int]$Matches[2]; Name = $Matches[1]; Line = "$line" }
    }
    $mine = @($all | Where-Object { $_.Name -eq 'thermi' })
    $window = @($mine | Where-Object Line -Match '\ssettings(\s|$)' | ForEach-Object Id)
    [ordered]@{
        Overlay = @($mine | Where-Object Line -NotMatch '\s(settings|preview)(\s|$)' | ForEach-Object Id)
        Window = $window
        WebKit = Get-Tree $all $window
        Service = @($all | Where-Object Name -EQ 'thermi-sensors' | Where-Object Line -NotMatch '\s--' | ForEach-Object Id)
    }
}

# One process's counters on Windows, zero for what it may not read: GDI and USER objects need a handle that may query it.
function Get-WindowsCounters([int]$Id) {
    $process = Get-Process -Id $Id -ErrorAction SilentlyContinue
    if (-not $process) { return $null }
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
        $row = [ordered]@{ Time = $at.ToString('o'); Minute = [Math]::Round(($at - $Start).TotalMinutes, 2); Part = $part; Processes = $read.Count }
        $counters | ForEach-Object { $row[$_] = [Math]::Round($sums[$_], 2) }
        $row.Ids = $read -join ' '
        [pscustomobject]$row | Export-Csv $Out -Append
    }
}

function Get-WindowIds { @($(if ($IsWindows) { Get-WindowsParts } else { Get-LinuxParts }).Window) }

# The process started may only ask the running overlay, which starts the window as a child of its own.
function Open-Window { $null = Start-Process $Exe -ArgumentList 'settings' }

# Closed as a person closes it: its window on Windows, SIGTERM on Linux, which thermi takes as its own close.
function Close-Window {
    foreach ($id in Get-WindowIds) {
        $process = Get-Process -Id $id -ErrorAction SilentlyContinue
        if (-not $process) { continue }
        if ($IsWindows) { $null = $process.CloseMainWindow() } else { & kill -TERM $id }
        if (-not $process.WaitForExit(30000)) { Write-Host "The settings window $id did not close in 30 s." }
    }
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
function Get-Settled([object[]]$Rows) {
    $starts = @(for ($i = 1; $i -lt $Rows.Count; $i++) { if ($Rows[$i].Ids -ne $Rows[$i - 1].Ids) { [double]$Rows[$i].Minute } })
    if ($starts.Count -ge 1 -and $starts.Count -le 2) { $starts[-1] + $WarmUp } else { $WarmUp }
}

# The median of $Values, by nearest rank, or null for none.
function Get-Middle([double[]]$Values) {
    if ($Values.Count -eq 0) { return $null }
    $sorted = [double[]]($Values | Sort-Object)
    $sorted[[Math]::Ceiling(0.5 * $sorted.Count) - 1]
}

function Get-Verdict([string]$Csv) {
    $rows = @(Import-Csv $Csv | Where-Object { [int]$_.Processes -gt 0 })
    $last = ($rows | ForEach-Object { [double]$_.Minute } | Measure-Object -Maximum).Maximum
    foreach ($group in $rows | Group-Object Part) {
        $settled = @($group.Group | Where-Object { [double]$_.Minute -ge (Get-Settled $group.Group) })
        $fitted = @($settled | Where-Object { [double]$_.Minute -ge $last - $Fit })
        if ($fitted.Count -lt 10) {
            [pscustomobject]@{ Part = $group.Name; Counter = '-'; Verdict = "too few samples ($($fitted.Count))" }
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
            [pscustomobject]@{
                Part = $group.Name; Counter = $counter; AtWarmUp = [Math]::Round([double]$settled[0].$counter, 1)
                AtEnd = [Math]::Round([double]$settled[-1].$counter, 1); PerHour = [Math]::Round($growth / $span * 60, 2)
                Growth = [Math]::Round($growth, 2); Noise = [Math]::Round($noise, 2); HalfHourNow = $now; HalfHourBefore = $before
                Verdict = if ($flat) { 'flat' } else { 'GROWS' }
            }
        }
    }
}

if (-not $Judge) {
    $start = Get-Date
    $end = $start.AddMinutes($Minutes)
    $cycle = 5
    $open = 2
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
                elseif ($inCycle -ge $open -and $shown) { Close-Window }
            }
            $next = $start.AddSeconds([Math]::Ceiling(((Get-Date) - $start).TotalSeconds / $Every) * $Every)
            Start-Sleep -Milliseconds ([Math]::Max(0, ($next - (Get-Date)).TotalMilliseconds))
        }
    }
    finally { if ($Window) { Close-Window } }
    $Judge = $Out
}

$verdict = @(Get-Verdict $Judge)
$verdict | Format-Table -AutoSize | Out-Host
if ($verdict | Where-Object Verdict -NE 'flat') { exit 1 }
