<#
    Process-tree helpers for Restart-Unity.ps1, dot-sourced so they can be tested
    without Unity. Only Stop-ProcessDescendants touches a process.
#>

function Get-ProcessSnapshot {
    try {
        $rows = @(Get-CimInstance Win32_Process -ErrorAction Stop | ForEach-Object {
            $created = $_.CreationDate
            if ($created -isnot [datetime]) {
                $created = [Management.ManagementDateTimeConverter]::ToDateTime([string]$created)
            }
            [pscustomobject]@{
                ProcessId       = [int]$_.ProcessId
                ParentProcessId = [int]$_.ParentProcessId
                Name            = [string]$_.Name
                CreationUtc     = $created.ToUniversalTime()
            }
        })
        return ,$rows
    } catch {
        return $null
    }
}

function Get-ProcessChildIndex {
    param([object[]]$Snapshot)

    $byParent = @{}
    foreach ($row in @($Snapshot)) {
        if ($null -eq $row -or $null -eq $row.CreationUtc) { continue }
        $parentId = [int]$row.ParentProcessId
        if (-not $byParent.ContainsKey($parentId)) {
            $byParent[$parentId] = [System.Collections.Generic.List[object]]::new()
        }
        $byParent[$parentId].Add($row)
    }
    return $byParent
}

function Get-ProcessDescendants {
    param(
        [int]$RootId,
        [datetime]$RootCreationUtc,
        [object[]]$Snapshot,
        [string[]]$KeepName = @()
    )

    $byParent = Get-ProcessChildIndex -Snapshot $Snapshot

    # Visited set is the only loop guard needed: a PID reuse cycle or a
    # self-parent row is seen once and never queued again.
    $visited = [System.Collections.Generic.HashSet[int]]::new()
    $null = $visited.Add($RootId)
    $queue = [System.Collections.Generic.Queue[object]]::new()
    $queue.Enqueue([pscustomobject]@{ Id = $RootId; CreationUtc = $RootCreationUtc; Depth = 0 })
    $descendants = [System.Collections.Generic.List[object]]::new()

    while ($queue.Count -gt 0) {
        $current = $queue.Dequeue()
        if (-not $byParent.ContainsKey($current.Id)) { continue }
        foreach ($row in $byParent[$current.Id]) {
            $childId = [int]$row.ProcessId
            if ($visited.Contains($childId)) { continue }
            if ($KeepName -contains $row.Name) { continue }
            if ($row.CreationUtc -lt $current.CreationUtc) { continue }
            $null = $visited.Add($childId)
            $child = [pscustomobject]@{
                ProcessId       = $childId
                ParentProcessId = [int]$row.ParentProcessId
                Name            = [string]$row.Name
                CreationUtc     = $row.CreationUtc
                Depth           = $current.Depth + 1
            }
            $descendants.Add($child)
            $queue.Enqueue([pscustomobject]@{
                Id = $childId; CreationUtc = $row.CreationUtc; Depth = $current.Depth + 1
            })
        }
    }

    return @($descendants | Sort-Object Depth, ProcessId)
}

function Stop-ProcessDescendants {
    param([object[]]$Descendants)

    $rows = [System.Collections.Generic.List[object]]::new()
    foreach ($d in @($Descendants | Sort-Object Depth -Descending)) {
        $result = $null
        try {
            $proc = Get-Process -Id ([int]$d.ProcessId) -ErrorAction SilentlyContinue
            if ($null -eq $proc) {
                $result = 'gone'
            } elseif ([math]::Abs(($proc.StartTime.ToUniversalTime() - $d.CreationUtc).TotalSeconds) -gt 1) {
                $result = 'changed'
            } else {
                Stop-Process -Id $proc.Id -Force -ErrorAction Stop
                $result = 'stopped'
            }
        } catch {
            $result = "failed: $($_.Exception.Message)"
        }
        $rows.Add([pscustomobject]@{
            ProcessId = [int]$d.ProcessId
            Name      = [string]$d.Name
            Result    = $result
        })
    }

    return @($rows)
}
