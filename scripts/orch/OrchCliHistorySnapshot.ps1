# OrchCliHistorySnapshot.ps1 - background-written sanitized CLI history cache.
# HTTP readers page this snapshot; only the existing refresh worker rebuilds it.
if ($null -eq $script:OrchCliHistorySnapshotMemory) {
    $script:OrchCliHistorySnapshotMemory = @{ Path=''; Length=[long]-1; Ticks=[long]-1; Data=$null }
}

function Get-OrchCliHistoryCachePath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'usage') 'cli-history-cache.json')
}

function Get-OrchCliHistorySourceIdentity {
    param([string] $Root)
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $Root)) {
        return [pscustomobject]@{ ok=$false; exists=$false; length=[long]-1; ticks=[long]-1 }
    }
    $usage = Join-Path $Root 'usage'
    if ([IO.Directory]::Exists($usage) -and -not (Test-OrchCliHistorySafePath -Root $Root -Path $usage)) {
        return [pscustomobject]@{ ok=$false; exists=$false; length=[long]-1; ticks=[long]-1 }
    }
    $path = Join-Path $usage 'cli.json'
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]@{ ok=$true; exists=$false; length=[long]-1; ticks=[long]-1 } }
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $path)) {
        return [pscustomobject]@{ ok=$false; exists=$false; length=[long]-1; ticks=[long]-1 }
    }
    try {
        $info = [IO.FileInfo]$path
        return [pscustomobject]@{ ok=$true; exists=$true; length=[long]$info.Length; ticks=[long]$info.LastWriteTimeUtc.Ticks }
    } catch { return [pscustomobject]@{ ok=$false; exists=$false; length=[long]-1; ticks=[long]-1 } }
}

function Test-OrchCliHistoryIdentityEqual {
    param($Left, $Right)
    if ($null -eq $Left -or $null -eq $Right) { return $false }
    return ([bool]$Left.exists -eq [bool]$Right.exists -and [long]$Left.length -eq [long]$Right.length -and [long]$Left.ticks -eq [long]$Right.ticks)
}

function ConvertTo-OrchCliHistoryCacheUtcText {
    param($Value)
    if ($Value -is [DateTime]) { return ([DateTime]$Value).ToUniversalTime().ToString('o', [Globalization.CultureInfo]::InvariantCulture) }
    $parsed = [DateTime]::MinValue
    if ([DateTime]::TryParse([string]$Value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$parsed)) {
        return $parsed.ToUniversalTime().ToString('o', [Globalization.CultureInfo]::InvariantCulture)
    }
    return ''
}

function Get-OrchCliHistorySnapshotPage {
    param($Snapshot, [int] $Offset, [int] $Limit, [string] $Query, [string] $Tool, [bool] $Stale)
    $dataset = [pscustomobject]@{
        ok=$true; rows=@($Snapshot.rows); total=@($Snapshot.rows).Count; frequent=@($Snapshot.frequent)
        scope=[string]$Snapshot.scope; notice=[string]$Snapshot.notice
    }
    $page = Get-OrchCliHistoryPage -Dataset $dataset -Offset $Offset -Limit $Limit -Query $Query -Tool $Tool
    $notice = [string]$page.notice
    if ($Stale) { $notice = ($notice + ' Cached snapshot is stale; background refresh has not published current source data.').Trim() }
    return [pscustomobject][ordered]@{
        ok=$true; rows=@($page.rows); total=[int]$page.total; offset=[int]$page.offset; nextOffset=$page.nextOffset
        frequent=@($page.frequent); scope=[string]$page.scope; notice=$notice; isStale=$Stale
    }
}

