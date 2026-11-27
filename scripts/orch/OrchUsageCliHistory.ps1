# OrchUsageCliHistory.ps1 - bounded, read-only pages over retained CLI telemetry.
# Commands are reduced to safe command names; this module never replays or reads tool output.

function Test-OrchCliHistorySafePath {
    param([string] $Root, [string] $Path)
    if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $rootFull = [IO.Path]::GetFullPath($Root)
        $volumeRoot = [IO.Path]::GetPathRoot($rootFull)
        if (-not [string]::IsNullOrWhiteSpace($volumeRoot) -and
            $rootFull.TrimEnd('\').Equals($volumeRoot.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) { $rootFull = $volumeRoot }
        else { $rootFull = $rootFull.TrimEnd('\') }
        $full = [IO.Path]::GetFullPath($Path)
    } catch { return $false }
    if (-not ($full.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase) -or
        $full.StartsWith($rootFull.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase))) { return $false }
    $cursor = [IO.Path]::GetPathRoot($rootFull)
    if ([string]::IsNullOrWhiteSpace($cursor)) { return $false }
    $relative = $rootFull.Substring($cursor.Length).TrimStart('\')
    $parts = @()
    if ($relative) { $parts += $relative.Split('\') }
    $suffix = $full.Substring($rootFull.TrimEnd('\').Length).TrimStart('\')
    if ($suffix) { $parts += $suffix.Split('\') }
    $cursor = $cursor.TrimEnd('\') + '\'
    foreach ($part in $parts) {
        if ([string]::IsNullOrWhiteSpace($part)) { continue }
        $cursor = Join-Path $cursor $part
        if (-not [IO.File]::Exists($cursor) -and -not [IO.Directory]::Exists($cursor)) { return $false }
        try { if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false } }
        catch { return $false }
    }
    return $true
}

function Read-OrchCliHistoryStore {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'cli.json'
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $Root)) {
        return [pscustomobject]@{ ok=$false; records=@(); notice='CLI history root is unavailable or unsafe.' }
    }
    if (-not [IO.File]::Exists($path)) {
        return [pscustomobject]@{ ok=$true; records=@(); notice='No retained CLI history is available yet.' }
    }
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $path)) {
        return [pscustomobject]@{ ok=$false; records=@(); notice='CLI history file is unavailable or unsafe.' }
    }
    $fs = $null; $reader = $null
    try {
        $fs = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($fs.Length -gt 8388608) { return [pscustomobject]@{ ok=$false; records=@(); notice='CLI history exceeds the bounded read limit.' } }
        $reader = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8, $true)
        $data = ConvertFrom-Json -InputObject $reader.ReadToEnd() -ErrorAction Stop
        $versionProp = $null
        $recordsProp = $null
        if ($null -ne $data) {
            $versionProp = $data.PSObject.Properties['version']
            $recordsProp = $data.PSObject.Properties['records']
        }
        if ($null -eq $versionProp -or [int]$versionProp.Value -ne 1 -or $null -eq $recordsProp -or
            $null -eq $recordsProp.Value -or -not ($recordsProp.Value -is [System.Collections.IList])) {
            return [pscustomobject]@{ ok=$false; records=@(); notice='CLI history has an invalid record envelope.' }
        }
        $records = @($recordsProp.Value)
        if ($records.Count -gt 5000) {
            return [pscustomobject]@{ ok=$false; records=@(); notice='CLI history exceeds the producer retention bound of 5,000 records.' }
        }
        return [pscustomobject]@{ ok=$true; records=$records; notice='' }
    } catch {
        return [pscustomobject]@{ ok=$false; records=@(); notice='CLI history could not be read or parsed.' }
    } finally {
        if ($null -ne $reader) { $reader.Dispose() } elseif ($null -ne $fs) { $fs.Dispose() }
    }
}

function Get-OrchCliHistoryCommandName {
    param([string] $Tool, [string] $Command)
    $name = ([string]$Tool).Trim().ToLowerInvariant()
    if ($name -notmatch '^[a-z0-9][a-z0-9_.+-]{0,39}$') { $name = 'other' }
    $text = [string]$Command
    if (Test-Path function:Get-OrchUsageRedact) { $text = Get-OrchUsageRedact $text }
    $text = ($text -replace '\s+', ' ').Trim()
    $verb = ''
    $safeVerbs = @{
        git = @('status','diff','log','show','branch','grep','add','commit','checkout','restore','fetch','pull','push','rev-parse')
        unity = @('status','list','command','recompile','run_tests','editor_play','editor_pause')
        orch = @('usage','chat','unity','status','doctor','assign','fleet')
        blender = @('--background','--version')
        python = @('-m')
        node = @('--version')
        powershell = @('-command','-file')
        sigmap = @('ask','query','generate')
        dotnet = @('test','build','run')
        rtk = @('git','dotnet','gain')
        agy = @('models','plugin','mcp')
    }
    if ($safeVerbs.ContainsKey($name)) {
        $words = @($text -split ' ' | Where-Object { $_ })
        foreach ($word in $words) {
            $candidate = $word.Trim('"', "'").ToLowerInvariant()
            if ($safeVerbs[$name] -contains $candidate) { $verb = $candidate; break }
        }
    }
    if ($verb) { return ($name + ' ' + $verb) }
    return $name
}

function ConvertTo-OrchCliHistoryRow {
    param($Record, [int] $Ordinal)
    if ($null -eq $Record) { return $null }
    if ($null -eq $Record.PSObject.Properties['tool'] -or $null -eq $Record.PSObject.Properties['command']) { return $null }
    $tool = ([string]$Record.tool).Trim().ToLowerInvariant()
    if ($tool -notmatch '^[a-z0-9][a-z0-9_.+-]{0,39}$') { $tool = 'other' }
    $source = ([string]$Record.source).Trim().ToLowerInvariant()
    if ($source -notin @('claude','deepseek','codex','antigravity','orch')) { $source = 'other' }
    $commandName = Get-OrchCliHistoryCommandName -Tool $tool -Command ([string]$Record.command)
    $start = ''; $startDate = [DateTime]::MinValue
    if ([DateTime]::TryParse([string]$Record.startUtc, [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::RoundtripKind, [ref]$startDate)) {
        $startDate = $startDate.ToUniversalTime(); $start = $startDate.ToString('o')
    }
    $seen = ''; $seenDate = [DateTime]::MinValue
    if ([DateTime]::TryParse([string]$Record.seenUtc, [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::RoundtripKind, [ref]$seenDate)) {
        $seenDate = $seenDate.ToUniversalTime(); $seen = $seenDate.ToString('o')
    }
    $duration = $null; $timed = $false
    $durationValue = 0
    $recordTimed = $null -ne $Record.PSObject.Properties['timed'] -and ($Record.timed -is [bool]) -and [bool]$Record.timed
    if ($recordTimed -and $null -ne $Record.durationMs -and [int]::TryParse([string]$Record.durationMs, [ref]$durationValue) -and $durationValue -ge 0) {
        $duration = $durationValue; $timed = $true
    }
    $exit = $null; $exitValue = 0
    if ($null -ne $Record.exit -and [int]::TryParse([string]$Record.exit, [ref]$exitValue)) { $exit = $exitValue }
    $end = ''
    if ($timed -and $startDate -ne [DateTime]::MinValue) {
        try { $end = $startDate.AddMilliseconds($duration).ToString('o') } catch { $end = '' }
    }
    $status = 'finished'
    if ($null -ne $exit) { if ($exit -eq 0) { $status = 'success' } else { $status = 'failed' } }
    $identityData = [ordered]@{
        source=$Record.source; file=$Record.file; sourceId=$Record.sourceId; startUtc=$Record.startUtc
        seenUtc=$Record.seenUtc; tool=$Record.tool; command=$Record.command; durationMs=$Record.durationMs
        timed=$Record.timed; exit=$Record.exit
    }
    $identity = ConvertTo-Json -InputObject $identityData -Depth 5 -Compress
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $id = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($identity)))).Replace('-','').ToLowerInvariant().Substring(0,24) }
    finally { $sha.Dispose() }
    return [pscustomobject][ordered]@{
        id=$id; source=$source; tool=$tool; command=$commandName; startUtc=$start; endUtc=$end; seenUtc=$seen
        durationMs=$duration; timed=$timed; exit=$exit; status=$status; count=1; _sortUtc=$(if($startDate -ne [DateTime]::MinValue){$startDate}else{$seenDate}); _ordinal=$Ordinal
    }
}

function Get-OrchCliHistoryFrequent {
    param($Rows)
    $groups = @{}
    foreach ($row in @($Rows)) {
        $key = [string]$row.tool + "`n" + [string]$row.command
        if (-not $groups.ContainsKey($key)) { $groups[$key] = New-Object System.Collections.ArrayList }
        [void]$groups[$key].Add($row)
    }
    $result = @()
    foreach ($key in @($groups.Keys)) {
        $items = @($groups[$key]); $durations = @($items | Where-Object { $_.timed } | ForEach-Object { [int]$_.durationMs } | Sort-Object)
        $median = $null
        if ($durations.Count -gt 0) {
            $middle = [int][math]::Floor($durations.Count / 2)
            if ($durations.Count % 2) { $median = [int]$durations[$middle] }
            else { $median = [int][math]::Round(([double]$durations[$middle - 1] + [double]$durations[$middle]) / 2.0) }
        }
        $latest = @($items | Sort-Object { $_.seenUtc } -Descending | Select-Object -First 1)[0]
        $result += [pscustomobject]@{ tool=$latest.tool; command=$latest.command; count=$items.Count; medianDurationMs=$median; lastSeenUtc=$latest.seenUtc }
    }
    return @($result | Sort-Object @{Expression='count';Descending=$true}, @{Expression='tool';Descending=$false}, @{Expression='command';Descending=$false} | Select-Object -First 10)
}

function Get-OrchCliHistoryDataset {
    param([Parameter(Mandatory=$true)][string] $Root)
    if (-not (Test-Path function:Get-OrchUsageRedact)) { . (Join-Path $PSScriptRoot 'OrchUsageCli.ps1') }
    $read = Read-OrchCliHistoryStore $Root
    if (-not $read.ok) { return [pscustomobject]@{ ok=$false; rows=@(); total=0; frequent=@(); scope='retained CLI telemetry'; notice=[string]$read.notice } }
    $all = New-Object 'System.Collections.Generic.List[object]'; $ordinal = 0; $malformed = 0; $duplicates = 0
    foreach ($record in @($read.records)) {
        $row = ConvertTo-OrchCliHistoryRow -Record $record -Ordinal $ordinal
        $ordinal++
        if ($null -eq $row) { $malformed++; continue }
        $all.Add($row)
    }
    $stable = @($all | Sort-Object @{Expression='_sortUtc';Descending=$true}, @{Expression='id';Descending=$false}, @{Expression='_ordinal';Descending=$false})
    $unique = New-Object 'System.Collections.Generic.List[object]'
    $seenIds = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($row in $stable) { if ($seenIds.Add([string]$row.id)) { $unique.Add($row) } else { $duplicates++ } }
    $stable = @($unique.ToArray())
    $frequent = @(Get-OrchCliHistoryFrequent $stable)
    $rows = @($stable | ForEach-Object {
        [pscustomobject][ordered]@{ id=$_.id; source=$_.source; tool=$_.tool; command=$_.command; startUtc=$_.startUtc; endUtc=$_.endUtc; seenUtc=$_.seenUtc; durationMs=$_.durationMs; timed=$_.timed; exit=$_.exit; status=$_.status; count=1 }
    })
    $notice = [string]$read.notice
    if ($malformed -gt 0) { $notice = ($notice + ' Skipped ' + $malformed + ' malformed record(s).').Trim() }
    if ($duplicates -gt 0) { $notice = ($notice + ' Collapsed ' + $duplicates + ' exact duplicate record(s).').Trim() }
    if ([string]::IsNullOrWhiteSpace($notice)) { $notice = 'History covers retained known CLI sources only; MCP tool calls are not currently recorded.' }
    return [pscustomobject]@{
        ok=$true; rows=$rows; total=$rows.Count; frequent=$frequent
        scope='all valid retained usage/cli.json records (producer retention target: 48 hours / 5,000 rows); known sources only'
        notice=$notice
    }
}

function Get-OrchCliHistoryPage {
    param($Dataset, [int] $Offset, [int] $Limit, [string] $Query, [string] $Tool)
    $queryText = ([string]$Query -replace '\s+', ' ').Trim()
    if ($queryText.Length -gt 80) { $queryText = $queryText.Substring(0,80) }
    $toolFilter = ([string]$Tool).Trim().ToLowerInvariant()
    if (-not [bool]$Dataset.ok) {
        return [pscustomobject]@{ ok=$false; rows=@(); total=0; offset=$Offset; nextOffset=$null; frequent=@(); scope=[string]$Dataset.scope; notice=[string]$Dataset.notice }
    }
    $filtered = @($Dataset.rows | Where-Object {
        (($toolFilter -eq '') -or ([string]$_.tool -eq $toolFilter)) -and
        (($queryText -eq '') -or (([string]$_.tool + ' ' + [string]$_.command + ' ' + [string]$_.source).IndexOf($queryText, [StringComparison]::OrdinalIgnoreCase) -ge 0))
    })
    $total = $filtered.Count
    $rows = @($filtered | Select-Object -Skip $Offset -First $Limit)
    $next = $null
    if (($Offset + $rows.Count) -lt $total) { $next = $Offset + $rows.Count }
    return [pscustomobject]@{
        ok=$true; rows=$rows; total=$total; offset=$Offset; nextOffset=$next; frequent=@($Dataset.frequent)
        scope=[string]$Dataset.scope; notice=[string]$Dataset.notice
    }
}

function Get-OrchCliHistory {
    [CmdletBinding()]
    param([Parameter(Mandatory=$true)][string] $Root, [int] $Offset=0, [int] $Limit=50, [string] $Query='', [string] $Tool='')
    if ($Offset -lt 0 -or $Limit -lt 1) { return [pscustomobject]@{ ok=$false; rows=@(); total=0; offset=0; nextOffset=$null; frequent=@(); scope='retained CLI telemetry'; notice='Offset must be non-negative and limit must be positive.' } }
    $limit = [math]::Min(100, $Limit); $offset = $Offset
    $toolFilter = ([string]$Tool).Trim().ToLowerInvariant()
    if ($toolFilter -and $toolFilter -notmatch '^[a-z0-9][a-z0-9_.+-]{0,39}$') {
        return [pscustomobject]@{ ok=$false; rows=@(); total=0; offset=$offset; nextOffset=$null; frequent=@(); scope='retained CLI telemetry'; notice='Tool filter is invalid.' }
    }
    $dataset = Get-OrchCliHistoryDataset -Root $Root
    return (Get-OrchCliHistoryPage -Dataset $dataset -Offset $offset -Limit $limit -Query $Query -Tool $toolFilter)
}
