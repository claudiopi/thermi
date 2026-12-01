#Requires -Version 7
<#
.SYNOPSIS
Measures what thermi's processes cost for a while: CPU as a percent of one core and private memory, for the overlay,
the settings window with its WebView2 processes, the sensor host and its GPUs' process, then checks each against its budget.

.DESCRIPTION
Budgets: the overlay under 48 MB private and 0.5 % of one core (docs/adr/0001-architecture.md), the window open and
idle under 1 % with its page's renderer (spec 002's R191; WebView2's browser, GPU and helper processes are reported apart); the
sensor host, the service or a per-user `--user`, under 80 MB private and 3 % of one core, its GPUs' process under 40 MB and 1 %,
and both under 110 MB and 3.5 % (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md). It measures what runs; with
-Window it opens the window of -Exe first, waits for it to settle and closes it after, if it opened it. Nothing is edited,
and the window reads the real settings as smoke-window.ps1's does. The service and its child run as LocalSystem, so their
CPU and memory are read from the performance counters, which need no administrator; the others from their processes. The
GPUs' process is the host's child: one that was replaced, ended or not running over the run, or a host that logged its
first line late or its death, fails it, as the GPUs then cost what was not measured. Exits 1 when a budget is broken,
or when the session was locked, behind its screen saver or switched away as the run started or ended, since the overlay
then draws nothing. Start it in front of a display that is on: one already off is not caught.
#>
param(
    # The thermi.exe whose overlay and window are measured; by default the one installed.
    [string]$Exe = (Join-Path $env:ProgramFiles 'thermi\thermi.exe'),
    [int]$Seconds = 60,
    # Open the window before measuring, and close it after.
    [switch]$Window,
    # How long the window has to load and settle before it is measured.
    [int]$Settle = 15
)

$ErrorActionPreference = 'Stop'
$percent = 100.0
$budgets = @{ Overlay = 0.5; Window = 1.0 }
$megabytes = @{ Overlay = 48 }
# The sensor host's, its GPUs' process's, and both together, tighter than the sum on purpose: megabytes, then % CPU.
$sensors = [ordered]@{ Service = 80, 3.0; 'GPU process' = 40, 1.0; 'Service and GPUs' = 110, 3.5 }
# What a host logs when its GPUs' process died or wrote its first line late (src/Thermi.Sensors.Windows/Gpus/GpuHost.cs).
$gpuTrouble = "The GPUs' process \d+ (ended|wrote no|wrote its first line|could not start)"
$userLog = Join-Path $env:LOCALAPPDATA 'thermi\thermi-sensors.log'

# The overlay draws nothing while nobody sees it, so a run behind a lock or a screen saver, or with the display off,
# would measure less than it costs: the display is kept from going off while it runs, and a session away as it starts
# or ends fails it. A display already off as it starts, or a lock that comes and goes within the run, is not caught.
Add-Type -Namespace ThermiMeasure -Name Session -MemberDefinition (
    '[DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);' +
    '[DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);')
$notPresent = 1
$displayOn = 0x80000002u
$asBefore = 0x80000000u

function Assert-Seen([string]$When) {
    $state = 0
    if ([ThermiMeasure.Session]::SHQueryUserNotificationState([ref]$state) -eq 0 -and $state -eq $notPresent) {
        throw "The session was locked, behind its screen saver or switched away $When, and the overlay drew nothing: measure in front of it."
    }
}

