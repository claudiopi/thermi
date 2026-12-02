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

# What runs of the thermi.exe $Exe: its overlays, its settings window and the window's WebView2 processes; the sensor host,
# the service or, with none, a per-user `--user` host; and the host's GPUs' process. The service's command lines are an
# administrator's to read: without, a lone child of the host is taken as its GPUs', and two, as while an update's watchdog
# runs, are told apart only by them, so Gpus is then null and Children says how many there are.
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
    $named = @($children | Where-Object { $_.CommandLine -match '\s--gpus(\s|$)' })
    $gpus = if ($named.Count -eq 1) { $named[0] } elseif ($children.Count -eq 1 -and -not $children[0].CommandLine) { $children[0] }
    [pscustomobject]@{
        All = $all; Overlay = $overlay; Window = $window; Tree = @(Get-Descendants $all $window)
        Service = $service; Gpus = $gpus; Children = $children.Count
    }
}
