if (-not (Test-Path function:Get-OrchUsageBridgeRootsOverride) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchUsageRead.ps1 - incremental, read-only usage aggregation for cron-free dashboards.
# Windows PowerShell 5.1 only. Nothing here calls an AI service or rewrites a source file.
if (-not (Test-Path function:Update-OrchCodexUsage)) { . (Join-Path $PSScriptRoot 'OrchCodexUsage.ps1') }
if (-not (Test-Path function:Get-OrchUsageNestedBridgeRoots)) { . (Join-Path $PSScriptRoot 'OrchUsageNestedRoots.ps1') }

function Get-OrchUsageLong {
    param($Value)
    $n = [long]0
    if ($null -ne $Value -and [long]::TryParse([string]$Value, [ref]$n)) { return $n }
    return [long]0
}

function Get-OrchUsageUtcStamp {
    param([DateTime] $Value)
    return $Value.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

# Seen ids are persisted as a short hash, not the raw id: the global set stays a few
# hundred KB and no message text or id is copied into the state file. 128 bits is
# plenty for the ~6k live ids; a collision would need 2^64 ids to become likely.
function Get-OrchUsageIdHash {
    param([string] $Id)
    if ([string]::IsNullOrEmpty($Id)) { return '' }
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            $bytes = [Text.Encoding]::UTF8.GetBytes($Id)
            return ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').Substring(0, 32)
        } finally { $sha.Dispose() }
    } catch {
        # Never let a crypto failure hide messages; the raw id is still a safe set key.
        return $Id
    }
}

# Every test override is honoured only when the state root is inside the lab test-state.
# This is the same guard as Get-OrchGate: a stray environment variable can never point
# production at fixture data.
function Test-OrchUsageUnderTest {
    param([string] $Root)
    return (Test-OrchUnderTestState $Root)
}

function Get-OrchUsageOverride {
    param([string] $Root, [string] $Name)
    if (-not (Test-OrchUsageUnderTest $Root)) { return $null }
    $value = [Environment]::GetEnvironmentVariable($Name)
    if ([string]::IsNullOrWhiteSpace($value)) { return $null }
    return $value
}

function Get-OrchUsageListOverride {
    param([string] $Root, [string] $Name)
    $raw = Get-OrchUsageOverride $Root $Name
    if ($null -eq $raw) { return $null }
    $list = @()
    foreach ($part in ($raw -split ';')) {
        if ([string]::IsNullOrWhiteSpace($part)) { continue }
        $list += [IO.Path]::GetFullPath($part.Trim())
    }
    return @($list)
}

