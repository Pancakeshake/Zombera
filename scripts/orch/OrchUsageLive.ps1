if (-not (Test-Path function:Get-OrchUsageBridgeRootsOverride) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
if (-not (Test-Path function:Get-OrchUsageNestedBridgeRoots) -and (Test-Path (Join-Path $PSScriptRoot 'OrchUsageNestedRoots.ps1'))) { . (Join-Path $PSScriptRoot 'OrchUsageNestedRoots.ps1') }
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

# --- T13r: live.json section snapshots and the small delta API -----------------
# One process snapshot replaces one Get-Process/CIM walk per run folder in the now pass.
function Get-OrchUsageProcessSnapshot {
    $byId = @{}
    $children = @{}
    $all = @()
    try { $all = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue) } catch { $all = @() }
    foreach ($p in $all) {
        $procId = [int]$p.ProcessId
        $byId[$procId] = $p
        $parent = [int]$p.ParentProcessId
        if ($children.ContainsKey($parent)) { $children[$parent] = @($children[$parent]) + $p }
        else { $children[$parent] = @($p) }
    }
    return [pscustomobject]@{ ById = $byId; Children = $children; Available = ($all.Count -gt 0) }
}

function Test-OrchUsageRunLiveSnapshot {
    param([int] $ProcId, [string] $Marker, [string] $Folder,
        [DateTime] $NowUtc = ([DateTime]::UtcNow), [int] $FreshSeconds = 120, $Snapshot = $null)
    if ($ProcId -le 0) { return $false }
    if ($null -eq $Snapshot -or -not $Snapshot.Available) {
        return (Test-OrchUsageRunLive $ProcId $Marker $Folder $NowUtc $FreshSeconds)
    }
    if (-not $Snapshot.ById.ContainsKey($ProcId)) { return $false }
    $p = $Snapshot.ById[$ProcId]
    $cmd = [string]$p.CommandLine
    if (-not [string]::IsNullOrWhiteSpace($cmd) -and
        $cmd.IndexOf($Marker, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true }
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($ProcId)
    $seen = @{}
    while ($queue.Count -gt 0) {
        $id = [int]$queue.Dequeue()
        if ($seen.ContainsKey($id)) { continue }
        $seen[$id] = $true
        if (-not $Snapshot.Children.ContainsKey($id)) { continue }
        foreach ($child in $Snapshot.Children[$id]) {
            $childCmd = [string]$child.CommandLine
            if ($childCmd.IndexOf($Marker, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true }
            $queue.Enqueue([int]$child.ProcessId)
        }
    }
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

# Run metadata is cached by path + input length/ticks in OrchUsageRead.ps1, so the now
# pass and the totals pass share one persisted answer per run folder.
function Get-OrchUsageRunMetaCached {
    param([string] $Folder, [string] $Root = '')
    return (Get-OrchUsageRunMetaPersisted -Folder $Folder -Root $Root)
}

# A:\ZomberaTemp holds thousands of lab folders. The bridge roots are discovered by
# checking each lab for artifacts\agent-bridge; a lab whose directory stamp did not move
# keeps the cached answer, and a changed lab (the only place a bridge can appear) is
# checked again. The map is persisted so a fresh refresh process does not repeat the walk.
$script:OrchUsageBridgeLabsRoot = ''
$script:OrchUsageBridgeLabsLoaded = $false
$script:OrchUsageBridgeLabs = @{}
$script:OrchUsageBridgeLabsSeen = @{}
$script:OrchUsageBridgeRootsCache = @{}

function Read-OrchUsageBridgeLabs {
    param([string] $Root)
    if ($script:OrchUsageBridgeLabsLoaded -and $script:OrchUsageBridgeLabsRoot -eq $Root) { return }
    $script:OrchUsageBridgeLabsRoot = $Root
    $script:OrchUsageBridgeLabsLoaded = $true
    $script:OrchUsageBridgeLabs = @{}
    $script:OrchUsageBridgeLabsSeen = @{}
    $path = Join-Path (Join-Path $Root 'usage') 'bridge-roots-cache.json'
    if (-not [IO.File]::Exists($path)) { return }
    try {
        $doc = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $doc -or $null -eq $doc.labs) { return }
        foreach ($p in @($doc.labs.PSObject.Properties)) {
            $script:OrchUsageBridgeLabs[[string]$p.Name] = [pscustomobject]@{ Ticks = [long]$p.Value.ticks; Bridge = [bool]$p.Value.bridge }
        }
    } catch { }
}

function Save-OrchUsageBridgeLabs {
    param([string] $Root)
    if (-not $script:OrchUsageBridgeLabsLoaded -or $script:OrchUsageBridgeLabsRoot -ne $Root) { return }
    $labs = [ordered]@{}
    foreach ($path in @($script:OrchUsageBridgeLabsSeen.Keys)) {
        $hit = $script:OrchUsageBridgeLabs[$path]
        if ($null -eq $hit) { continue }
        $labs[[string]$path] = [ordered]@{ ticks = [long]$hit.Ticks; bridge = [bool]$hit.Bridge }
    }
    $dir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Write-OrchUsageJson -Path (Join-Path $dir 'bridge-roots-cache.json') -Value ([ordered]@{ version = 1; labs = $labs })
}

function Add-OrchUsageBridgeFromLab {
    param($Info, $List)
    $Dir = [string]$Info.FullName
    $ticks = [long]0
    try { $ticks = ([DateTime]$Info.LastWriteTimeUtc).Ticks } catch { return }
    $script:OrchUsageBridgeLabsSeen[$Dir] = $true
    $hit = $script:OrchUsageBridgeLabs[$Dir]
    if ($null -ne $hit -and [long]$hit.Ticks -eq $ticks) {
        if ([bool]$hit.Bridge) {
            $p = [IO.Path]::Combine($Dir, 'artifacts', 'agent-bridge')
            if ([IO.Directory]::Exists($p)) { $List.Add($p) }
        }
        return
    }
    $p = [IO.Path]::Combine($Dir, 'artifacts', 'agent-bridge')
    $isBridge = [IO.Directory]::Exists($p)
    $script:OrchUsageBridgeLabs[$Dir] = [pscustomobject]@{ Ticks = $ticks; Bridge = [bool]$isBridge }
    if ($isBridge) { $List.Add($p) }
}

function Get-OrchUsageBridgeRootsFast {
    param([string] $Root)
    $override = Get-OrchUsageListOverride $Root 'ORCH_TEST_USAGE_BRIDGE_ROOTS'
    if ($null -ne $override) { return @($override) }
    $explicit = @(Get-OrchUsageBridgeRootsOverride)
    if ($explicit.Count -gt 0) { return @($explicit) }
    # Test-state stays fixture-only: never enumerate the live bridge/worktree roots.
    if (Test-OrchUsageUnderTest $Root) {
        if ($null -eq (Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_NESTED_TEMP_ROOT')) { return @() }
        return @(Get-OrchUsageNestedBridgeRoots -Root $Root)
    }
    $hit = $script:OrchUsageBridgeRootsCache[$Root]
    if ($null -ne $hit -and ([DateTime]::UtcNow - [DateTime]$hit.At).TotalSeconds -lt 30) { return @($hit.Roots) }
    Read-OrchUsageBridgeLabs $Root
    $list = New-Object 'System.Collections.Generic.List[string]'
    $main = Get-OrchBridgeRootPath $Root
    if ([IO.Directory]::Exists($main)) { $list.Add($main) }
    $worktrees = Get-OrchWorktreesRootPath
    if ([IO.Directory]::Exists($worktrees)) {
        try {
            foreach ($wt in (New-Object IO.DirectoryInfo($worktrees)).EnumerateDirectories()) { Add-OrchUsageBridgeFromLab -Info $wt -List $list }
        } catch { }
    }
    $temp = 'A:\ZomberaTemp'
    if ([IO.Directory]::Exists($temp)) {
        try {
            foreach ($lab in (New-Object IO.DirectoryInfo($temp)).EnumerateDirectories()) { Add-OrchUsageBridgeFromLab -Info $lab -List $list }
        } catch { }
    }
    $list.AddRange([string[]]@(Get-OrchUsageNestedBridgeRoots -Root $Root))
    Save-OrchUsageBridgeLabs $Root
    $roots = @($list | Select-Object -Unique)
    $script:OrchUsageBridgeRootsCache[$Root] = [pscustomobject]@{ At = [DateTime]::UtcNow; Roots = $roots }
    return $roots
}

# The bridge tree holds ~2k run folders. Enumerating it with Get-ChildItem costs ~13 s on
# this host; cache each bridge root and invalidate it when that root or a batch-* child
# is written (which is exactly when a run folder appears or disappears).
$script:OrchUsageRunFolderCache = @{}
function Get-OrchUsageRunFoldersFast {
    param([string] $Root)
    $runs = New-Object 'System.Collections.Generic.List[string]'
    foreach ($bridgeRoot in @(Get-OrchUsageBridgeRootsFast $Root)) {
        if (-not [IO.Directory]::Exists($bridgeRoot)) { continue }
        if ([IO.Path]::GetFileName($bridgeRoot.TrimEnd('\')) -match '^\d{8}-\d{6}-\d+$') {
            $runs.Add([IO.Path]::GetFullPath($bridgeRoot)); continue
        }
        $hit = $script:OrchUsageRunFolderCache[$bridgeRoot]
        if ($null -ne $hit) {
            $ok = $true
            try { if (([IO.Directory]::GetLastWriteTimeUtc($bridgeRoot)).Ticks -ne [long]$hit.RootTicks) { $ok = $false } } catch { $ok = $false }
            if ($ok) {
                foreach ($b in @($hit.Batches)) {
                    try {
                        if (-not [IO.Directory]::Exists([string]$b.Path) -or
                            ([IO.Directory]::GetLastWriteTimeUtc([string]$b.Path)).Ticks -ne [long]$b.Ticks) { $ok = $false; break }
                    } catch { $ok = $false; break }
                }
            }
            if ($ok) { foreach ($r in @($hit.Runs)) { $runs.Add([string]$r) }; continue }
        }
        $list = New-Object 'System.Collections.Generic.List[string]'
        $batches = @()
        try {
            foreach ($d in [IO.Directory]::EnumerateDirectories($bridgeRoot)) {
                $name = [IO.Path]::GetFileName($d)
                if ($name -match '^\d{8}-\d{6}-\d+$') { $list.Add([IO.Path]::GetFullPath($d)); continue }
                if ($name.StartsWith('batch-', [StringComparison]::OrdinalIgnoreCase)) {
                    $bt = [long]0
                    try { $bt = ([IO.Directory]::GetLastWriteTimeUtc($d)).Ticks } catch { }
                    $batches += [pscustomobject]@{ Path = [IO.Path]::GetFullPath($d); Ticks = $bt }
                    foreach ($c in [IO.Directory]::EnumerateDirectories($d)) {
                        if ([IO.Path]::GetFileName($c) -match '^\d{8}-\d{6}-\d+$') { $list.Add([IO.Path]::GetFullPath($c)) }
                    }
                }
            }
        } catch { }
        $rootTicks = [long]0
        try { $rootTicks = ([IO.Directory]::GetLastWriteTimeUtc($bridgeRoot)).Ticks } catch { }
        $script:OrchUsageRunFolderCache[$bridgeRoot] = [pscustomobject]@{ RootTicks = $rootTicks; Batches = @($batches); Runs = @($list) }
        foreach ($r in $list) { $runs.Add([string]$r) }
    }
    return @($runs | Select-Object -Unique)
}

function ConvertTo-OrchUsageJsonString {
    param([string] $Text)
    $s = $Text.Replace('\', '\\').Replace('"', '\"')
    $s = $s.Replace([string][char]8, '\b').Replace([string][char]12, '\f')
    $s = $s.Replace("`n", '\n').Replace("`r", '\r').Replace("`t", '\t')
    if ($s -match '[\x00-\x1f]') {
        $s = [regex]::Replace($s, '[\x00-\x1f]', { param($m) '\u' + ([int][char]$m.Value).ToString('x4') })
    }
    return '"' + $s + '"'
}

function Add-OrchUsageCanonicalJson {
    param($Sb, $Value)
    if ($null -eq $Value) { $null = $Sb.Append('null'); return }
    if ($Value -is [string]) { $null = $Sb.Append((ConvertTo-OrchUsageJsonString ([string]$Value))); return }
    if ($Value -is [bool]) { $null = $Sb.Append($(if ($Value) { 'true' } else { 'false' })); return }
    if ($Value -is [int] -or $Value -is [long] -or $Value -is [decimal]) {
        $null = $Sb.Append($Value.ToString([Globalization.CultureInfo]::InvariantCulture)); return
    }
    if ($Value -is [double] -or $Value -is [single]) {
        $null = $Sb.Append(([double]$Value).ToString('R', [Globalization.CultureInfo]::InvariantCulture)); return
    }
    if ($Value -is [System.Collections.IDictionary]) {
        $keys = @($Value.Keys | ForEach-Object { [string]$_ } | Sort-Object)
        $null = $Sb.Append('{'); $first = $true
        foreach ($k in $keys) {
            if (-not $first) { $null = $Sb.Append(',') }
            $first = $false
            $null = $Sb.Append((ConvertTo-OrchUsageJsonString $k)).Append(':')
            Add-OrchUsageCanonicalJson $Sb $Value[$k]
        }
        $null = $Sb.Append('}'); return
    }
    if ($Value -is [System.Collections.IEnumerable]) {
        $null = $Sb.Append('['); $first = $true
        foreach ($item in $Value) {
            if (-not $first) { $null = $Sb.Append(',') }
            $first = $false
            Add-OrchUsageCanonicalJson $Sb $item
        }
        $null = $Sb.Append(']'); return
    }
    $props = @($Value.PSObject.Properties)
    if ($props.Count -gt 0) {
        $keys = @($props | ForEach-Object { [string]$_.Name } | Sort-Object)
        $null = $Sb.Append('{'); $first = $true
        foreach ($k in $keys) {
            if (-not $first) { $null = $Sb.Append(',') }
            $first = $false
            $null = $Sb.Append((ConvertTo-OrchUsageJsonString $k)).Append(':')
            Add-OrchUsageCanonicalJson $Sb $Value.PSObject.Properties[$k].Value
        }
        $null = $Sb.Append('}'); return
    }
    $null = $Sb.Append((ConvertTo-Json -InputObject $Value -Compress))
}

function ConvertTo-OrchUsageCanonicalJson {
    param($Value)
    $sb = New-Object Text.StringBuilder
    Add-OrchUsageCanonicalJson $sb $Value
    return $sb.ToString()
}

function Get-OrchUsageLiveHashValue {
    param([string] $Key, $Value)
    if ($null -eq $Value) { return $Value }
    # These fields move on every read even when the data did not: the CLI window cutoff
    # is a clock stamp and resources.sampleMs is this render's duration.
    $drop = ''
    if ($Key -eq 'cli') { $drop = 'cutoffUtc' }
    elseif ($Key -eq 'resources') { $drop = 'sampleMs' }
    if ([string]::IsNullOrEmpty($drop)) { return $Value }
    if ($Value -is [System.Collections.IDictionary]) {
        $copy = [ordered]@{}
        foreach ($k in $Value.Keys) { if ([string]$k -ne $drop) { $copy[[string]$k] = $Value[$k] } }
        return $copy
    }
    return $Value
}

function Get-OrchUsageLiveHash {
    param($Value)
    # ConvertTo-Json is native C#; the old leaf-by-leaf canonical walk spent seconds per
    # pass on the same bytes. Section objects are ordered/built identically each pass.
    $json = ConvertTo-Json -InputObject $Value -Depth 18 -Compress
    if ($null -eq $json) { $json = 'null' }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes([string]$json)
        return ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').Substring(0, 16).ToLowerInvariant()
    } finally { $sha.Dispose() }
}

function Get-OrchUsageLiveSectionKeys {
    param($View)
    $skip = @('generatedUtc', 'localNow', 'liveSeq')
    return @($View.Keys | Where-Object { $skip -notcontains [string]$_ })
}

# Write usage\live.json atomically and keep the previous hashes in usage\live.prev.json.
# No write at all when every section hash matches the file already on disk.
function Write-OrchUsageLive {
    param([string] $Root, $View)
    $usageDir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($usageDir)) { $null = [IO.Directory]::CreateDirectory($usageDir) }
    $path = Join-Path $usageDir 'live.json'
    $prevPath = Join-Path $usageDir 'live.prev.json'
    $existing = $null
    if ([IO.File]::Exists($path)) {
        try { $existing = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { $existing = $null }
    }
    $seq = 0
    $oldHashes = @{}
    if ($null -ne $existing) {
        if ($null -ne $existing.seq) { $seq = [int]$existing.seq }
        if ($null -ne $existing.hashes) {
            foreach ($prop in $existing.hashes.PSObject.Properties) { $oldHashes[[string]$prop.Name] = [string]$prop.Value }
        }
    }
    $keys = @(Get-OrchUsageLiveSectionKeys $View)
    $sections = [ordered]@{}
    $hashes = [ordered]@{}
    foreach ($key in $keys) {
        $sections[$key] = $View[$key]
        $hashes[$key] = Get-OrchUsageLiveHash (Get-OrchUsageLiveHashValue $key $View[$key])
    }
    $unchanged = ($null -ne $existing)
    if ($unchanged) {
        if ($oldHashes.Count -ne $hashes.Count) { $unchanged = $false }
        else {
            foreach ($key in $keys) {
                if (-not $oldHashes.ContainsKey($key) -or [string]$oldHashes[$key] -ne [string]$hashes[$key]) {
                    $unchanged = $false; break
                }
            }
        }
    }
    if ($unchanged) { return [int]$seq }
    if ($null -ne $existing) {
        $prev = [ordered]@{ seq = $seq; hashes = $oldHashes }
        Write-OrchTextAtomic -Path $prevPath -Text (ConvertTo-Json -InputObject $prev -Depth 10 -Compress)
    }
    $newSeq = $seq + 1
    $doc = [ordered]@{ generatedUtc = [string]$View.generatedUtc; seq = $newSeq; sections = $sections; hashes = $hashes }
    Write-OrchTextAtomic -Path $path -Text (ConvertTo-Json -InputObject $doc -Depth 18 -Compress)
    return [int]$newSeq
}

# Called from Write-OrchUsagePage so one now pass builds DATA once and reuses it.
function Add-OrchUsageLive {
    param([string] $Root, $View)
    $seq = Write-OrchUsageLive -Root $Root -View $View
    if ($View -is [System.Collections.IDictionary]) { $View['liveSeq'] = [int]$seq }
    else { $View | Add-Member -NotePropertyName liveSeq -NotePropertyValue ([int]$seq) -Force }
    return $View
}

# GET /api/live?since=N: one read of live.json, no rebuild. Unknown/old seq means all
# sections are sent; an unchanged poll is {"seq":N,"generatedUtc":"...","changed":{}}.
function Get-OrchServeLive {
    param([string] $Root, [string] $Since, [switch] $IncludeCodex, [string] $CodexSince = '')
    $path = Join-Path (Join-Path $Root 'usage') 'live.json'
    $current = $null
    if ([IO.File]::Exists($path)) {
        try { $current = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { $current = $null }
    }
    if ($null -eq $current) {
        return [ordered]@{ seq = 0; generatedUtc = (Get-OrchUtc); changed = [ordered]@{} }
    }
    $seq = [int]$current.seq
    $sinceSeq = -1
    if (-not [int]::TryParse([string]$Since, [ref]$sinceSeq)) { $sinceSeq = -1 }
    $changed = [ordered]@{}
    $pageChanged = ($sinceSeq -ne $seq)
    if (-not $pageChanged) { $response = [ordered]@{ seq = $seq; generatedUtc = [string]$current.generatedUtc; changed = $changed } }
    else {
    $prev = $null
    $prevPath = Join-Path (Join-Path $Root 'usage') 'live.prev.json'
    if ([IO.File]::Exists($prevPath)) {
        try { $prev = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($prevPath, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { $prev = $null }
    }
    $hashes = @{}
    if ($null -ne $current.hashes) {
        foreach ($prop in $current.hashes.PSObject.Properties) { $hashes[[string]$prop.Name] = [string]$prop.Value }
    }
    $base = @{}
    $all = $false
    if ($sinceSeq -le 0) { $all = $true }
    elseif ($null -ne $prev -and [int]$prev.seq -eq $sinceSeq) {
        if ($null -ne $prev.hashes) {
            foreach ($prop in $prev.hashes.PSObject.Properties) { $base[[string]$prop.Name] = [string]$prop.Value }
        }
    } else { $all = $true }
    if ($null -ne $current.sections) {
        foreach ($prop in $current.sections.PSObject.Properties) {
            $key = [string]$prop.Name
            $hash = ''
            if ($hashes.ContainsKey($key)) { $hash = [string]$hashes[$key] }
            if ($all -or -not $base.ContainsKey($key) -or [string]$base[$key] -ne $hash) {
                $changed[$key] = $prop.Value
            }
        }
    }
        $response = [ordered]@{ seq = $seq; generatedUtc = [string]$current.generatedUtc; changed = $changed }
    }
    if ($IncludeCodex -and (Test-Path function:Get-OrchUsageCodexProjection)) {
        $today = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
        $sinceDate = [string]$current.sections.since
        $weekFrom = (Get-Date).Date.AddDays(-6).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
        $projection = Get-OrchUsageCodexProjection -Root $Root -Today $today -WeekFrom $weekFrom -Since $sinceDate
        if (-not [bool]$projection.codexUsage.available -and [bool]$current.sections.codexUsage.available) {
            $usage = [ordered]@{}
            foreach ($property in $current.sections.codexUsage.PSObject.Properties) { $usage[[string]$property.Name] = $property.Value }
            $usage.stale = $true; $usage.partial = $true
            $usage.notice = 'Cached Codex refresh is unavailable; last published totals are shown.'
            $fallbackDays = @($current.sections.days | Where-Object { [string]$_.provider -eq 'codex' -and [string]$_.date -le $today })
            $projection.days = @($fallbackDays | Where-Object { [string]::IsNullOrWhiteSpace($sinceDate) -or [string]$_.date -ge $sinceDate } | Select-Object -Last 30)
            $projection.today = Get-OrchUsageProviderWindow @($fallbackDays | Where-Object { [string]$_.date -eq $today }) 'codex' $today
            $projection.week = Get-OrchUsageProviderWindow @($fallbackDays | Where-Object { [string]$_.date -ge $weekFrom }) 'codex' $weekFrom
            $usage.coverage = [ordered]@{ today = $today; weekFrom = $weekFrom; days = $fallbackDays.Count }
            $projection.codexUsage = $usage
            $projection.revision = [string]$current.sections.codexRevision + '|fallback|' + $today + '|' + $sinceDate
        }
        $response['codexRevision'] = [string]$projection.revision
        if ($pageChanged -or [string]$CodexSince -cne [string]$projection.revision) {
            $response['codex'] = [ordered]@{
                days = @($projection.days)
                today = $projection.today
                week = $projection.week
                codexUsage = $projection.codexUsage
            }
        }
    }
    return $response
}
