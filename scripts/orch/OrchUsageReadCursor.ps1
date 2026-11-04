# OrchUsageReadCursor.ps1 - load the incremental cursor written by Update-OrchUsage.
# Kept separate from OrchUsageRead.ps1 so the reader stays under 500 lines.

function Read-OrchUsageHourMap {
    param($Node)
    $map = @{}
    if ($null -eq $Node) { return $map }
    foreach ($p in @($Node.PSObject.Properties)) {
        $h = $p.Value
        $map[[string]$p.Name] = @{
            messages = Get-OrchUsageLong $h.messages; input = Get-OrchUsageLong $h.input
            cacheWrite = Get-OrchUsageLong $h.cacheWrite; cacheRead = Get-OrchUsageLong $h.cacheRead
            output = Get-OrchUsageLong $h.output
        }
    }
    return $map
}

function Read-OrchUsageCursor {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'cursor.json'
    $cursor = @{ version = 4; seen = @(); files = @{} }
    if (-not [IO.File]::Exists($path)) { return $cursor }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $obj -or $null -eq $obj.files) { return $cursor }
        # Version 1 stored raw ids per file; version 2 stores one global hash set; version 3
        # adds hourly and per-model buckets. Old aggregates are valid, only the new buckets
        # are empty for bytes already read (they fill from the next appended lines).
        $legacy = $true
        if ($null -ne $obj.PSObject.Properties['version']) {
            $legacy = ([int]$obj.version -lt 2)
        }
        foreach ($p in @($obj.files.PSObject.Properties)) {
            $src = $p.Value
            $kind = [string]$src.kind
            if ([string]::IsNullOrWhiteSpace($kind)) { $kind = 'transcript' }
            $project = [string]$src.project
            $rec = New-OrchUsageFileRecord $kind $project
            $rec.size = Get-OrchUsageLong $src.size
            $rec.offset = Get-OrchUsageLong $src.offset
            # rec.ids is only the ids this file contributed; the skip test is the global
            # set. Keeping the contribution list lets a shrunk file return its ids first.
            $rec.ids = @()
            if ($null -ne $src.ids) {
                foreach ($id in @($src.ids)) {
                    $stored = [string]$id
                    if ($legacy) { $stored = Get-OrchUsageIdHash $stored }
                    if (-not [string]::IsNullOrWhiteSpace($stored)) { $rec.ids += $stored }
                }
            }
            if ($null -ne $src.agg) {
                $a = $src.agg
                $rec.agg.id = [string]$a.id
                $rec.agg.project = [string]$a.project
                $rec.agg.cwd = [string]$a.cwd
                $rec.agg.branch = [string]$a.branch
                $rec.agg.first = [string]$a.first
                $rec.agg.last = [string]$a.last
                foreach ($n in @('messages', 'input', 'cacheWrite', 'cacheRead', 'output', 'thinking')) {
                    $rec.agg[$n] = Get-OrchUsageLong $a.$n
                }
                if ($null -ne $a.days) {
                    foreach ($dp in @($a.days.PSObject.Properties)) {
                        $d = $dp.Value
                        $rec.agg.days[$dp.Name] = @{
                            messages = Get-OrchUsageLong $d.messages; input = Get-OrchUsageLong $d.input
                            cacheWrite = Get-OrchUsageLong $d.cacheWrite; cacheRead = Get-OrchUsageLong $d.cacheRead
                            output = Get-OrchUsageLong $d.output; thinking = Get-OrchUsageLong $d.thinking
                        }
                    }
                }
                $rec.agg.hours = Read-OrchUsageHourMap $a.hours
                if ($null -ne $a.dayModels) {
                    foreach ($dp in @($a.dayModels.PSObject.Properties)) {
                        $dm = $dp.Value
                        $rec.agg.dayModels[[string]$dp.Name] = @{
                            messages = Get-OrchUsageLong $dm.messages; input = Get-OrchUsageLong $dm.input
                            cacheWrite = Get-OrchUsageLong $dm.cacheWrite; cacheRead = Get-OrchUsageLong $dm.cacheRead
                            output = Get-OrchUsageLong $dm.output
                        }
                    }
                }
            }
            if ($null -ne $src.run) {
                foreach ($n in @('input', 'output', 'cacheRead', 'cacheWrite', 'total', 'steps')) {
                    $rec.run[$n] = Get-OrchUsageLong $src.run.$n
                }
                $rec.run.hours = Read-OrchUsageHourMap $src.run.hours
            }
            $rec.pending = @{}
            if ($null -ne $src.pending) {
                foreach ($pp in @($src.pending.PSObject.Properties)) {
                    $pending = ConvertTo-OrchUsageCliPending $pp.Value
                    if ($null -ne $pending) { $rec.pending[$pp.Name] = $pending }
                }
            }
            $cursor.files[$p.Name] = $rec
        }
        if ($legacy) {
            # Per-file totals from before the global set are inflated by forked history.
            # Re-read transcripts once so the displayed totals actually drop; event files
            # (DeepSeek runs) keep their offsets and aggregates.
            foreach ($path in @($cursor.files.Keys)) {
                $rec = $cursor.files[$path]
                if ([string]$rec.kind -ne 'transcript') { continue }
                $rec.offset = [long]0; $rec.size = [long]0; $rec.ids = @()
                $rec.agg = New-OrchUsageAgg ([string]$rec.agg.id) ([string]$rec.agg.project)
            }
            $cursor.seen = @()
            return $cursor
        }
        # A cursor written by a per-file run still seeds the global set from its per-file
        # ledgers, so a mode switch cannot make already-read ids count a second time.
        $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
        if ($null -ne $obj.seen) { foreach ($h in @($obj.seen)) { if (-not [string]::IsNullOrWhiteSpace([string]$h)) { $null = $seen.Add([string]$h) } } }
        foreach ($path in @($cursor.files.Keys)) {
            foreach ($h in @($cursor.files[$path].ids)) { if (-not [string]::IsNullOrWhiteSpace([string]$h)) { $null = $seen.Add([string]$h) } }
        }
        $cursor.seen = @($seen)
    } catch { }
    return $cursor
}