function Read-OrchCliHistorySnapshot {
    param([string] $Root)
    $path = Get-OrchCliHistoryCachePath $Root
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $Root)) { return $null }
    $usage = Split-Path -Parent $path
    if (-not [IO.Directory]::Exists($usage) -or -not (Test-OrchCliHistorySafePath -Root $Root -Path $usage)) { return $null }
    if (-not [IO.File]::Exists($path) -or -not (Test-OrchCliHistorySafePath -Root $Root -Path $path)) { return $null }
    try { $info = [IO.FileInfo]$path } catch { return $null }
    $length = [long]$info.Length; $ticks = [long]$info.LastWriteTimeUtc.Ticks
    $memory = $script:OrchCliHistorySnapshotMemory
    if ($null -ne $memory.Data -and [string]$memory.Path -eq $path -and [long]$memory.Length -eq $length -and [long]$memory.Ticks -eq $ticks) { return $memory.Data }
    if ($length -lt 2 -or $length -gt 5242880) { return $null }
    $fs = $null; $reader = $null
    try {
        $fs = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($fs.Length -gt 5242880) { return $null }
        $reader = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8, $true)
        $raw = $reader.ReadToEnd()
        $data = ConvertFrom-Json -InputObject $raw -ErrorAction Stop
    } catch { return $null }
    finally { if ($null -ne $reader) { $reader.Dispose() } elseif ($null -ne $fs) { $fs.Dispose() } }
    if ($null -eq $data -or [int]$data.version -ne 1 -or $null -eq $data.rows -or $null -eq $data.frequent -or @($data.rows).Count -gt 5000) { return $null }
    $rows = New-Object 'System.Collections.Generic.List[object]'
    foreach ($row in @($data.rows)) {
        if ($null -eq $row.id -or [string]$row.id -notmatch '^[a-f0-9]{24}$' -or
            [string]$row.source -notin @('claude','deepseek','orch','other') -or
            [string]$row.tool -notmatch '^[a-z0-9][a-z0-9_.+-]{0,39}$' -or
            [string]$row.command -notmatch '^[a-z0-9][a-z0-9_.+-]{0,39}( [a-z0-9_.+-]{1,40})?$' -or
            ([string]$row.command).Length -gt 82 -or [string]$row.status -notin @('success','failed','finished')) { return $null }
        $rows.Add([pscustomobject][ordered]@{
            id=[string]$row.id; source=[string]$row.source; tool=[string]$row.tool; command=[string]$row.command
            startUtc=(ConvertTo-OrchCliHistoryCacheUtcText $row.startUtc); endUtc=(ConvertTo-OrchCliHistoryCacheUtcText $row.endUtc); seenUtc=(ConvertTo-OrchCliHistoryCacheUtcText $row.seenUtc)
            durationMs=$(if ($null -ne $row.durationMs -and [bool]$row.timed -and [int]$row.durationMs -ge 0) { [int]$row.durationMs } else { $null })
            timed=([bool]$row.timed -and $null -ne $row.durationMs -and [int]$row.durationMs -ge 0)
            exit=$(if ($null -ne $row.exit) { [int]$row.exit } else { $null }); status=[string]$row.status; count=1
        })
    }
    $frequent = New-Object 'System.Collections.Generic.List[object]'
    foreach ($item in @($data.frequent)) {
        if ([string]$item.tool -notmatch '^[a-z0-9][a-z0-9_.+-]{0,39}$' -or [string]$item.command -notmatch '^[a-z0-9][a-z0-9_.+-]{0,39}( [a-z0-9_.+-]{1,40})?$' -or [int]$item.count -lt 1) { return $null }
        $frequent.Add([pscustomobject]@{ tool=[string]$item.tool; command=[string]$item.command; count=[int]$item.count; medianDurationMs=$(if ($null -ne $item.medianDurationMs) { [int]$item.medianDurationMs } else { $null }); lastSeenUtc=(ConvertTo-OrchCliHistoryCacheUtcText $item.lastSeenUtc) })
    }
    $result = [pscustomobject][ordered]@{
        version=1; sourceExists=[bool]$data.sourceExists; sourceLength=[long]$data.sourceLength; sourceTicks=[long]$data.sourceTicks
        generatedUtc=[string]$data.generatedUtc; rows=@($rows.ToArray()); frequent=@($frequent.ToArray()); scope=[string]$data.scope; notice=[string]$data.notice
    }
    $script:OrchCliHistorySnapshotMemory = @{ Path=$path; Length=$length; Ticks=$ticks; Data=$result }
    return $result
}