function Get-Thermi {
    $all = Get-CimInstance Win32_Process
    $mine = $all | Where-Object { $_.ExecutablePath -eq $Exe }
    $window = $mine | Where-Object { $_.CommandLine -match '\ssettings(\s|$)' }
    $overlay = $mine | Where-Object { $_.CommandLine -notmatch '\s(settings|preview|cpu-load)(\s|$)' }
    # The window's WebView2 processes: its browser process, a child of the window, and that one's children.
    $tree = [System.Collections.Generic.List[int]]::new()
    $window | ForEach-Object { $tree.Add([int]$_.ProcessId) }
    $grew = $true
    while ($grew) {
        $grew = $false
        foreach ($each in $all) {
            if ($tree.Contains([int]$each.ParentProcessId) -and -not $tree.Contains([int]$each.ProcessId)) {
                $tree.Add([int]$each.ProcessId)
                $grew = $true
            }
        }
    }
    # The window's budget holds it and its page's renderer; WebView2's browser, GPU and helper processes are reported apart.
    $renderers = $all | Where-Object { $tree.Contains([int]$_.ProcessId) -and $_.CommandLine -match '--type=renderer' } | ForEach-Object { [int]$_.ProcessId }
    $own = @(@($window.ProcessId) + @($renderers) | Where-Object { $_ })
    $rest = @($tree | Where-Object { $own -notcontains $_ })
    # The host: the service, or a per-user host when none runs; and its GPUs' process, the one thermi-sensors it started.
    $service = (Get-CimInstance Win32_Service -Filter "Name='thermi-sensors'" -ErrorAction SilentlyContinue).ProcessId
    if (-not $service) {
        $service = ($all | Where-Object { $_.Name -eq 'thermi-sensors.exe' -and $_.CommandLine -match '\s--user(\s|$)' } | Select-Object -First 1).ProcessId
    }
    $gpus = ($all | Where-Object { $_.Name -eq 'thermi-sensors.exe' -and $service -and $_.ParentProcessId -eq $service } | Select-Object -First 1).ProcessId
    [pscustomobject]@{ Overlay = @($overlay.ProcessId); Window = $own; WebView2 = $rest; Service = $service; Gpus = $gpus }
}

# What the host logged since the run started: the service in the Application log, a per-user host in its own file.
function Get-HostTrouble([datetime]$Since, [long]$From) {
    $events = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'thermi-sensors'; StartTime = $Since } -ErrorAction SilentlyContinue
    $lines = @($events | ForEach-Object Message)
    if (Test-Path $userLog) {
        $stream = [System.IO.FileStream]::new($userLog, 'Open', 'Read', 'ReadWrite, Delete')
        try {
            $null = $stream.Seek([Math]::Min($From, $stream.Length), 'Begin')
            $lines += ([System.IO.StreamReader]::new($stream)).ReadToEnd() -split "`n"
        }
        finally { $stream.Dispose() }
    }
    $lines | Where-Object { $_ -match $gpuTrouble }
}

function Get-Cpu([int[]]$Ids) {
    $sum = [TimeSpan]::Zero
    foreach ($id in $Ids) {
        $process = Get-Process -Id $id -ErrorAction SilentlyContinue
        # A process that ended, or one of WebView2's this user may not read, counts nothing.
        if ($process -and $null -ne $process.TotalProcessorTime) { $sum += $process.TotalProcessorTime }
    }
    $sum
}

function Get-Private([int[]]$Ids) {
    ($Ids | ForEach-Object { (Get-Process -Id $_ -ErrorAction SilentlyContinue).PrivateMemorySize64 } | Measure-Object -Sum).Sum / 1MB
}

# The counters' instance of a process, as "thermi-sensors" or "thermi-sensors#1".
function Get-Instance([int]$Id) {
    $samples = (Get-Counter '\Process(thermi-sensors*)\ID Process' -ErrorAction SilentlyContinue).CounterSamples
    $match = $samples | Where-Object { [int]$_.CookedValue -eq $Id } | Select-Object -First 1
    if ($match) { $match.InstanceName }
}

$opened = $null
if ($Window -and -not (Get-Thermi).Window) {
    # One settings window runs at a time, whichever thermi.exe opened it: asked of another, it only comes to the front,
    # and the window measured would be none.
    $other = Get-CimInstance Win32_Process -Filter "Name='thermi.exe'" |
        Where-Object { $_.ExecutablePath -ne $Exe -and $_.CommandLine -match '\ssettings(\s|$)' } | Select-Object -First 1
    if ($other) { throw "The settings window of $($other.ExecutablePath) is open; close it first." }
    $opened = Start-Process $Exe -ArgumentList 'settings' -PassThru
    Start-Sleep -Seconds $Settle
}

