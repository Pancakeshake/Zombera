# OrchProcessTree.ps1 - the one safe process-tree read and stop for orch and agents.
# Windows PowerShell 5.1 only.
#
# A dead PID is reused, and a process whose parent has exited keeps the old Parent id.
# So a process is a child only when its parent id matches AND it was created at or after
# that parent. The current process and its real ancestors are never in a tree. One process
# table snapshot serves a whole call. A caller that passes -StartedAfter also rejects a
# reused root: the live process must have been created at or after that time.
#
# -ProcessTable is the seam for tests: a fake table selects PIDs and Stop returns them
# without touching any real process. Each row needs ProcessId, ParentProcessId, CreationDate.

function ConvertTo-OrchProcessTreeTime {
    param($Value)
    if ($null -eq $Value) { return $null }
    try { $d = [datetime]$Value } catch { return $null }
    if ($d.Kind -eq [DateTimeKind]::Utc) { return $d }
    return [datetime]::SpecifyKind($d, [DateTimeKind]::Local).ToUniversalTime()
}

function Get-OrchProtectedProcessIds {
    param([object[]] $Table, [int] $CurrentId)
    if ($CurrentId -le 0) { $CurrentId = $PID }
    $protected = @{}
    $current = [int]$CurrentId
    $protected[$current] = $true
    for ($i = 0; $i -lt 128; $i++) {
        $row = @($Table | Where-Object { [int]$_.ProcessId -eq $current } | Select-Object -First 1)
        if ($row.Count -eq 0) { break }
        $row = $row[0]
        $parentId = [int]$row.ParentProcessId
        if ($parentId -le 0 -or $protected.ContainsKey($parentId)) { break }
        $parent = @($Table | Where-Object { [int]$_.ProcessId -eq $parentId } | Select-Object -First 1)
        if ($parent.Count -eq 0) { break }
        $parent = $parent[0]
        $parentTime = ConvertTo-OrchProcessTreeTime $parent.CreationDate
        $childTime = ConvertTo-OrchProcessTreeTime $row.CreationDate
        # A real parent is never younger than its child. A younger one is a reused PID.
        if ($null -eq $parentTime -or $null -eq $childTime -or $parentTime -gt $childTime) { break }
        $protected[$parentId] = $true
        $current = $parentId
    }
    return $protected
}

function Get-OrchProcessTreeCore {
    param([int] $RootId, [datetime] $StartedAfter, [object[]] $ProcessTable, [bool] $ProcessTableBound)

    $table = if ($ProcessTableBound) { @($ProcessTable) } else { @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue) }
    if ($RootId -le 0) { return @() }

    $protected = Get-OrchProtectedProcessIds -Table $table -CurrentId $PID
    if ($protected.ContainsKey($RootId)) { return @() }

    $root = @($table | Where-Object { [int]$_.ProcessId -eq $RootId } | Select-Object -First 1)
    if ($root.Count -eq 0) { return @() }
    $root = $root[0]
    $rootTime = ConvertTo-OrchProcessTreeTime $root.CreationDate
    if ($null -eq $rootTime) { return @() }
    if ($StartedAfter -ne [datetime]::MinValue) {
        $after = ConvertTo-OrchProcessTreeTime $StartedAfter
        if ($null -eq $after -or $rootTime -lt $after) { return @() }
    }

    $visited = @{}
    $ordered = New-Object System.Collections.ArrayList
    $queue = New-Object System.Collections.Queue
    $visited[$RootId] = $true
    $queue.Enqueue($root)
    while ($queue.Count -gt 0) {
        $parent = $queue.Dequeue()
        [void]$ordered.Add($parent)
        $parentTime = ConvertTo-OrchProcessTreeTime $parent.CreationDate
        foreach ($p in $table) {
            $childId = [int]$p.ProcessId
            if ($visited.ContainsKey($childId) -or $protected.ContainsKey($childId)) { continue }
            if ([int]$p.ParentProcessId -ne [int]$parent.ProcessId) { continue }
            $childTime = ConvertTo-OrchProcessTreeTime $p.CreationDate
            if ($null -eq $childTime -or $null -eq $parentTime -or $childTime -lt $parentTime) { continue }
            $visited[$childId] = $true
            $queue.Enqueue($p)
        }
    }
    return @($ordered)
}

function Get-OrchProcessTree {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][int] $RootId,
        [datetime] $StartedAfter = [datetime]::MinValue,
        [object[]] $ProcessTable
    )
    $bound = $PSBoundParameters.ContainsKey('ProcessTable')
    return @(Get-OrchProcessTreeCore -RootId $RootId -StartedAfter $StartedAfter -ProcessTable $ProcessTable -ProcessTableBound $bound)
}

function Stop-OrchProcessTree {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][int] $RootId,
        [datetime] $StartedAfter = [datetime]::MinValue,
        [object[]] $ProcessTable
    )
    $bound = $PSBoundParameters.ContainsKey('ProcessTable')
    $tree = @(Get-OrchProcessTreeCore -RootId $RootId -StartedAfter $StartedAfter -ProcessTable $ProcessTable -ProcessTableBound $bound)
    $ids = @($tree | ForEach-Object { [int]$_.ProcessId })
    if ($ids.Count -eq 0) { return @() }
    [array]::Reverse($ids)

    $stopped = New-Object System.Collections.ArrayList
    foreach ($procId in $ids) {
        if ($bound) { [void]$stopped.Add([int]$procId); continue }
        try {
            Stop-Process -Id $procId -Force -ErrorAction Stop
            [void]$stopped.Add([int]$procId)
        } catch { }
    }
    return @($stopped)
}
