# OrchUsageReadCursor.ps1 - load the incremental cursor written by Update-OrchUsage.
# Kept separate from OrchUsageRead.ps1 so the reader stays under 500 lines.

function Read-OrchUsageHourMap {
    param($Node)
    $map = @{}
    if ($null -eq $Node) { return $map }
    foreach ($p in @($Node.PSObject.Properties)) {
        $h = $p.Value
        $map[[string]$p.Name] = @{
            messages = [long]$h.messages; input = [long]$h.input
            cacheWrite = [long]$h.cacheWrite; cacheRead = [long]$h.cacheRead
            output = [long]$h.output
        }
    }
    return $map
}

# A persistent serve worker rebuilds ~6.5k records from a ~15 MB cursor every pass.
# The cursor object this process wrote already is that state, so reuse it while the file
# identity still matches. Clear before a pass and re-arm after the write, so a pass that
# throws can never leave a half-mutated object behind for the next pass.
if ($null -eq $script:OrchUsageCursorMemory) {
    $script:OrchUsageCursorMemory = @{ Valid = $false; Path = ''; Length = [long]-1; Ticks = [long]-1; Cursor = $null }
}

function Clear-OrchUsageCursorMemory {
    $script:OrchUsageCursorMemory.Valid = $false
}

function Set-OrchUsageCursorMemory {
    param([string] $Root, $Cursor)
    $path = Join-Path (Join-Path $Root 'usage') 'cursor.json'
    try {
        if (-not [IO.File]::Exists($path)) { $script:OrchUsageCursorMemory.Valid = $false; return }
        $info = [IO.FileInfo]$path
        $script:OrchUsageCursorMemory = @{
            Valid = $true; Path = $path; Length = [long]$info.Length
            Ticks = [long]$info.LastWriteTimeUtc.Ticks; Cursor = $Cursor
        }
    } catch { $script:OrchUsageCursorMemory.Valid = $false }
}

function Read-OrchUsageCursor {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'cursor.json'
    $memory = $script:OrchUsageCursorMemory
    try {
        if ($memory.Valid -and [string]$memory.Path -eq $path -and [IO.File]::Exists($path)) {
            $info = [IO.FileInfo]$path
            if ([long]$info.Length -eq [long]$memory.Length -and [long]$info.LastWriteTimeUtc.Ticks -eq [long]$memory.Ticks) {
                return $memory.Cursor
            }
        }
    } catch { }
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
            $rec.size = [long]$src.size
            $rec.offset = [long]$src.offset
            $rec.mtime = [long]$src.mtime
            $rec.tail = [string]$src.tail
            # rec.ids is only the ids this file contributed; the skip test is the global
            # set. Keeping the contribution list lets a shrunk file return its ids first.
            $ids = New-Object 'System.Collections.Generic.List[string]'
            if ($null -ne $src.ids) {
                foreach ($id in @($src.ids)) {
                    $stored = [string]$id
                    if ($legacy) { $stored = Get-OrchUsageIdHash $stored }
                    if (-not [string]::IsNullOrWhiteSpace($stored)) { $ids.Add($stored) }
                }
            }
            $rec.ids = $ids.ToArray()
            if ($null -ne $src.agg) {
                $a = $src.agg
                $rec.agg.id = [string]$a.id
                $rec.agg.project = [string]$a.project
                $rec.agg.cwd = [string]$a.cwd
                $rec.agg.branch = [string]$a.branch
                $rec.agg.first = [string]$a.first
                $rec.agg.last = [string]$a.last
                foreach ($n in @('messages', 'input', 'cacheWrite', 'cacheRead', 'output', 'thinking')) {
                    $rec.agg[$n] = [long]$a.$n
                }
                if ($null -ne $a.days) {
                    foreach ($dp in @($a.days.PSObject.Properties)) {
                        $d = $dp.Value
                        $rec.agg.days[$dp.Name] = @{
                            messages = [long]$d.messages; input = [long]$d.input
                            cacheWrite = [long]$d.cacheWrite; cacheRead = [long]$d.cacheRead
                            output = [long]$d.output; thinking = [long]$d.thinking
                        }
                    }
                }
                if ($null -ne $a.hours -and @($a.hours.PSObject.Properties).Count -gt 0) { $rec.agg.hours = Read-OrchUsageHourMap $a.hours }
                if ($null -ne $a.dayModels) {
                    foreach ($dp in @($a.dayModels.PSObject.Properties)) {
                        $dm = $dp.Value
                        $rec.agg.dayModels[[string]$dp.Name] = @{
                            messages = [long]$dm.messages; input = [long]$dm.input
                            cacheWrite = [long]$dm.cacheWrite; cacheRead = [long]$dm.cacheRead
                            output = [long]$dm.output
                        }
                    }
                }
            }
            if ($null -ne $src.run) {
                foreach ($n in @('input', 'output', 'cacheRead', 'cacheWrite', 'total', 'steps')) {
                    $rec.run[$n] = [long]$src.run.$n
                }
                if ($null -ne $src.run.hours -and @($src.run.hours.PSObject.Properties).Count -gt 0) { $rec.run.hours = Read-OrchUsageHourMap $src.run.hours }
            }
            $rec.pending = @{}
            if ($null -ne $src.pending) {
                foreach ($pp in @($src.pending.PSObject.Properties)) {
                    $pending = ConvertTo-OrchUsageCliPending $pp.Value
                    if ($null -ne $pending) { $rec.pending[$pp.Name] = $pending }
                }
            }
            $rec.sealed = [bool]$src.sealed
            if ($rec.sealed -and $null -ne $src.sealedMeta) { $rec.sealedMeta = Read-OrchUsageSealedMeta $src.sealedMeta }
            if ($rec.sealed -and $null -eq $rec.sealedMeta) { $rec.sealed = $false }
            $cursor.files[$p.Name] = $rec
        }
        if ($legacy) {
            # Per-file totals from before the global set are inflated by forked history.
            # Re-read transcripts once so the displayed totals actually drop; event files
            # (DeepSeek runs) keep their offsets and aggregates.
            foreach ($path in @($cursor.files.Keys)) {
                $rec = $cursor.files[$path]
                if ([string]$rec.kind -ne 'transcript') { continue }
                $rec.offset = [long]0; $rec.size = [long]0; $rec.ids = @(); $rec.tail = ''
                $rec.agg = New-OrchUsageAgg ([string]$rec.agg.id) ([string]$rec.agg.project)
            }
            $cursor.seen = @()
            Set-OrchUsageCursorMemory -Root $Root -Cursor $cursor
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
        Set-OrchUsageCursorMemory -Root $Root -Cursor $cursor
    } catch { }
    return $cursor
}
