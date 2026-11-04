# OrchUsageRead.ps1 - incremental, read-only usage aggregation for cron-free dashboards.
# Windows PowerShell 5.1 only. Nothing here calls an AI service or rewrites a source file.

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
    try {
        $prefix = [IO.Path]::GetFullPath('A:\ZomberaTemp\orch-lab\test-state').TrimEnd('\')
        $full = [IO.Path]::GetFullPath($Root).TrimEnd('\')
        return ($full.Equals($prefix, [StringComparison]::OrdinalIgnoreCase) -or
            $full.StartsWith($prefix + '\', [StringComparison]::OrdinalIgnoreCase))
    } catch { return $false }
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
    $list = @()
    $projects = 'C:\Users\codyc\.claude\projects'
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
    $list = @()
    $main = 'A:\Zombera\artifacts\agent-bridge'
    if ([IO.Directory]::Exists($main)) { $list += $main }
    $worktrees = 'A:\Zombera\.claude\worktrees'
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
    return @($list | Select-Object -Unique)
}

function Get-OrchUsageEditorJobPath {
    param([string] $Root)
    $override = Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_EDITOR_JOB'
    if ($null -ne $override) { return [IO.Path]::GetFullPath($override) }
    return 'A:\Zombera\artifacts\jobs\last-job.txt'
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

# A run folder is timestamp-pid under a bridge root. A batch-* folder may hold a
# handful of runs; we look one level inside it, never deeper.
function Get-OrchUsageRunFolders {
    param([string] $Root)
    $runs = @()
    foreach ($bridgeRoot in @(Get-OrchUsageBridgeRoots $Root)) {
        if (-not [IO.Directory]::Exists($bridgeRoot)) { continue }
        if ([IO.Path]::GetFileName($bridgeRoot.TrimEnd('\')) -match '^\d{8}-\d{6}-\d+$') { $runs += $bridgeRoot; continue }
        try {
            foreach ($d in @(Get-ChildItem -LiteralPath $bridgeRoot -Directory -ErrorAction SilentlyContinue)) {
                if ($d.Name -match '^\d{8}-\d{6}-\d+$') { $runs += [IO.Path]::GetFullPath($d.FullName); continue }
                if ($d.Name.StartsWith('batch-', [StringComparison]::OrdinalIgnoreCase)) {
                    foreach ($c in @(Get-ChildItem -LiteralPath $d.FullName -Directory -ErrorAction SilentlyContinue)) {
                        if ($c.Name -match '^\d{8}-\d{6}-\d+$') { $runs += [IO.Path]::GetFullPath($c.FullName) }
                    }
                }
            }
        } catch { }
    }
    return @($runs | Select-Object -Unique)
}

function Read-OrchUsageFirstLine {
    param([string] $Path, [int] $Max)
    if (-not [IO.File]::Exists($Path)) { return '' }
    $reader = $null
    try {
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
    $brief = Read-OrchUsageFirstLine (Join-Path $Folder 'task.txt') 120
    $lab = $Folder.StartsWith('A:\ZomberaTemp\', [StringComparison]::OrdinalIgnoreCase)
    $status = 'no-report'
    if ($hasSummary) { if ($exitCode -eq 0) { $status = 'pass' } else { $status = 'fail' } }
    return [pscustomobject]@{
        Folder = $Folder; Name = $name; Pid = $procId; Start = $start
        HasSummary = $hasSummary; Elapsed = $elapsed; Exit = $exitCode
        Status = $status; Brief = $brief; Lab = $lab
    }
}

function New-OrchUsageAgg {
    param([string] $Id, [string] $Project)
    return @{
        id = $Id; project = $Project; cwd = ''; branch = ''
        first = ''; last = ''; messages = [long]0
        input = [long]0; cacheWrite = [long]0; cacheRead = [long]0
        output = [long]0; thinking = [long]0; days = @{}
    }
}

function New-OrchUsageRunAgg {
    return @{
        input = [long]0; output = [long]0; cacheRead = [long]0; cacheWrite = [long]0
        total = [long]0; steps = [long]0
    }
}

function New-OrchUsageFileRecord {
    param([string] $Kind, [string] $Project)
    return @{
        kind = $Kind; project = $Project; size = [long]0; offset = [long]0
        ids = @(); agg = (New-OrchUsageAgg ([IO.Path]::GetFileNameWithoutExtension($Project)) $Project)
        run = (New-OrchUsageRunAgg)
    }
}

function Read-OrchUsageCursor {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'cursor.json'
    $cursor = @{ version = 2; seen = @(); files = @{} }
    if (-not [IO.File]::Exists($path)) { return $cursor }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $obj -or $null -eq $obj.files) { return $cursor }
        # Version 1 stored raw ids per file; version 2 stores one global hash set.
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
            }
            if ($null -ne $src.run) {
                foreach ($n in @('input', 'output', 'cacheRead', 'cacheWrite', 'total', 'steps')) {
                    $rec.run[$n] = Get-OrchUsageLong $src.run.$n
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

function Write-OrchUsageJson {
    param([string] $Path, $Value)
    $json = ConvertTo-Json -InputObject $Value -Depth 12
    Write-OrchTextAtomic -Path $Path -Text ($json + "`n")
}

function Update-OrchUsage {
    param([string] $Root)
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
    $globalSeen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($h in @($cursor.seen)) { if (-not [string]::IsNullOrWhiteSpace([string]$h)) { $null = $globalSeen.Add([string]$h) } }
    $budget = @{ Remaining = $budgetBytes }
    $catchingUp = $false
    $bytesRead = [long]0
    $slowParsed = [long]0
    $clock = [Diagnostics.Stopwatch]::StartNew()

    foreach ($file in @(Get-OrchUsageClaudeFiles $Root)) {
        $path = [string]$file.Path
        if (-not $cursor.files.ContainsKey($path)) {
            $cursor.files[$path] = New-OrchUsageFileRecord 'transcript' ([string]$file.Project)
            $cursor.files[$path].agg.id = [IO.Path]::GetFileNameWithoutExtension($path)
        }
        $rec = $cursor.files[$path]
        $rec.kind = 'transcript'; $rec.project = [string]$file.Project
        if ([string]::IsNullOrWhiteSpace([string]$rec.agg.id)) { $rec.agg.id = [IO.Path]::GetFileNameWithoutExtension($path) }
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
            $rec.ids = @(); $fileSeen.Clear()
            $rec.agg = New-OrchUsageAgg ([IO.Path]::GetFileNameWithoutExtension($path)) ([string]$file.Project)
        }
        foreach ($text in $chunk.Lines) {
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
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
        $chunk = Read-OrchUsageAppend -Path $eventsPath -FileRec $rec -Budget $budget
        $bytesRead += [long]$chunk.Bytes
        if ($chunk.Reset) { $rec.run = New-OrchUsageRunAgg; $rec.ids = @() }
        foreach ($text in $chunk.Lines) {
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            if ($text.IndexOf('"usage"', [StringComparison]::Ordinal) -lt 0) { continue }
            if (-not (Add-OrchUsageRunFast $rec $text $patterns)) {
                $slowParsed++
                $obj = $null
                try { $obj = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $obj = $null }
                if ($null -ne $obj) { Add-OrchUsageRunLine $rec $obj }
            }
        }
        if ($chunk.More) { $catchingUp = $true }
    }
    if ([long]$budget.Remaining -le 0) { $catchingUp = $true }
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
    Write-OrchUsageJson -Path (Join-Path $usageDir 'cursor.json') -Value $cursor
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

function Read-OrchUsagePrices {
    param([string] $Root)
    $path = Get-OrchUsagePricesPath $Root
    if (-not [IO.File]::Exists($path)) { return $null }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $obj -or $null -eq $obj.deepseek) { return $null }
        $in = [double]0; $cr = [double]0; $out = [double]0
        $null = [double]::TryParse([string]$obj.deepseek.input, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$in)
        $null = [double]::TryParse([string]$obj.deepseek.cacheRead, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$cr)
        $null = [double]::TryParse([string]$obj.deepseek.output, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$out)
        return [pscustomobject]@{ input = $in; cacheRead = $cr; output = $out }
    } catch { return $null }
}