function Update-OrchCliHistorySnapshot {
    param([Parameter(Mandatory=$true)][string] $Root)
    $before = Get-OrchCliHistorySourceIdentity $Root
    if (-not $before.ok) { return [pscustomobject]@{ ok=$false; notice='CLI history source path is unsafe or unavailable.' } }
    # The published cache names the exact cli.json identity it was built from. When that
    # identity still matches, the snapshot is already correct: no dataset rebuild or write.
    $existing = Read-OrchCliHistorySnapshot $Root
    if ($null -ne $existing) {
        $cached = [pscustomobject]@{ exists=[bool]$existing.sourceExists; length=[long]$existing.sourceLength; ticks=[long]$existing.sourceTicks }
        if (Test-OrchCliHistoryIdentityEqual $before $cached) {
            return [pscustomobject]@{ ok=$true; rows=@($existing.rows).Count; notice=[string]$existing.notice }
        }
    }
    $dataset = Get-OrchCliHistoryDataset -Root $Root
    if (-not $dataset.ok) { return [pscustomobject]@{ ok=$false; notice='CLI history source was incomplete; prior snapshot retained.' } }
    $after = Get-OrchCliHistorySourceIdentity $Root
    if (-not $after.ok -or -not (Test-OrchCliHistoryIdentityEqual $before $after)) {
        return [pscustomobject]@{ ok=$false; notice='CLI history changed during snapshot build; prior snapshot retained.' }
    }
    $path = Get-OrchCliHistoryCachePath $Root; $usage = Split-Path -Parent $path
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $Root)) { return [pscustomobject]@{ ok=$false; notice='CLI history cache root is unsafe.' } }
    if ([IO.Directory]::Exists($usage)) {
        if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $usage)) { return [pscustomobject]@{ ok=$false; notice='CLI history cache directory is unsafe.' } }
    } else { $null = [IO.Directory]::CreateDirectory($usage) }
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $usage)) { return [pscustomobject]@{ ok=$false; notice='CLI history cache directory is unsafe.' } }
    if ([IO.File]::Exists($path) -and -not (Test-OrchCliHistorySafePath -Root $Root -Path $path)) { return [pscustomobject]@{ ok=$false; notice='CLI history cache file is unsafe.' } }
    $data = [ordered]@{
        version=1; sourceExists=[bool]$before.exists; sourceLength=[long]$before.length; sourceTicks=[long]$before.ticks
        generatedUtc=[DateTime]::UtcNow.ToString('o'); rows=@($dataset.rows); frequent=@($dataset.frequent)
        scope=[string]$dataset.scope; notice=[string]$dataset.notice
    }
    $temp = Join-Path $usage ('.cli-history-cache-' + [guid]::NewGuid().ToString('N') + '.tmp')
    $json = ConvertTo-Json -InputObject $data -Depth 10 -Compress
    if ($json.Length -gt 5242880) { return [pscustomobject]@{ ok=$false; notice='CLI history snapshot exceeds the bounded cache limit; prior snapshot retained.' } }
    try {
        [IO.File]::WriteAllText($temp, $json, (New-Object Text.UTF8Encoding($false)))
        if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $temp)) { return [pscustomobject]@{ ok=$false; notice='CLI history cache staging path is unsafe.' } }
        if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp, $path, [NullString]::Value) }
        else { [IO.File]::Move($temp, $path) }
        return [pscustomobject]@{ ok=$true; rows=@($dataset.rows).Count; notice=[string]$dataset.notice }
    } catch { return [pscustomobject]@{ ok=$false; notice='CLI history snapshot could not be published; prior snapshot retained.' } }
}

function Get-OrchCliHistoryCached {
    param([Parameter(Mandatory=$true)][string] $Root, [int] $Offset=0, [int] $Limit=50, [string] $Query='', [string] $Tool='')
    if ($Offset -lt 0 -or $Limit -lt 1) { return [pscustomobject]@{ ok=$false; rows=@(); total=0; offset=0; nextOffset=$null; frequent=@(); scope='retained CLI telemetry'; notice='Offset must be non-negative and limit must be positive.' } }
    $limit = [math]::Min(100, $Limit); $offset = $Offset
    $toolFilter = ([string]$Tool).Trim().ToLowerInvariant()
    if ($toolFilter -and $toolFilter -notmatch '^[a-z0-9][a-z0-9_.+-]{0,39}$') { return [pscustomobject]@{ ok=$false; rows=@(); total=0; offset=$offset; nextOffset=$null; frequent=@(); scope='retained CLI telemetry'; notice='Tool filter is invalid.' } }
    $current = Get-OrchCliHistorySourceIdentity $Root
    if (-not $current.ok) { return [pscustomobject]@{ ok=$false; rows=@(); total=0; offset=$offset; nextOffset=$null; frequent=@(); scope='retained CLI telemetry'; notice='CLI history source path is unsafe or unavailable.' } }
    $snapshot = Read-OrchCliHistorySnapshot $Root
    if ($null -eq $snapshot) { return [pscustomobject]@{ ok=$false; rows=@(); total=0; offset=$offset; nextOffset=$null; frequent=@(); scope='retained CLI telemetry'; notice='CLI history snapshot is not ready or unavailable; background refresh will prepare it.' } }
    $currentAfter = Get-OrchCliHistorySourceIdentity $Root
    if (-not $currentAfter.ok) { return [pscustomobject]@{ ok=$false; rows=@(); total=0; offset=$offset; nextOffset=$null; frequent=@(); scope='retained CLI telemetry'; notice='CLI history source path is unsafe or unavailable.' } }
    $cachedIdentity = [pscustomobject]@{ exists=[bool]$snapshot.sourceExists; length=[long]$snapshot.sourceLength; ticks=[long]$snapshot.sourceTicks }
    $stale = -not (Test-OrchCliHistoryIdentityEqual $current $cachedIdentity) -or -not (Test-OrchCliHistoryIdentityEqual $current $currentAfter)
    return (Get-OrchCliHistorySnapshotPage -Snapshot $snapshot -Offset $offset -Limit $limit -Query $Query -Tool $toolFilter -Stale $stale)
}
