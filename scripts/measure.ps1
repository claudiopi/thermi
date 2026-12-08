#Requires -Version 7
<#
.SYNOPSIS
Measures what thermi's processes cost for a while: CPU as a percent of one core and private memory, for the overlay,
the settings window with its WebView2 processes, the sensor host and its CPU's and GPUs' processes, then checks each against
its budget.

.DESCRIPTION
Budgets: the overlay under 48 MB private and 0.5 % of one core (docs/adr/0001-architecture.md), the window open and
idle under 1 % with its page's renderer (spec 002's R191; WebView2's browser, GPU and helper processes are reported apart); the
sensor host, the service or a per-user `--user`, under 80 MB private and 3 % of one core, its GPUs' process under 48 MB and 1 %
for each GPU it reads, as `thermi-cli sensors` beside -Exe counts them, its CPU's process under 30 MB and 1 %, and the three
under 110 MB and 2.5 % plus 1 % for each GPU (docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md,
docs/adr/0030-the-cpu-is-read-in-a-process-of-its-own.md). It measures what runs; with
-Window it opens the window of -Exe first, waits for it to settle and closes it after, if it opened it. Nothing is edited,
and the window reads the real settings as smoke-window.ps1's does. The service and its children run as LocalSystem, so
their CPU and memory are read from the performance counters by process id, which need no administrator; the others from
their processes. Each child is told by the process id the host's log gives as it starts it, as only an administrator reads
the service's command lines. One that was replaced, ended or not running over the run, or a host that logged, since the
first child started, a child's death, a first line late, a refused MMCSS class or a line too long, fails it, as the
children then cost what was not measured. Exits 1 when a budget is broken,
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
. (Join-Path $PSScriptRoot 'thermi-processes.ps1')
$percent = 100.0
$budgets = @{ Overlay = 0.5; Window = 1.0 }
$megabytes = @{ Overlay = 48 }
# The sensor host's, its GPUs' and CPU's processes', and the three together, tighter than the sum on purpose: megabytes,
# then % CPU, the GPUs' per GPU, as each vendor's library and Direct3D's statistics cost each GPU its own.
$sensors = [ordered]@{ Service = 80, 3.0; 'GPU process' = 48, 0.0; 'CPU process' = 30, 1.0; 'All three' = 110, 2.5 }
$perGpu = 1.0
# What a host logs when a child died, wrote its first line late, stays after it was ended, was refused MMCSS's class or
# wrote a line too long (src/Thermi.Sensors.Windows/Children/ChildHost.cs).
$childTrouble = "The (GPUs'|CPU's) process (\d+ (ended|wrote no|wrote its first line|wrote a line longer|is still there|could not join)|could not start)"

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
    $found = Find-Thermi $Exe
    # The window's budget holds it and its page's renderer; WebView2's browser, GPU and helper processes are reported apart.
    $renderers = $found.All | Where-Object { $found.Tree -contains [int]$_.ProcessId -and $_.CommandLine -match '--type=renderer' } |
        ForEach-Object { [int]$_.ProcessId }
    $own = @(@($found.Window) + @($renderers) | Where-Object { $_ })
    $rest = @($found.Tree | Where-Object { $own -notcontains $_ })
    if ($found.Children -gt 2 -and -not ($found.Gpus -and $found.Cpu)) {
        throw "The sensor host runs $($found.Children) processes; run it again as administrator, or once they are two."
    }
    [pscustomobject]@{
        Overlay = $found.Overlay; Window = $own; WebView2 = $rest; Service = $found.Service
        Gpus = $found.Gpus.ProcessId; Cpu = $found.Cpu.ProcessId
        Started = @($found.Gpus.CreationDate, $found.Cpu.CreationDate) | Where-Object { $_ } | Sort-Object | Select-Object -First 1
    }
}

# What the host logged of its children since $Since.
function Get-HostTrouble([datetime]$Since) { Get-HostLog $Since | Where-Object Text -Match $childTrouble | ForEach-Object Text }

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

# The GPUs the service reads, as `thermi-cli sensors` lists them; at least one, as a budget of none would fail any child.
function Get-GpuCount {
    $cli = Join-Path (Split-Path $Exe) 'thermi-cli.exe'
    $listed = try { & $cli sensors | ConvertFrom-Json } catch { $null }
    [Math]::Max(1, @($listed.devices | Where-Object kind -eq 'gpu').Count)
}