try {
    Assert-Seen 'as it started'
    $null = [ThermiMeasure.Session]::SetThreadExecutionState($displayOn)
    $found = Get-Thermi
    if ($Window -and -not $found.Window) { throw "No settings window of $Exe opened." }
    $instances = [ordered]@{}
    if ($found.Service) { $instances['Service'] = Get-Instance $found.Service }
    if ($found.Gpus) { $instances['GPU process'] = Get-Instance $found.Gpus }
    $parts = 'Overlay', 'Window', 'WebView2'
    $before = @{}; foreach ($part in $parts) { $before[$part] = Get-Cpu $found.$part }
    $since = Get-Date
    $logged = if (Test-Path $userLog) { (Get-Item $userLog).Length } else { 0 }
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $named = @($instances.Values | Where-Object { $_ })
    if ($named) {
        $paths = $named | ForEach-Object { "\Process($_)\% Processor Time", "\Process($_)\Private Bytes" }
        $samples = (Get-Counter $paths -SampleInterval 1 -MaxSamples $Seconds).CounterSamples
    }
    else {
        Start-Sleep -Seconds $Seconds
    }
    $elapsed = $clock.Elapsed.TotalSeconds
    $after = @{}; foreach ($part in $parts) { $after[$part] = Get-Cpu $found.$part }
    Assert-Seen 'as it ended'
    $trouble = @(Get-HostTrouble $since $logged)
    $replaced = $found.Service -and $found.Gpus -ne (Get-Thermi).Gpus

    $rows = foreach ($part in $parts) {
        if ($found.$part.Count -eq 0) { continue }
        $cpu = ($after.$part - $before.$part).TotalSeconds / $elapsed * $percent
        $budget = $budgets[$part]
        $memory = $megabytes[$part]
        $private = Get-Private $found.$part
        [pscustomobject]@{
            Part = $part; Processes = $found.$part.Count; CpuPercent = [Math]::Round($cpu, 2)
            PrivateMB = [Math]::Round($private, 1)
            Budget = (@($(if ($memory) { "$memory MB" }), $(if ($budget) { "$budget % CPU" })) | Where-Object { $_ }) -join ', '
            Within = (-not $budget -or $cpu -lt $budget) -and (-not $memory -or $private -lt $memory)
        }
    }
    foreach ($part in $sensors.Keys) {
        $of = if ($part -eq 'Service and GPUs') { @($instances.Values) } else { @($instances[$part]) }
        $of = @($of | Where-Object { $_ })
        if ($of.Count -eq 0 -or ($part -eq 'Service and GPUs' -and $of.Count -lt 2)) { continue }
        $mine = $samples | Where-Object { $path = $_.Path; $of | Where-Object { $path -like "*\process($_)\*" } }
        # Each second's sum over the processes, averaged: a sample is one process's at one second.
        $cpu = ($mine | Where-Object Path -like '*% processor time' | Measure-Object CookedValue -Sum).Sum / $Seconds
        $private = ($mine | Where-Object Path -like '*private bytes' | Measure-Object CookedValue -Sum).Sum / $Seconds / 1MB
        $memory, $budget = $sensors[$part]
        $rows = @($rows) + [pscustomobject]@{
            Part = $part; Processes = $of.Count; CpuPercent = [Math]::Round($cpu, 2); PrivateMB = [Math]::Round($private, 1)
            Budget = "$memory MB, $budget % CPU"; Within = $private -lt $memory -and $cpu -lt $budget
        }
    }
    Write-Host "thermi over $([Math]::Round($elapsed)) s, CPU as a percent of one core, from $Exe"
    $rows | Format-Table -AutoSize | Out-Host
    if ($found.Service -and -not $found.Gpus) { Write-Host 'The sensor host runs no GPUs'' process.' }
    if ($replaced) { Write-Host 'The GPUs'' process was replaced or ended during the run.' }
    $trouble | ForEach-Object { Write-Host "The sensor host logged: $_" }
    if (($rows | Where-Object { -not $_.Within }) -or ($found.Service -and -not $found.Gpus) -or $replaced -or $trouble) { exit 1 }
}
finally {
    $null = [ThermiMeasure.Session]::SetThreadExecutionState($asBefore)
    if ($opened -and -not $opened.HasExited) {
        $opened.Refresh()
        $opened.CloseMainWindow() | Out-Null
    }
}
