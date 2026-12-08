<#
.SYNOPSIS
thermi's processes on Windows, as scripts/measure.ps1 and scripts/soak.ps1 find them, dot-sourced by both.
#>

# Every process of $Roots and their children's children, by parent id, the roots left out.
function Get-Descendants([object[]]$All, [int[]]$Roots) {
    $tree = [System.Collections.Generic.List[int]]::new()
    $Roots | Where-Object { $_ } | ForEach-Object { $tree.Add($_) }
    $grew = $true
    while ($grew) {
        $grew = $false
        foreach ($each in $All) {
            if ($tree.Contains([int]$each.ParentProcessId) -and -not $tree.Contains([int]$each.ProcessId)) {
                $tree.Add([int]$each.ProcessId)
                $grew = $true
            }
        }
    }
    @($tree | Where-Object { $Roots -notcontains $_ })
}

# What the sensor host logged since $Since, each line with when: the service in the Application log, whose source only a
# machine install registers, and a per-user host in its own file and those it rolled to, each line opening with when, with
# its offset, as ThermiLog writes it.
function Get-HostLog([datetimeoffset]$Since = [datetimeoffset]::MinValue) {
    $at = [datetimeoffset]::MinValue
    $filter = @{ LogName = 'Application'; ProviderName = 'thermi-sensors' }
    if ($Since -gt [datetimeoffset]::MinValue) { $filter.StartTime = $Since.LocalDateTime }
    try {
        Get-WinEvent -FilterHashtable $filter -ErrorAction Stop | ForEach-Object { [pscustomobject]@{ At = $_.TimeCreated; Text = $_.Message } }
    }
    catch { }
    foreach ($log in @(Get-ChildItem (Join-Path $env:LOCALAPPDATA 'thermi') -Filter 'thermi-sensors*.log' -ErrorAction SilentlyContinue)) {
        $stream = [System.IO.FileStream]::new($log.FullName, 'Open', 'Read', 'ReadWrite, Delete')
        try { $text = [System.IO.StreamReader]::new($stream).ReadToEnd() }
        finally { $stream.Dispose() }
        foreach ($line in $text -split "`n") {
            if ($line.Length -gt 30 -and [datetimeoffset]::TryParseExact($line.Substring(0, 30), 'yyyy-MM-dd HH:mm:ss.fff zzz', $null, 'None', [ref]$at) -and
                $at -ge $Since) {
                [pscustomobject]@{ At = $at.LocalDateTime; Text = $line }
            }
        }
    }
}

# The host's child of a kind, "CPU's" or "GPUs'": by its command line where this user may read it, else by the process id
# the host's last line of its start gives, the line src/Thermi.Sensors.Windows/Children/ChildHost.cs writes. Ids are
# reused, so the process must be thermi-sensors.exe, a child of the host, and started no later than that line.
function Find-Child([object[]]$Children, [object[]]$Log, [string]$Kind, [string]$Argument) {
    $named = @($Children | Where-Object { $_.CommandLine -match "\s$Argument(\s|$)" })
    if ($named.Count -eq 1) { return $named[0] }
    $started = $Log | Where-Object { $_.Text -match "The $Kind process (\d+) started\." } | Sort-Object At | Select-Object -Last 1
    if (-not $started -or $started.Text -notmatch "The $Kind process (\d+) started\.") { return $null }
    $id = [int]$Matches[1]
    $Children | Where-Object { [int]$_.ProcessId -eq $id -and $_.CreationDate -le $started.At.AddSeconds(1) } | Select-Object -First 1
}

# What runs of the thermi.exe $Exe: its overlays, its settings window and the window's WebView2 processes; the sensor host,
# the service or, with none, a per-user `--user` host; and the host's CPU's and GPUs' processes, Cpu and Gpus, either null
# when it cannot be told; Children says how many children the host runs.
function Find-Thermi([string]$Exe) {
    $all = @(Get-CimInstance Win32_Process)
    $mine = @($all | Where-Object { $_.ExecutablePath -eq $Exe })
    $window = @($mine | Where-Object { $_.CommandLine -match '\ssettings(\s|$)' } | ForEach-Object { [int]$_.ProcessId })
    # The verbs that start no overlay: the window, a picture, a CPU load, and the elevated service's helper.
    $overlay = @($mine | Where-Object { $_.CommandLine -notmatch '\s(settings|preview|cpu-load|elevated)(\s|$)' } | ForEach-Object { [int]$_.ProcessId })
    $service = (Get-CimInstance Win32_Service -Filter "Name='thermi-sensors'" -ErrorAction SilentlyContinue).ProcessId
    if (-not $service) {
        $service = ($all | Where-Object { $_.Name -eq 'thermi-sensors.exe' -and $_.CommandLine -match '\s--user(\s|$)' } | Select-Object -First 1).ProcessId
    }
    $children = @($all | Where-Object { $_.Name -eq 'thermi-sensors.exe' -and $service -and $_.ParentProcessId -eq $service })
    $log = if ($children) { @(Get-HostLog) } else { @() }
    [pscustomobject]@{
        All = $all; Overlay = $overlay; Window = $window; Tree = @(Get-Descendants $all $window)
        Service = $service; Children = $children.Count
        Cpu = Find-Child $children $log "CPU's" '--cpu'
        Gpus = Find-Child $children $log "GPUs'" '--gpus'
    }
}