# The counters' instance of a process, by its id, which another thermi-sensors starting or ending never renumbers.
function Get-Instance([int]$Id) { "thermi-sensors:$Id" }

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
    $gpus = Get-GpuCount
    $instances = [ordered]@{}
    if ($found.Service) { $instances['Service'] = Get-Instance $found.Service }
    if ($found.Gpus) { $instances['GPU process'] = Get-Instance $found.Gpus }
    if ($found.Cpu) { $instances['CPU process'] = Get-Instance $found.Cpu }
    $parts = 'Overlay', 'Window', 'WebView2'
    $before = @{}; foreach ($part in $parts) { $before[$part] = Get-Cpu $found.$part }
    $since = if ($found.Started) { $found.Started.AddSeconds(-1) } else { Get-Date }
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $named = @($instances.Values | Where-Object { $_ })
    if ($named) {
        $paths = $named | ForEach-Object { "\Process V2($_)\% Processor Time", "\Process V2($_)\Private Bytes" }
        # A process that ends meanwhile, as a child replaced, ends its series: the run then fails as replaced.
        $samples = (Get-Counter $paths -SampleInterval 1 -MaxSamples $Seconds -ErrorAction SilentlyContinue).CounterSamples
    }
    else {
        Start-Sleep -Seconds $Seconds
    }
    $elapsed = $clock.Elapsed.TotalSeconds
    $after = @{}; foreach ($part in $parts) { $after[$part] = Get-Cpu $found.$part }
    Assert-Seen 'as it ended'
    $trouble = @(Get-HostTrouble $since)
    $now = try { Get-Thermi } catch { $null }
    $replaced = $found.Service -and ($found.Gpus -ne $now.Gpus -or $found.Cpu -ne $now.Cpu)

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
        $of = if ($part -eq 'All three') { @($instances.Values) } else { @($instances[$part]) }
        $of = @($of | Where-Object { $_ })
        if ($of.Count -eq 0 -or ($part -eq 'All three' -and $of.Count -lt 3)) { continue }
        $mine = $samples | Where-Object { $path = $_.Path; $of | Where-Object { $path -like "*\process v2($_)\*" } }
        # Each second's sum over the processes, averaged: a sample is one process's at one second.
        $cpu = ($mine | Where-Object Path -like '*% processor time' | Measure-Object CookedValue -Sum).Sum / $Seconds
        $private = ($mine | Where-Object Path -like '*private bytes' | Measure-Object CookedValue -Sum).Sum / $Seconds / 1MB
        $memory, $budget = $sensors[$part]
        if ($part -in 'GPU process', 'All three') { $budget += $perGpu * $gpus }
        # A counter that could not be read gives nothing, or 0 with a bad status: a series with seconds missing measures none.
        $whole = @($mine | Where-Object Status -eq 0).Count -ge $of.Count * 2 * $Seconds
        $rows = @($rows) + [pscustomobject]@{
            Part = $part; Processes = $of.Count; CpuPercent = [Math]::Round($cpu, 2); PrivateMB = [Math]::Round($private, 1)
            Budget = "$memory MB, $budget % CPU"; Within = $whole -and $private -lt $memory -and $cpu -lt $budget
        }
    }
    Write-Host "thermi over $([Math]::Round($elapsed)) s, CPU as a percent of one core, from $Exe, with $gpus GPU(s) read"
    $rows | Format-Table -AutoSize | Out-Host
    $missing = $found.Service -and -not ($found.Gpus -and $found.Cpu)
    if ($missing) { Write-Host 'The sensor host runs no GPUs'' or no CPU''s process, or its log does not say which is which.' }
    # The host replaces the GPUs' every 10 minutes, so about one run in ten meets that: run it again.
    if ($replaced) { Write-Host 'A child of the sensor host was replaced or ended during the run: run it again, and if again, look at the host''s log.' }
    $trouble | ForEach-Object { Write-Host "The sensor host logged: $_" }
    if (($rows | Where-Object { -not $_.Within }) -or $missing -or $replaced -or $trouble) { exit 1 }
}
finally {
    $null = [ThermiMeasure.Session]::SetThreadExecutionState($asBefore)
    if ($opened -and -not $opened.HasExited) {
        $opened.Refresh()
        $opened.CloseMainWindow() | Out-Null
    }
}