function Get-OrchUsageClaudeRoots {
    param([string] $Root)
    $override = Get-OrchUsageListOverride $Root 'ORCH_TEST_USAGE_CLAUDE_ROOTS'
    if ($null -ne $override) { return @($override) }
    # A test-state run never falls back to the live transcript tree: suites are fixture-only
    # unless they pass an explicit ORCH_TEST_USAGE_CLAUDE_ROOTS. The explicit test seam is
    # for the isolation must-detect, which proves the fallback would otherwise be read.
    if (Test-OrchUsageUnderTest $Root) {
        if ((Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_ALLOW_REAL_ROOTS') -ne '1') { return @() }
    }
    $list = @()
    $profileHome = $env:USERPROFILE
    if ([string]::IsNullOrWhiteSpace($profileHome)) { $profileHome = 'C:\Users\codyc' }
    $projects = Join-Path $profileHome '.claude\projects'
    if ([IO.Directory]::Exists($projects)) {
        foreach ($d in @(Get-ChildItem -LiteralPath $projects -Directory -Filter 'A--Zombera*' -ErrorAction SilentlyContinue)) {
            $list += [IO.Path]::GetFullPath($d.FullName)
        }
    }
    return @($list)
}

function Get-OrchUsageBridgeRoots {
    param([string] $Root)
    $override = Get-OrchUsageListOverride $Root 'ORCH_TEST_USAGE_BRIDGE_ROOTS'
    if ($null -ne $override) { return @($override) }
    $explicit = @(Get-OrchUsageBridgeRootsOverride)
    if ($explicit.Count -gt 0) { return @($explicit) }
    if (Test-OrchUsageUnderTest $Root) {
        if ($null -eq (Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_NESTED_TEMP_ROOT')) { return @() }
        return @(Get-OrchUsageNestedBridgeRoots -Root $Root)
    }
    $list = @()
    $main = Get-OrchBridgeRootPath $Root
    if ([IO.Directory]::Exists($main)) { $list += $main }
    $worktrees = Get-OrchWorktreesRootPath
    if ([IO.Directory]::Exists($worktrees)) {
        foreach ($wt in @(Get-ChildItem -LiteralPath $worktrees -Directory -ErrorAction SilentlyContinue)) {
            $p = Join-Path $wt.FullName 'artifacts\agent-bridge'
            if ([IO.Directory]::Exists($p)) { $list += $p }
        }
    }
    $temp = 'A:\ZomberaTemp'
    if ([IO.Directory]::Exists($temp)) {
        foreach ($lab in @(Get-ChildItem -LiteralPath $temp -Directory -ErrorAction SilentlyContinue)) {
            $p = Join-Path $lab.FullName 'artifacts\agent-bridge'
            if ([IO.Directory]::Exists($p)) { $list += $p }
        }
    }
    $list += @(Get-OrchUsageNestedBridgeRoots -Root $Root)
    return @($list | Select-Object -Unique)
}

function Get-OrchUsageEditorJobPath {
    param([string] $Root)
    $override = Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_EDITOR_JOB'
    if ($null -ne $override) { return [IO.Path]::GetFullPath($override) }
    if (Test-OrchUsageUnderTest $Root) { return '' }
    return (Join-Path (Get-OrchJobsRootPath) 'last-job.txt')
}

function Get-OrchUsageNamesPath {
    param([string] $Root)
    $override = Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_NAMES'
    if ($null -ne $override) { return [IO.Path]::GetFullPath($override) }
    return (Join-Path (Join-Path $Root 'usage') 'names.json')
}

function Get-OrchUsagePricesPath {
    param([string] $Root)
    $override = Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_PRICES'
    if ($null -ne $override) { return [IO.Path]::GetFullPath($override) }
    return (Join-Path (Join-Path $Root 'usage') 'prices.json')
}

function Get-OrchUsageClaudeFiles {
    param([string] $Root)
    $files = @()
    foreach ($projectRoot in @(Get-OrchUsageClaudeRoots $Root)) {
        if (-not [IO.Directory]::Exists($projectRoot)) { continue }
        $project = [IO.Path]::GetFileName($projectRoot.TrimEnd('\'))
        try {
            foreach ($f in @(Get-ChildItem -LiteralPath $projectRoot -Recurse -File -Filter '*.jsonl' -ErrorAction SilentlyContinue)) {
                $files += [pscustomobject]@{ Path = [IO.Path]::GetFullPath($f.FullName); Project = $project }
            }
        } catch { }
    }
    # Path order makes "the first transcript it is read from" deterministic across refreshes.
    return @($files | Sort-Object Path)
}

# A file is unchanged only when path, length and last-write ticks all match the record.
# This is checked before Read-OrchUsageAppend and before any per-file PowerShell work.
function Test-OrchUsageRecordUnchanged {
    param([string] $Path, $FileRec)
    if (-not [IO.File]::Exists($Path)) { return $false }
    try {
        $info = New-Object IO.FileInfo($Path)
        return ([long]$info.Length -eq [long]$FileRec.size -and [long]$info.LastWriteTimeUtc.Ticks -eq [long]$FileRec.mtime)
    } catch { return $false }
}

# A run folder's metadata changes only when one of its sidecar files changes. The key is
# the folder path plus each input's length and last-write ticks, so a warm refresh can
# trust the cache without reading summary.json/task.txt/provider.txt/run.json again.
function Get-OrchUsageRunMetaKey {
    param([string] $Folder)
    $parts = New-Object 'System.Collections.Generic.List[string]'
    $parts.Add(([IO.Path]::GetFullPath($Folder)).TrimEnd('\'))
    foreach ($name in @('summary.txt', 'task.txt', 'provider.txt', 'run.json')) {
        $path = Join-Path $Folder $name
        try {
            if ([IO.File]::Exists($path)) {
                $info = New-Object IO.FileInfo($path)
                $parts.Add($name + ':' + [string]$info.Length + ':' + [string]$info.LastWriteTimeUtc.Ticks)
            } else { $parts.Add($name + ':-') }
        } catch { $parts.Add($name + ':?') }
    }
    return ($parts -join '|')
}

$script:OrchUsageRunMetaCacheRoot = ''
$script:OrchUsageRunMetaCacheLoaded = $false
$script:OrchUsageRunMetaCache = @{}
$script:OrchUsageRunMetaSeen = @{}
$script:OrchUsageFileOpens = 0

function Read-OrchUsageRunMetaCache {
    param([string] $Root)
    if ($script:OrchUsageRunMetaCacheLoaded -and $script:OrchUsageRunMetaCacheRoot -eq $Root) { return }
    $script:OrchUsageRunMetaCacheRoot = $Root
    $script:OrchUsageRunMetaCacheLoaded = $true
    $script:OrchUsageRunMetaCache = @{}
    $script:OrchUsageRunMetaSeen = @{}
    $path = Join-Path (Join-Path $Root 'usage') 'run-meta-cache.json'
    if (-not [IO.File]::Exists($path)) { return }
    try {
        $doc = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $doc -or $null -eq $doc.folders) { return }
        foreach ($p in @($doc.folders.PSObject.Properties)) {
            $entry = $p.Value
            if ($null -eq $entry -or $null -eq $entry.meta) { continue }
            $m = $entry.meta
            $start = [DateTime]::MinValue
            if (-not [string]::IsNullOrWhiteSpace([string]$m.start)) {
                try {
                    $start = [DateTime]::Parse([string]$m.start, [Globalization.CultureInfo]::InvariantCulture,
                        [Globalization.DateTimeStyles]::RoundtripKind)
                } catch { }
            }
            $meta = [pscustomobject]@{
                Folder = [string]$m.folder; Name = [string]$m.name; Pid = [int]$m.pid; Start = $start
                HasSummary = [bool]$m.hasSummary; Elapsed = $m.elapsed; Exit = $m.exit
                Status = [string]$m.status; Brief = [string]$m.brief; Lab = [bool]$m.lab; Provider = [string]$m.provider
            }
            $script:OrchUsageRunMetaCache[$p.Name] = [pscustomobject]@{ Key = [string]$entry.key; Meta = $meta }
        }
    } catch { }
}

function Save-OrchUsageRunMetaCache {
    param([string] $Root)
    if (-not $script:OrchUsageRunMetaCacheLoaded -or $script:OrchUsageRunMetaCacheRoot -ne $Root) { return }
    $folders = [ordered]@{}
    foreach ($path in @($script:OrchUsageRunMetaSeen.Keys)) {
        $hit = $script:OrchUsageRunMetaCache[$path]
        if ($null -eq $hit) { continue }
        $m = $hit.Meta
        $folders[[string]$path] = [ordered]@{
            key = [string]$hit.Key
            meta = [ordered]@{
                folder = [string]$m.Folder; name = [string]$m.Name; pid = [int]$m.Pid
                start = $(if ($m.Start -eq [DateTime]::MinValue) { '' } else { $m.Start.ToString('o', [Globalization.CultureInfo]::InvariantCulture) })
                hasSummary = [bool]$m.HasSummary; elapsed = $m.Elapsed; exit = $m.Exit
                status = [string]$m.Status; brief = [string]$m.Brief; lab = [bool]$m.Lab; provider = [string]$m.Provider
            }
        }
    }
    Write-OrchUsageJson -Path (Join-Path (Join-Path $Root 'usage') 'run-meta-cache.json') -Value ([ordered]@{ version = 1; folders = $folders })
}

function Get-OrchUsageRunMetaPersisted {
    param([string] $Folder, [string] $Root)
    if (-not [string]::IsNullOrWhiteSpace($Root)) { Read-OrchUsageRunMetaCache $Root }
    $key = Get-OrchUsageRunMetaKey $Folder
    if (-not [string]::IsNullOrWhiteSpace($Root)) { $script:OrchUsageRunMetaSeen[$Folder] = $true }
    $hit = $script:OrchUsageRunMetaCache[$Folder]
    if ($null -ne $hit -and [string]$hit.Key -eq $key) { return $hit.Meta }
    $meta = Get-OrchUsageRunMeta $Folder
    $script:OrchUsageRunMetaCache[$Folder] = [pscustomobject]@{ Key = $key; Meta = $meta }
    return $meta
}

# The bridge tree holds thousands of run folders; enumerating it on every refresh is pure
# waste when neither a bridge root nor one of its batch-* children changed. The folder list
# is cached with those directory stamps, so a new run folder always invalidates its root.
$script:OrchUsageRunFolderCacheRoot = ''
$script:OrchUsageRunFolderCacheLoaded = $false
$script:OrchUsageRunFolderValues = @{}
$script:OrchUsageRunFolderSeen = @{}

function Read-OrchUsageRunFolderCache {
    param([string] $Root)
    if ($script:OrchUsageRunFolderCacheLoaded -and $script:OrchUsageRunFolderCacheRoot -eq $Root) { return }
    $script:OrchUsageRunFolderCacheRoot = $Root
    $script:OrchUsageRunFolderCacheLoaded = $true
    $script:OrchUsageRunFolderValues = @{}
    $script:OrchUsageRunFolderSeen = @{}
    $path = Join-Path (Join-Path $Root 'usage') 'run-folders-cache.json'
    if (-not [IO.File]::Exists($path)) { return }
    try {
        $doc = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $doc -or $null -eq $doc.roots) { return }
        foreach ($p in @($doc.roots.PSObject.Properties)) {
            $batches = @()
            foreach ($b in @($p.Value.batches)) { $batches += [pscustomobject]@{ Path = [string]$b.path; Ticks = [long]$b.ticks } }
            $script:OrchUsageRunFolderValues[[string]$p.Name] = [pscustomobject]@{
                RootTicks = [long]$p.Value.rootTicks; Batches = @($batches); Runs = @($p.Value.runs | ForEach-Object { [string]$_ })
            }
        }
    } catch { }
}

function Save-OrchUsageRunFolderCache {
    param([string] $Root)
    if (-not $script:OrchUsageRunFolderCacheLoaded -or $script:OrchUsageRunFolderCacheRoot -ne $Root) { return }
    $roots = [ordered]@{}
    foreach ($path in @($script:OrchUsageRunFolderSeen.Keys)) {
        $hit = $script:OrchUsageRunFolderValues[$path]
        if ($null -eq $hit) { continue }
        $batches = @()
        foreach ($b in @($hit.Batches)) { $batches += [ordered]@{ path = [string]$b.Path; ticks = [long]$b.Ticks } }
        $roots[[string]$path] = [ordered]@{ rootTicks = [long]$hit.RootTicks; batches = @($batches); runs = @($hit.Runs) }
    }
    Write-OrchUsageJson -Path (Join-Path (Join-Path $Root 'usage') 'run-folders-cache.json') -Value ([ordered]@{ version = 1; roots = $roots })
}

# A run folder is timestamp-pid under a bridge root. A batch-* folder may hold a
# handful of runs; we look one level inside it, never deeper.
function Get-OrchUsageRunFolders {
    param([string] $Root)
    $runs = New-Object 'System.Collections.Generic.List[string]'
    $roots = @()
    if (Test-Path function:Get-OrchUsageBridgeRootsFast) { $roots = @(Get-OrchUsageBridgeRootsFast $Root) }
    else { $roots = @(Get-OrchUsageBridgeRoots $Root) }
    Read-OrchUsageRunFolderCache $Root
    foreach ($bridgeRoot in $roots) {
        if (-not [IO.Directory]::Exists($bridgeRoot)) { continue }
        if ([IO.Path]::GetFileName($bridgeRoot.TrimEnd('\')) -match '^\d{8}-\d{6}-\d+$') { $runs.Add($bridgeRoot); continue }
        $rootTicks = [long]0
        try { $rootTicks = ([IO.Directory]::GetLastWriteTimeUtc($bridgeRoot)).Ticks } catch { }
        $hit = $script:OrchUsageRunFolderValues[$bridgeRoot]
        $ok = ($null -ne $hit -and [long]$hit.RootTicks -eq $rootTicks)
        if ($ok) {
            foreach ($b in @($hit.Batches)) {
                try {
                    if (-not [IO.Directory]::Exists([string]$b.Path) -or
                        ([IO.Directory]::GetLastWriteTimeUtc([string]$b.Path)).Ticks -ne [long]$b.Ticks) { $ok = $false; break }
                } catch { $ok = $false; break }
            }
        }
        # A root that still holds an open run is rescanned even when its directory stamp
        # did not move: that is how a just-written summary/final is noticed. If no sealed
        # set was loaded for this Root, scan rather than trust a stale set.
        if ($ok -and $null -ne $script:OrchUsageSealedRunPaths -and [string]$script:OrchUsageSealedRoot -eq $Root) {
            foreach ($r in @($hit.Runs)) {
                if (-not $script:OrchUsageSealedRunPaths.ContainsKey([string]$r)) { $ok = $false; break }
            }
        } elseif ($ok) { $ok = $false }
        if ($ok) {
            $script:OrchUsageRunFolderSeen[$bridgeRoot] = $true
            foreach ($r in @($hit.Runs)) { $runs.Add([string]$r) }
            continue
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
        $script:OrchUsageRunFolderValues[$bridgeRoot] = [pscustomobject]@{ RootTicks = $rootTicks; Batches = @($batches); Runs = @($list) }
        $script:OrchUsageRunFolderSeen[$bridgeRoot] = $true
        foreach ($r in $list) { $runs.Add([string]$r) }
    }
    Save-OrchUsageRunFolderCache $Root
    return @($runs | Select-Object -Unique)
}

function Read-OrchUsageFirstLine {
    param([string] $Path, [int] $Max)
    if (-not [IO.File]::Exists($Path)) { return '' }
    $reader = $null
    try {
        $script:OrchUsageFileOpens++
        $reader = New-Object IO.StreamReader($Path, [Text.Encoding]::UTF8, $false)
        $line = $reader.ReadLine()
        if ($null -eq $line) { return '' }
        $line = $line.Trim()
        if ($line.Length -gt $Max) { $line = $line.Substring(0, $Max) }
        return $line
    } catch { return '' }
    finally { if ($null -ne $reader) { $reader.Dispose() } }
}

function Get-OrchUsageRunMeta {
    param([string] $Folder)
    $name = [IO.Path]::GetFileName($Folder.TrimEnd('\'))
    $m = [regex]::Match($name, '^(\d{8})-(\d{6})-(\d+)$')
    $start = [DateTime]::MinValue
    $procId = 0
    if ($m.Success) {
        $procId = [int]$m.Groups[3].Value
        try {
            $start = [DateTime]::ParseExact($m.Groups[1].Value + '-' + $m.Groups[2].Value,
                'yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::AssumeLocal)
        } catch { }
    }
    $summaryPath = Join-Path $Folder 'summary.txt'
    $hasSummary = [IO.File]::Exists($summaryPath)
    $elapsed = $null
    $exitCode = $null
    if ($hasSummary) {
        $script:OrchUsageFileOpens++
        foreach ($line in @([IO.File]::ReadLines($summaryPath))) {
            $sm = [regex]::Match([string]$line, '^elapsed:\s*([0-9]+(?:\.[0-9]+)?)s\s*$')
            if ($sm.Success -and $null -eq $elapsed) {
                $v = [double]0
                if ([double]::TryParse($sm.Groups[1].Value, [Globalization.NumberStyles]::Float,
                    [Globalization.CultureInfo]::InvariantCulture, [ref]$v)) { $elapsed = $v }
            }
            $xm = [regex]::Match([string]$line, '^exit:\s*(-?\d+)\s*$')
            if ($xm.Success -and $null -eq $exitCode) { $exitCode = [int]$xm.Groups[1].Value }
        }
    }
    # A brief's first "# " heading beats the scope-lock prose; the row title uses the same rule.
    $brief = Get-OrchUsageRunTitle $Folder
    if ([string]::IsNullOrWhiteSpace($brief)) { $brief = Read-OrchUsageFirstLine (Join-Path $Folder 'task.txt') 120 }
    $lab = $Folder.StartsWith('A:\ZomberaTemp\', [StringComparison]::OrdinalIgnoreCase)
    $provider = 'deepseek'
    $providerPath = Join-Path $Folder 'provider.txt'
    if ([IO.File]::Exists($providerPath)) {
        try { $script:OrchUsageFileOpens++; $provider = ([IO.File]::ReadAllText($providerPath, [Text.Encoding]::UTF8)).Trim().ToLowerInvariant() } catch { $provider = 'deepseek' }
    }
    if ($provider -notin @('deepseek', 'codex', 'antigravity')) {
        $runJson = Join-Path $Folder 'run.json'
        if ([IO.File]::Exists($runJson)) {
            try { $script:OrchUsageFileOpens++; $provider = ([string]((ConvertFrom-Json ([IO.File]::ReadAllText($runJson, [Text.Encoding]::UTF8))).provider)).Trim().ToLowerInvariant() } catch { }
        }
    }
    if ($provider -notin @('deepseek', 'codex', 'antigravity')) { $provider = 'deepseek' }
    $status = 'no-report'
    if ($hasSummary) { if ($exitCode -eq 0) { $status = 'pass' } else { $status = 'fail' } }
    return [pscustomobject]@{
        Folder = $Folder; Name = $name; Pid = $procId; Start = $start
        HasSummary = $hasSummary; Elapsed = $elapsed; Exit = $exitCode
        Status = $status; Brief = $brief; Lab = $lab; Provider = $provider
    }
}

# A sealed run keeps its parsed metadata in the cursor, read back as the same object shape.
function Read-OrchUsageSealedMeta {
    param($Node)
    if ($null -eq $Node) { return $null }
    $start = [DateTime]::MinValue
    if (-not [string]::IsNullOrWhiteSpace([string]$Node.start)) {
        try {
            $start = [DateTime]::Parse([string]$Node.start, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind)
        } catch { }
    }
    return [pscustomobject]@{
        Folder = [string]$Node.folder; Name = [string]$Node.name; Pid = [int]$Node.pid; Start = $start
        HasSummary = [bool]$Node.hasSummary; Elapsed = $Node.elapsed; Exit = $Node.exit
        Status = [string]$Node.status; Brief = [string]$Node.brief; Lab = [bool]$Node.lab; Provider = [string]$Node.provider
    }
}

# Summary, final or a Codex record is written only when the bridge has finished. The
# check is metadata-only: no run file is opened, and a sealed record never checks again.
function Test-OrchUsageRunSealed {
    param([string] $Folder, $Meta = $null)
    if ($null -ne $Meta -and [bool]$Meta.HasSummary) { return $true }
    foreach ($name in @('final.txt', 'run.json')) {
        try { if ([IO.File]::Exists((Join-Path $Folder $name))) { return $true } } catch { }
    }
    return $false
}

function New-OrchUsageAgg {
    param([string] $Id, [string] $Project)
    return @{
        id = $Id; project = $Project; cwd = ''; branch = ''
        first = ''; last = ''; messages = [long]0
        input = [long]0; cacheWrite = [long]0; cacheRead = [long]0
        output = [long]0; thinking = [long]0; days = @{}
        # hour keys are local "yyyy-MM-ddTHH" so the activity chart follows the
        # machine's clock; dayModels keys are "yyyy-MM-dd|model" for today's spend.
        hours = @{}; dayModels = @{}
    }
}

function New-OrchUsageRunAgg {
    return @{
        input = [long]0; output = [long]0; cacheRead = [long]0; cacheWrite = [long]0
        total = [long]0; steps = [long]0; hours = @{}
    }
}

function New-OrchUsageFileRecord {
    param([string] $Kind, [string] $Project)
    return @{
        kind = $Kind; project = $Project; size = [long]0; offset = [long]0; mtime = [long]0
        ids = @(); pending = @{}; tail = ''; agg = (New-OrchUsageAgg ([IO.Path]::GetFileNameWithoutExtension($Project)) $Project)
        run = (New-OrchUsageRunAgg); sealed = $false; sealedMeta = $null
    }
}

function Write-OrchUsageJson {
    param([string] $Path, $Value)
    # Compact: the cursor holds every per-file ledger and every seen id, so indentation
    # would multiply a ~13 MB file to ~69 MB and the next read would pay for all of it.
    $json = ConvertTo-Json -InputObject $Value -Depth 12 -Compress
    $text = $json + "`n"
    # Identical bytes are not a change. Keeping the mtime stable lets cache keys (cli.json
    # for the CLI history snapshot) and the whole-pass digest stay valid on a no-op run.
    try {
        if ([IO.File]::Exists($Path) -and ([IO.FileInfo]$Path).Length -eq [Text.Encoding]::UTF8.GetByteCount($text)) {
            if ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) -ceq $text) { return }
        }
    } catch { }
    Write-OrchTextAtomic -Path $Path -Text $text
}

function Update-OrchUsage {
    param([string] $Root)
    $script:OrchUsageFileOpens = 0
    $usageDir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($usageDir)) { $null = [IO.Directory]::CreateDirectory($usageDir) }
    $budgetBytes = [long](200 * 1024 * 1024)
    $rawBudget = Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_BUDGET_KB'
    if ($null -ne $rawBudget) {
        $kb = 0
        if ([int]::TryParse($rawBudget, [ref]$kb) -and $kb -gt 0) { $budgetBytes = [long]$kb * 1024 }
    }
    $noDedupe = $false
    if ((Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_NO_DEDUPE') -eq '1') { $noDedupe = $true }
    # Test-only must-trip control: disabling the JSON anchor makes a fake usage quoted in
    # tool-result text look like the real one. Guarded by the test-state check above.
    $unanchored = $false
    if ((Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_UNANCHORED') -eq '1') { $unanchored = $true }
    $patterns = New-OrchUsageFastPatterns -Unanchored $unanchored
    # Test-only must-trip control: restore the old per-transcript dedupe. It is honoured
    # only under test-state, so a stray variable can never split the production set.
    $perFileDedupe = $false
    if ((Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_PER_FILE_DEDUPE') -eq '1') { $perFileDedupe = $true }
    $globalMode = (-not $perFileDedupe -and -not $noDedupe)
    $cursor = Read-OrchUsageCursor $Root
    if (Test-Path function:Clear-OrchUsageCursorMemory) { Clear-OrchUsageCursorMemory }
    # Sealed folders are skipped by the run scan and by the now pass; the sets are also
    # what lets the folder cache skip a whole bridge root that has no open run left.
    $script:OrchUsageSealedRoot = $Root
    $script:OrchUsageSealedRunPaths = @{}
    $script:OrchUsageSealedSummaryPaths = @{}
    foreach ($sealedPath in @($cursor.files.Keys)) {
        $sealedRec = $cursor.files[$sealedPath]
        if ([string]$sealedRec.kind -ne 'run' -or -not [bool]$sealedRec.sealed) { continue }
        $sealedFolder = ''
        try { $sealedFolder = [IO.Path]::GetDirectoryName([string]$sealedPath) } catch { }
        if ([string]::IsNullOrWhiteSpace($sealedFolder)) { continue }
        $script:OrchUsageSealedRunPaths[$sealedFolder] = $true
        if ($null -ne $sealedRec.sealedMeta -and [bool]$sealedRec.sealedMeta.HasSummary) {
            $script:OrchUsageSealedSummaryPaths[$sealedFolder] = $true
        }
    }
    $globalSeen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($h in @($cursor.seen)) { if (-not [string]::IsNullOrWhiteSpace([string]$h)) { $null = $globalSeen.Add([string]$h) } }
    $budget = @{ Remaining = $budgetBytes }
    $catchingUp = $false
    $bytesRead = [long]0
    $slowParsed = [long]0
    $clock = [Diagnostics.Stopwatch]::StartNew()
    # CLI timing has its own incremental ledger. The cursor keeps only pending calls,
    # so an unchanged refresh reads zero bytes and returns the same records.
    $nowUtc = [DateTime]::UtcNow
    $cliRecords = Read-OrchUsageCliRecords $Root
    $swapCli = ((Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_CLI_SWAP_TIMESTAMPS') -eq '1')

    foreach ($file in @(Get-OrchUsageClaudeFiles $Root)) {
        $path = [string]$file.Path
        if (-not $cursor.files.ContainsKey($path)) {
            $cursor.files[$path] = New-OrchUsageFileRecord 'transcript' ([string]$file.Project)
            $cursor.files[$path].agg.id = [IO.Path]::GetFileNameWithoutExtension($path)
        }
        $rec = $cursor.files[$path]
        $rec.kind = 'transcript'; $rec.project = [string]$file.Project
        if ([string]::IsNullOrWhiteSpace([string]$rec.agg.id)) { $rec.agg.id = [IO.Path]::GetFileNameWithoutExtension($path) }
        # Unchanged means the same path, length and last-write ticks the cursor recorded.
        # Skip before building the per-file hash set or touching the file at all.
        $info = $null
        try { $info = New-Object IO.FileInfo($path) } catch { $info = $null }
        if ($null -ne $info -and $info.Exists -and [long]$info.Length -eq [long]$rec.size -and
            [long]$info.LastWriteTimeUtc.Ticks -eq [long]$rec.mtime) { continue }
        $fileSeen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
        foreach ($id in @($rec.ids)) { if (-not [string]::IsNullOrWhiteSpace([string]$id)) { $null = $fileSeen.Add([string]$id) } }
        $seen = $fileSeen
        if ($globalMode) { $seen = $globalSeen }
        $contrib = $null
        if ($globalMode) { $contrib = New-Object 'System.Collections.Generic.List[string]' }
        # Read-OrchUsageAppend clears rec.ids on a reset, so keep the prior contributions
        # here to give them back to the global set before this file is read from zero.
        $priorIds = @($rec.ids)
        $chunk = Read-OrchUsageAppend -Path $path -FileRec $rec -Budget $budget
        $bytesRead += [long]$chunk.Bytes
        if ($chunk.Reset) {
            if ($globalMode) { foreach ($h in $priorIds) { $null = $globalSeen.Remove([string]$h) } }
            $rec.ids = @(); $fileSeen.Clear(); $rec.pending = @{}
            Remove-OrchUsageCliFile $cliRecords $path
            $rec.agg = New-OrchUsageAgg ([IO.Path]::GetFileNameWithoutExtension($path)) ([string]$file.Project)
        }
        if ($null -eq $rec.pending) { $rec.pending = @{} }
        foreach ($text in $chunk.Lines) {
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            $wantCli = ($text.IndexOf('"tool_use"', [StringComparison]::Ordinal) -ge 0 -and
                $text.IndexOf('"command"', [StringComparison]::Ordinal) -ge 0)
            if (-not $wantCli -and $text.IndexOf('"tool_result"', [StringComparison]::Ordinal) -ge 0) {
                # A later result for a different call still means the chat moved on, so
                # every tool_result line is offered while this transcript has pending calls.
                $wantCli = ([int]$rec.pending.Count -gt 0)
            }
            if ($wantCli) {
                $cliObj = $null
                try { $cliObj = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $cliObj = $null }
                if ($null -ne $cliObj) {
                    Update-OrchUsageClaudeCli $rec $cliObj $cliRecords $path ([IO.Path]::GetFileNameWithoutExtension($path)) $swapCli
                }
            }
            if ($text.IndexOf('"usage"', [StringComparison]::Ordinal) -lt 0) { continue }
            if (-not (Add-OrchUsageTranscriptFast $rec $text $patterns $seen $noDedupe $contrib)) {
                $slowParsed++
                $obj = $null
                try { $obj = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $obj = $null }
                if ($null -ne $obj) { Add-OrchUsageTranscriptLine $rec $obj $seen $noDedupe $contrib }
            }
        }
        if ($chunk.Lines.Count -gt 0) {
            if ($globalMode) {
                $owned = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
                foreach ($h in @($rec.ids)) { $null = $owned.Add([string]$h) }
                foreach ($h in @($contrib)) { $null = $owned.Add([string]$h) }
                $rec.ids = @($owned)
            } else { $rec.ids = @($seen) }
        }
        if ($chunk.More) { $catchingUp = $true }
        if ([long]$budget.Remaining -le 0 -and $bytesRead -lt $budgetBytes) { $catchingUp = $true }
    }

    foreach ($folder in @(Get-OrchUsageRunFolders $Root)) {
        $eventsPath = Join-Path $folder 'events.ndjson'
        if (-not $cursor.files.ContainsKey($eventsPath)) {
            $cursor.files[$eventsPath] = New-OrchUsageFileRecord 'run' ''
        }
        $rec = $cursor.files[$eventsPath]
        $rec.kind = 'run'; $rec.project = ''
        if ([bool]$rec.sealed -and $null -ne $rec.sealedMeta) {
            # Sealed: never open this folder's files again. Totals already live in $rec.run.
            $script:OrchUsageSealedRunPaths[$folder] = $true
            if ([bool]$rec.sealedMeta.HasSummary) { $script:OrchUsageSealedSummaryPaths[$folder] = $true }
            continue
        }
        # Metadata is resolved once; its summary flag is the cheapest seal test. A final.txt
        # or Codex run.json without summary still seals, and is checked metadata-only.
        $meta = Get-OrchUsageRunMetaPersisted -Folder $folder -Root $Root
        $sealedNow = Test-OrchUsageRunSealed -Folder $folder -Meta $meta
        if (Test-OrchUsageRecordUnchanged $eventsPath $rec) {
            if ($sealedNow) {
                $rec.sealed = $true; $rec.sealedMeta = $meta
                $script:OrchUsageSealedRunPaths[$folder] = $true
                if ([bool]$meta.HasSummary) { $script:OrchUsageSealedSummaryPaths[$folder] = $true }
            }
            continue
        }
        # Step events carry no timestamp. Bucket them under the run's start hour (the only
        # time on disk); older runs read at startup therefore do not land in "now".
        $runHour = ''
        if ($meta.Start -ne [DateTime]::MinValue) {
            $runHour = $meta.Start.ToString('yyyy-MM-ddTHH', [Globalization.CultureInfo]::InvariantCulture)
        } else {
            try { $runHour = ([IO.DirectoryInfo]$folder).LastWriteTime.ToString('yyyy-MM-ddTHH', [Globalization.CultureInfo]::InvariantCulture) } catch { }
        }
        $chunk = Read-OrchUsageAppend -Path $eventsPath -FileRec $rec -Budget $budget
        $bytesRead += [long]$chunk.Bytes
        if ($chunk.Reset) { $rec.run = New-OrchUsageRunAgg; $rec.ids = @(); $rec.pending = @{}; Remove-OrchUsageCliFile $cliRecords $eventsPath }
        if ($null -eq $rec.pending) { $rec.pending = @{} }
        foreach ($text in $chunk.Lines) {
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            if ($text.IndexOf('"tool_call"', [StringComparison]::Ordinal) -ge 0 -or $text.IndexOf('"tool_result"', [StringComparison]::Ordinal) -ge 0) {
                $cliObj = $null
                try { $cliObj = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $cliObj = $null }
                if ($null -ne $cliObj) {
                    Update-OrchUsageRunCli $rec $cliObj $cliRecords $eventsPath ([string]$meta.Name) $swapCli
                }
            }
            if ($text.IndexOf('"usage"', [StringComparison]::Ordinal) -lt 0) { continue }
            if (-not (Add-OrchUsageRunFast $rec $text $patterns $runHour)) {
                $slowParsed++
                $obj = $null
                try { $obj = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $obj = $null }
                if ($null -ne $obj) { Add-OrchUsageRunLine $rec $obj $runHour }
            }
        }
        if ($sealedNow) {
            $rec.sealed = $true; $rec.sealedMeta = $meta
            $script:OrchUsageSealedRunPaths[$folder] = $true
            if ([bool]$meta.HasSummary) { $script:OrchUsageSealedSummaryPaths[$folder] = $true }
        }
        if ($chunk.More) { $catchingUp = $true }
    }

    # The orch store's own events.jsonl is append-only. Only unity.call lines carry a
    # finished duration; old lines without one stay untimed rather than guessed.
    $orchEventsPath = Join-Path $Root 'events.jsonl'
    if ([IO.File]::Exists($orchEventsPath)) {
        if (-not $cursor.files.ContainsKey($orchEventsPath)) {
            $cursor.files[$orchEventsPath] = New-OrchUsageFileRecord 'orch' ''
        }
        $rec = $cursor.files[$orchEventsPath]
        $rec.kind = 'orch'; $rec.project = ''
        if ($null -eq $rec.pending) { $rec.pending = @{} }
        $chunk = Read-OrchUsageAppend -Path $orchEventsPath -FileRec $rec -Budget $budget
        $bytesRead += [long]$chunk.Bytes
        if ($chunk.Reset) { $rec.pending = @{}; Remove-OrchUsageCliFile $cliRecords $orchEventsPath }
        foreach ($text in $chunk.Lines) {
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            if ($text.IndexOf('"unity.call"', [StringComparison]::Ordinal) -lt 0) { continue }
            $cliObj = $null
            try { $cliObj = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $cliObj = $null }
            if ($null -ne $cliObj) { Update-OrchUsageOrchCli $rec $cliObj $cliRecords $orchEventsPath }
        }
        if ($chunk.More) { $catchingUp = $true }
    }
    if ([long]$budget.Remaining -le 0) { $catchingUp = $true }
    $cliRecords = Remove-OrchUsageCliOld $cliRecords $nowUtc
    Write-OrchUsageCliRecords $Root $cliRecords
    $cliSplit = Get-OrchUsageCliSplit -Cursor $cursor -NowUtc $nowUtc -Root $Root
    $cliRunning = @($cliSplit.running)
    $cliEnded = @($cliSplit.ended)
    $clock.Stop()
    $secsRead = [math]::Round($clock.Elapsed.TotalSeconds, 3)
    $mbRead = [math]::Round(([double]$bytesRead / (1024.0 * 1024.0)), 3)
    if ($globalMode) {
        $cursor.seen = @($globalSeen)
    } else {
        # Keep the global seed current even in a test-only per-file run.
        $allSeen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
        foreach ($h in @($cursor.seen)) { $null = $allSeen.Add([string]$h) }
        foreach ($path in @($cursor.files.Keys)) { foreach ($h in @($cursor.files[$path].ids)) { $null = $allSeen.Add([string]$h) } }
        $cursor.seen = @($allSeen)
    }

    $totals = Build-OrchUsageTotals -Root $Root -Cursor $cursor -CatchingUp $catchingUp -BytesRead $bytesRead `
        -SlowParsed $slowParsed -SecsRead $secsRead -MbRead $mbRead
    $totals.budgetBytes = $budgetBytes
    $totals['cli'] = $cliRecords.ToArray()
    $totals['cliRunning'] = $cliRunning
    $totals['cliEnded'] = $cliEnded
    try { $totals['codexUsage'] = Update-OrchCodexUsage -Root $Root } catch { $totals['codexUsage'] = Get-OrchCodexUsage -Root $Root }
    try { Save-OrchUsageRunMetaCache -Root $Root } catch { }
    Write-OrchUsageJson -Path (Join-Path $usageDir 'cursor.json') -Value $cursor
    if (Test-Path function:Set-OrchUsageCursorMemory) { Set-OrchUsageCursorMemory -Root $Root -Cursor $cursor }
    Write-OrchUsageJson -Path (Join-Path $usageDir 'totals.json') -Value $totals
    return $totals
}

function Read-OrchUsageTotals {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'totals.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop) }
    catch { return $null }
}

function Read-OrchUsageNames {
    param([string] $Root)
    $map = @{}
    $path = Get-OrchUsageNamesPath $Root
    if (-not [IO.File]::Exists($path)) { return $map }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -ne $obj) {
            foreach ($p in @($obj.PSObject.Properties)) { $map[$p.Name] = [string]$p.Value }
        }
    } catch { }
    return $map
}
