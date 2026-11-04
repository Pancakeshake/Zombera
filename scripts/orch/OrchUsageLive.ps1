# OrchUsageLive.ps1 - is a run still alive? Read-only process and file checks.
# Windows PowerShell 5.1 only. Nothing here stops a process.

function Test-OrchUsageLiveMarker {
    param([int] $ProcId, [string] $Marker)
    if ($ProcId -le 0) { return $false }
    $cim = $null
    try { $cim = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcId" -ErrorAction SilentlyContinue } catch { }
    if ($null -eq $cim) { return $false }
    $cmd = [string]$cim.CommandLine
    if ([string]::IsNullOrWhiteSpace($cmd)) { return $false }
    return ($cmd.IndexOf($Marker, [StringComparison]::OrdinalIgnoreCase) -ge 0)
}

# A host can start the run in-process, so the marker may live in a child's command line.
function Test-OrchUsageDescendantLiveMarker {
    param([int] $ProcId, [string] $Marker)
    if ($ProcId -le 0 -or [string]::IsNullOrWhiteSpace($Marker)) { return $false }
    $all = @()
    try { $all = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue) } catch { return $false }
    if ($all.Count -eq 0) { return $false }
    $children = @{}
    foreach ($p in $all) {
        $parent = [int]$p.ParentProcessId
        if ($children.ContainsKey($parent)) { $children[$parent] = @($children[$parent]) + $p }
        else { $children[$parent] = @($p) }
    }
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($ProcId)
    $seen = @{}
    while ($queue.Count -gt 0) {
        $id = [int]$queue.Dequeue()
        if ($seen.ContainsKey($id)) { continue }
        $seen[$id] = $true
        if (-not $children.ContainsKey($id)) { continue }
        foreach ($child in $children[$id]) {
            $cmd = [string]$child.CommandLine
            if ($cmd.IndexOf($Marker, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true }
            $queue.Enqueue([int]$child.ProcessId)
        }
    }
    return $false
}

# Running when the pid is alive and any of: its command line has the marker, a descendant
# has it, or one of the run's event files was written within the window. A dead pid is
# stopped even when an event file was written a moment ago; a reused live pid is stopped
# when its marker is gone and nothing has been written for longer than the window.
function Test-OrchUsageRunLive {
    param([int] $ProcId, [string] $Marker, [string] $Folder,
        [DateTime] $NowUtc = ([DateTime]::UtcNow), [int] $FreshSeconds = 120)
    if ($ProcId -le 0) { return $false }
    $alive = $false
    try { $alive = ($null -ne (Get-Process -Id $ProcId -ErrorAction SilentlyContinue)) } catch { }
    if (-not $alive) { return $false }
    if (Test-OrchUsageLiveMarker $ProcId $Marker) { return $true }
    if (Test-OrchUsageDescendantLiveMarker $ProcId $Marker) { return $true }
    if (-not [string]::IsNullOrWhiteSpace($Folder)) {
        foreach ($name in @('events.ndjson', 'live-guard.ndjson', 'live-writes.ndjson')) {
            $path = Join-Path $Folder $name
            if (-not [IO.File]::Exists($path)) { continue }
            $age = $null
            try { $age = ($NowUtc - ([IO.FileInfo]$path).LastWriteTimeUtc).TotalSeconds } catch { }
            if ($null -ne $age -and $age -le $FreshSeconds) { return $true }
        }
    }
    return $false
}
