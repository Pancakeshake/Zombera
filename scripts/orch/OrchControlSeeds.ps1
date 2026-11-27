# OrchControlSeeds.ps1 - zero-token telemetry collector for 2D/3D world seeds,
# stage creation times, offline benchmarks, and the modular building library.
# Windows PowerShell 5.1 only. Read-only except seed-history ledger appends.

function Get-OrchControlRepoRoot {
    param([string] $ProjectRoot = '')
    if (-not [string]::IsNullOrWhiteSpace($ProjectRoot)) {
        return [IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\')
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_CONTROL_PROJECT_ROOT)) {
        return [IO.Path]::GetFullPath($env:ORCH_CONTROL_PROJECT_ROOT).TrimEnd('\')
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_REPO_ROOT)) {
        return [IO.Path]::GetFullPath($env:ORCH_REPO_ROOT).TrimEnd('\')
    }
    return 'A:\Zombera'
}

function ConvertTo-OrchControlDouble {
    param($Value, [double] $Default = 0.0)
    if ($null -eq $Value) { return $Default }
    $parsed = 0.0
    if ([double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$parsed)) { return $parsed }
    return $Default
}

function Read-OrchControlJsonFile {
    param([string] $Path, [int] $MaxBytes = 524288)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $null }
    try {
        $info = New-Object IO.FileInfo($Path)
        if ($info.Length -le 0 -or $info.Length -gt $MaxBytes) { return $null }
        $raw = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
        return (ConvertFrom-Json -InputObject $raw -ErrorAction Stop)
    } catch { return $null }
}

function Resolve-OrchControlWbParRoot {
    param([string] $ProjectRoot, [string] $WbParRoot = '')
    if (-not [string]::IsNullOrWhiteSpace($WbParRoot)) {
        return $(if ([IO.Directory]::Exists($WbParRoot)) { [IO.Path]::GetFullPath($WbParRoot).TrimEnd('\') } else { '' })
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_WB_PAR_ROOT) -and [IO.Directory]::Exists($env:ORCH_WB_PAR_ROOT)) {
        return [IO.Path]::GetFullPath($env:ORCH_WB_PAR_ROOT).TrimEnd('\')
    }
    $normProj = [IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\')
    if ($normProj -ieq 'A:\Zombera' -and [IO.Directory]::Exists('A:\ZomberaTemp\wb-par')) {
        return 'A:\ZomberaTemp\wb-par'
    }
    return ''
}

function Get-OrchControlWorldPipeline {
    param([string] $ProjectRoot)
    $path = Join-Path $ProjectRoot 'artifacts\world-pipeline\progress.txt'
    $empty = [ordered]@{
        available = $false; source = 'artifacts/world-pipeline/progress.txt'
        startedUtc = ''; endedUtc = ''; totalMs = [long]0; stageCount = 0
        warningCount = 0; status = 'no-run'; lastStage = ''; stages = @()
    }
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]$empty }
    try {
        $lines = [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)
    } catch { return [pscustomobject]$empty }

    $runStartIdx = 0
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        if ($lines[$i] -match '^---\s*run started\s+') { $runStartIdx = $i; break }
    }

    $stageOrder = New-Object System.Collections.ArrayList
    $stageMap = @{}
    $runStartUtc = ''; $runStartDt = [DateTimeOffset]::MinValue
    $runEndUtc = ''; $runEndDt = [DateTimeOffset]::MinValue
    $totalWarnings = 0

    for ($i = $runStartIdx; $i -lt $lines.Count; $i++) {
        $line = [string]$lines[$i]
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $hdr = [regex]::Match($line, '^---\s*run started\s+(\S+)\s*---')
        if ($hdr.Success) {
            $dt = [DateTimeOffset]::MinValue
            if ([DateTimeOffset]::TryParse($hdr.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind, [ref]$dt)) {
                $runStartDt = $dt.ToUniversalTime(); $runStartUtc = $runStartDt.ToString('o')
            }
            continue
        }
        $m = [regex]::Match($line, '^(\S+)\s+stage=([A-Za-z0-9_]+)\s+progress=([0-9.]+)\s*(.*)$')
        if (-not $m.Success) { continue }
        $dt = [DateTimeOffset]::MinValue
        if (-not [DateTimeOffset]::TryParse($m.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind, [ref]$dt)) { continue }
        $dt = $dt.ToUniversalTime()
        if ($runStartDt -eq [DateTimeOffset]::MinValue) { $runStartDt = $dt; $runStartUtc = $dt.ToString('o') }
        $runEndDt = $dt; $runEndUtc = $dt.ToString('o')
        $stage = $m.Groups[2].Value
        $prog = ConvertTo-OrchControlDouble $m.Groups[3].Value 0.0
        $msg = $m.Groups[4].Value.Trim()
        if ($msg.Length -gt 140) { $msg = $msg.Substring(0, 140) + '...' }
        $isWarn = ($msg -match '(?i)issue\(s\)|mismatch|timeout|fail|error|warn')
        if ($isWarn) { $totalWarnings++ }
        if (-not $stageMap.ContainsKey($stage)) {
            $rec = [ordered]@{
                name = $stage; firstDt = $dt; lastDt = $dt; ms = [long]0
                progress = $prog; message = $msg; warnings = $(if ($isWarn) { 1 } else { 0 })
            }
            $stageMap[$stage] = $rec
            [void]$stageOrder.Add($stage)
        } else {
            $rec = $stageMap[$stage]
            $rec.lastDt = $dt; $rec.progress = $prog; $rec.message = $msg
            if ($isWarn) { $rec.warnings = [int]$rec.warnings + 1 }
        }
    }

    $stages = @()
    $prevEnd = $runStartDt
    foreach ($name in $stageOrder) {
        $rec = $stageMap[$name]
        $durMs = [long][Math]::Max(0, [Math]::Round(($rec.lastDt - $rec.firstDt).TotalMilliseconds))
        if ($durMs -eq 0 -and $prevEnd -ne [DateTimeOffset]::MinValue) {
            $durMs = [long][Math]::Max(0, [Math]::Round(($rec.lastDt - $prevEnd).TotalMilliseconds))
        }
        $prevEnd = $rec.lastDt
        $stages += [pscustomobject][ordered]@{
            name = $name; ms = $durMs; progress = [math]::Round([double]$rec.progress, 2)
            warnings = [int]$rec.warnings; message = [string]$rec.message
        }
    }
    $totalMs = [long]0
    if ($runStartDt -ne [DateTimeOffset]::MinValue -and $runEndDt -ge $runStartDt) {
        $totalMs = [long][Math]::Round(($runEndDt - $runStartDt).TotalMilliseconds)
    }
    $lastStage = if ($stages.Count -gt 0) { [string]$stages[$stages.Count - 1].name } else { '' }
    $lastProg = if ($stages.Count -gt 0) { [double]$stages[$stages.Count - 1].progress } else { 0.0 }
    $status = if ($stages.Count -eq 0) { 'no-run' } elseif ($lastStage -eq 'ValidateAndPublish' -and $lastProg -ge 0.99) { 'complete' } elseif ($lastProg -lt 0.99) { 'incomplete' } else { 'partial' }

    return [pscustomobject][ordered]@{
        available = ($stages.Count -gt 0); source = 'artifacts/world-pipeline/progress.txt'
        startedUtc = $runStartUtc; endedUtc = $runEndUtc; totalMs = $totalMs
        stageCount = $stages.Count; warningCount = $totalWarnings
        status = $status; lastStage = $lastStage; stages = @($stages)
    }
}

function ConvertFrom-OrchControlTimings {
    param(
        [string] $Id, [string] $Label, [string] $SourceGroup, [string] $RunName,
        [bool] $IsSmall, [string] $TimingsPath, [bool] $HasMap, [string] $MapId,
        $CityStats = $null, [bool] $Has3d = $false, [string] $Viewer3dUrl = '', [string] $ViewerSplitUrl = ''
    )
    $t = Read-OrchControlJsonFile $TimingsPath 1048576
    if ($null -eq $t) { return $null }
    $steps = @()
    foreach ($st in @($t.steps)) {
        if ($null -eq $st -or [bool]$st.nested) { continue }
        $steps += [pscustomobject][ordered]@{
            name = [string]$st.name
            ms = [long](ConvertTo-OrchControlDouble $st.ms 0)
            allocMb = [math]::Round((ConvertTo-OrchControlDouble $st.allocBytes 0) / 1048576.0, 2)
        }
    }
    $valText = [string]$t.validate
    if ($valText.Length -gt 160) { $valText = $valText.Substring(0, 160) + '...' }
    $gridW = if ($null -ne $t.grid) { [int]$t.grid.width } else { 0 }
    $gridH = if ($null -ne $t.grid) { [int]$t.grid.height } else { 0 }
    $cellM = if ($null -ne $t.grid) { ConvertTo-OrchControlDouble $t.grid.cellSizeMeters 0 } else { 0 }
    $hwCount = if ($null -ne $t.highways) { [int]$t.highways.count } else { 0 }
    $hwKm = if ($null -ne $t.highways) { [math]::Round((ConvertTo-OrchControlDouble $t.highways.lengthMeters 0) / 1000.0, 2) } else { 0 }
    $tunnels = if ($null -ne $t.roads) { [int]$t.roads.tunnels } else { 0 }
    $crossings = if ($null -ne $t.roads) { [int]$t.roads.crossings } else { 0 }
    $updatedUtc = [IO.File]::GetLastWriteTimeUtc($TimingsPath).ToString('o')
    return [pscustomobject][ordered]@{
        id = $Id; label = $Label; seed = [int]$t.seed; sourceGroup = $SourceGroup; runName = $RunName
        updatedUtc = $updatedUtc; scale = $(if ($IsSmall) { 'small' } else { 'full' })
        totalMs = [long](ConvertTo-OrchControlDouble $t.totalMs 0)
        grid = ($gridW.ToString() + 'x' + $gridH.ToString() + ' @ ' + $cellM.ToString([Globalization.CultureInfo]::InvariantCulture) + 'm')
        rivers = [int]$t.rivers; lakes = [int]$t.lakes; pads = [int]$t.pads
        cities = [int]$t.citySites; landmarks = [int]$t.landmarkSites; biomes = [int]$t.biomeCount
        highways = $hwCount; highwayKm = $hwKm; tunnels = $tunnels; crossings = $crossings
        validateClean = [bool]$t.validateClean; validate = $valText
        hasMapImage = $HasMap; mapId = $MapId
        has3dViewer = $Has3d; viewer3dUrl = $Viewer3dUrl; viewerSplitUrl = $ViewerSplitUrl
        cityLayout = $CityStats; steps = @($steps)
    }
}

function Get-OrchControlWbParSummary {
    param([string] $WbParRoot)
    $empty = [pscustomobject][ordered]@{
        available = $false; baselineRun = ''; viewerSourceRun = ''; viewerUpdatedUtc = ''
        viewerSeedCount = 0; seeds = @()
    }
    if ([string]::IsNullOrWhiteSpace($WbParRoot) -or -not [IO.Directory]::Exists($WbParRoot)) { return $empty }

    $blFile = Join-Path $WbParRoot 'current-baseline.txt'
    $blRef = ''
    if ([IO.File]::Exists($blFile)) {
        $lines = @([IO.File]::ReadAllLines($blFile, [Text.Encoding]::UTF8))
        if ($lines.Count -gt 0) { $blRef = [string]$lines[0].Trim() }
    }
    $blShort = if ($blRef) { ($blRef -replace '\\', '/').Split('/') | Select-Object -Last 1 } else { '' }

    $viewerDir = Join-Path $WbParRoot 'viewer-current'
    $vSrc = ''; $vUpdated = ''; $vSeeds = @{}
    if ([IO.Directory]::Exists($viewerDir)) {
        $srcPath = Join-Path $viewerDir 'SOURCE.txt'
        if ([IO.File]::Exists($srcPath)) {
            $sl = @([IO.File]::ReadAllLines($srcPath, [Text.Encoding]::UTF8))
            if ($sl.Count -gt 0) { $vSrc = ($sl[0].Trim() -replace '\\', '/').Split('/') | Select-Object -Last 1 }
        }
        $latestDt = [DateTime]::MinValue
        foreach ($sd in @(Get-ChildItem -LiteralPath $viewerDir -Directory -Filter 'seed-*' -ErrorAction SilentlyContinue)) {
            $sj = Join-Path $sd.FullName 'scene\scene.json'
            $vh = Join-Path $sd.FullName 'viewer\index.html'
            if ([IO.File]::Exists($sj) -and [IO.File]::Exists($vh)) {
                $m = [regex]::Match($sd.Name, '^seed-(\d+)$')
                if ($m.Success) {
                    $num = [int]$m.Groups[1].Value
                    $vSeeds[$num] = $sd.Name
                    $dt = [IO.File]::GetLastWriteTimeUtc($sj)
                    if ($dt -gt $latestDt) { $latestDt = $dt }
                }
            }
        }
        if ($latestDt -gt [DateTime]::MinValue) { $vUpdated = $latestDt.ToString('o') }
    }

    $seeds = @()
    if ($blRef) {
        $runDir = Join-Path $WbParRoot ($blRef -replace '/', '\')
        $mapsDir = Join-Path $runDir 'maps'
        $chainDir = Join-Path $mapsDir 'chain'
        if ([IO.Directory]::Exists($chainDir)) {
            $dirs = @(Get-ChildItem -LiteralPath $chainDir -Directory -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -match '^seed-(\d+)$' } | Sort-Object Name)
            foreach ($d in $dirs) {
                $m = [regex]::Match($d.Name, '^seed-(\d+)$')
                $num = [int]$m.Groups[1].Value
                $tp = Join-Path $d.FullName 'timings.json'
                if (-not [IO.File]::Exists($tp)) { continue }
                $hasMap = [IO.File]::Exists((Join-Path $mapsDir ("world-seed-$num-regional-terrain.png"))) -or [IO.File]::Exists((Join-Path $chainDir ("world-seed-$num.png")))
                $has3d = $vSeeds.ContainsKey($num)
                $v3 = if ($has3d) { "/world-viewer/current/$($vSeeds[$num])/viewer/index.html?scene=scene" } else { '' }
                $vs = if ($has3d) { "/world-viewer/current/$($vSeeds[$num])/index.html" } else { '' }
                $rec = ConvertFrom-OrchControlTimings -Id ("baseline-" + $d.Name) -Label ("Seed " + $num) `
                    -SourceGroup 'baseline' -RunName $blShort -IsSmall $false -TimingsPath $tp `
                    -HasMap $hasMap -MapId '' -Has3d $has3d -Viewer3dUrl $v3 -ViewerSplitUrl $vs
                if ($null -ne $rec) { $seeds += $rec }
            }
        }
    }

    return [pscustomobject][ordered]@{
        available = ($vSeeds.Count -gt 0 -or $seeds.Count -gt 0)
        baselineRun = $blShort; viewerSourceRun = $vSrc; viewerUpdatedUtc = $vUpdated
        viewerSeedCount = $vSeeds.Count; seeds = @($seeds | Sort-Object seed)
    }
}

function Get-OrchControlChainSeeds {
    param([string] $ProjectRoot)
    $chainDir = Join-Path $ProjectRoot 'artifacts\offline-world\chain'
    $imgDir = Join-Path $chainDir 'img'
    $cityDir = Join-Path $ProjectRoot 'artifacts\offline-world\city-layout'
    if (-not [IO.Directory]::Exists($chainDir)) { return @() }

    $seeds = @()
    $dirs = @(Get-ChildItem -LiteralPath $chainDir -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^(seed|small)-(\d+)$' } | Sort-Object Name)
    foreach ($d in $dirs) {
        $tp = Join-Path $d.FullName 'timings.json'
        if (-not [IO.File]::Exists($tp)) { continue }
        $isSmall = $d.Name.StartsWith('small-', [StringComparison]::OrdinalIgnoreCase)
        $mapFile = Join-Path $imgDir ('chain-' + $d.Name + '.png')
        $hasMap = (-not $isSmall) -and [IO.File]::Exists($mapFile)
        $cityStats = $null
        if (-not $isSmall) {
            $cm = Read-OrchControlJsonFile (Join-Path $cityDir (Join-Path $d.Name 'layout-manifest.json')) 262144
            if ($null -ne $cm -and $null -ne $cm.counts) {
                $cityStats = [ordered]@{
                    tier = [string]$cm.tier; roadsSeed = [string]$cm.roadsSeed
                    areas = [int]$cm.counts.areas; lots = [int]$cm.counts.lots
                    streets = [int]$cm.counts.streets; curvedLots = [int]$cm.counts.curvedLots
                }
            }
        }
        $rec = ConvertFrom-OrchControlTimings -Id $d.Name -Label $d.Name -SourceGroup 'repo-chain' -RunName 'repo-archive' `
            -IsSmall $isSmall -TimingsPath $tp -HasMap $hasMap -MapId $(if ($hasMap) { $d.Name } else { '' }) -CityStats $cityStats
        if ($null -ne $rec) { $seeds += $rec }
    }
    return @($seeds | Sort-Object @{ Expression = { $_.scale } }, @{ Expression = { [int]$_.seed } })
}

function Get-OrchControlBenchmarks {
    param([string] $ProjectRoot)
    $dir = Join-Path $ProjectRoot 'artifacts\offline-world\bench'
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    $rows = @()
    $files = @(Get-ChildItem -LiteralPath $dir -Filter '*-report.csv' -File -ErrorAction SilentlyContinue | Sort-Object Name)
    foreach ($f in $files) {
        try {
            $csv = @(Import-Csv -LiteralPath $f.FullName -ErrorAction Stop)
            foreach ($r in $csv) {
                $suite = $f.BaseName -replace '^(debug|opt)-Zombera\.OfflineWorld\.Bench\.', '' -replace '-report$', ''
                $rows += [pscustomobject][ordered]@{
                    suite = $suite; method = [string]$r.Method
                    mean = [string]$r.Mean; stdDev = [string]$r.StdDev
                    allocated = [string]$r.Allocated
                    updatedUtc = $f.LastWriteTimeUtc.ToString('o')
                }
            }
        } catch { }
    }
    return @($rows | Select-Object -First 40)
}

function Get-OrchControlBuildingLibrary {
    param([string] $ProjectRoot)
    $path = Join-Path $ProjectRoot 'artifacts\offline-world\building-library\catalog.json'
    $cat = Read-OrchControlJsonFile $path 524288
    if ($null -eq $cat -or $null -eq $cat.models) {
        return [pscustomobject][ordered]@{ available = $false; count = 0; cleanCount = 0; items = @() }
    }
    $items = @()
    $cleanCount = 0
    foreach ($prop in @($cat.models.PSObject.Properties | Sort-Object Name)) {
        $id = [string]$prop.Name
        if ($id -cnotmatch '^[a-z0-9][a-z0-9-]{0,63}$') { continue }
        $m = $prop.Value
        $ov = if ($null -ne $m.checks) { [int]$m.checks.check_overlaps } else { 0 }
        $sh = if ($null -ne $m.checks) { [int]$m.checks.check_layout_shell } else { 0 }
        $rf = if ($null -ne $m.checks) { [int]$m.checks.check_layout_roofs } else { 0 }
        $pr = if ($null -ne $m.checks) { [int]$m.checks.check_part_reuse } else { 0 }
        $isClean = ($ov -eq 0 -and $sh -eq 0 -and $rf -eq 0)
        if ($isClean) { $cleanCount++ }
        $items += [pscustomobject][ordered]@{
            id = $id; name = [string]$m.name; clean = $isClean
            overlaps = $ov; shell = $sh; roofs = $rf; partReuse = $pr
            hasObj = (-not [string]::IsNullOrWhiteSpace([string]$m.obj))
        }
    }
    return [pscustomobject][ordered]@{
        available = ($items.Count -gt 0); count = $items.Count
        cleanCount = $cleanCount; items = @($items)
    }
}

function Get-OrchControlSeedHistoryPath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'control') 'seed-history.jsonl')
}

function Read-OrchControlSeedHistory {
    param([string] $Root, [int] $Limit = 40)
    $path = Get-OrchControlSeedHistoryPath $Root
    if (-not [IO.File]::Exists($path)) { return @() }
    $rows = @()
    try {
        $lines = @([IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8))
        $start = [Math]::Max(0, $lines.Count - $Limit)
        for ($i = $lines.Count - 1; $i -ge $start; $i--) {
            if ([string]::IsNullOrWhiteSpace($lines[$i])) { continue }
            try { $rows += (ConvertFrom-Json -InputObject $lines[$i] -ErrorAction Stop) } catch { }
        }
    } catch { return @() }
    return @($rows)
}

function Add-OrchControlSeedHistory {
    param([string] $Root, [string] $Mode, [int] $Seed, [string] $Preset,
        [long] $TotalMs, [string] $Verdict, [string] $Note = '', [string] $ArtifactPath = '')
    $path = Get-OrchControlSeedHistoryPath $Root
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $entry = [ordered]@{
        utc = [DateTime]::UtcNow.ToString('o'); mode = $Mode; seed = $Seed
        preset = $Preset; totalMs = $TotalMs; verdict = $Verdict
        note = $Note; artifactPath = $ArtifactPath
    }
    $line = (ConvertTo-Json -InputObject $entry -Compress -Depth 6) + "`n"
    [IO.File]::AppendAllText($path, $line, (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]$entry
}

function Get-OrchControlWorldData {
    param([string] $Root, [string] $ProjectRoot = '', [string] $WbParRoot = '')
    $repo = Get-OrchControlRepoRoot $ProjectRoot
    $wbDir = Resolve-OrchControlWbParRoot -ProjectRoot $repo -WbParRoot $WbParRoot
    $wb = Get-OrchControlWbParSummary -WbParRoot $wbDir
    $wbSeeds = @($wb.seeds | Where-Object { $null -ne $_ })
    $chainSeeds = @(Get-OrchControlChainSeeds -ProjectRoot $repo | Where-Object { $null -ne $_ })
    $allSeeds = @($wbSeeds) + @($chainSeeds)
    $metricPool = if ($wbSeeds.Count -gt 0) { @($wbSeeds) } else { @($chainSeeds | Where-Object { $_.scale -eq 'full' }) }
    $metricPool = @($metricPool | Where-Object { $null -ne $_ })
    $fastestMs = [long]0; $slowestMs = [long]0
    foreach ($msItem in $metricPool) {
        $v = [long]$msItem.totalMs
        if ($fastestMs -eq 0 -or $v -lt $fastestMs) { $fastestMs = $v }
        if ($v -gt $slowestMs) { $slowestMs = $v }
    }
    return [ordered]@{
        defaultSeed = 1
        baselineRun = [string]$wb.baselineRun
        viewerCurrent = [ordered]@{
            available = ($wb.viewerSeedCount -gt 0)
            sourceRun = [string]$wb.viewerSourceRun
            updatedUtc = [string]$wb.viewerUpdatedUtc
            seedCount = [int]$wb.viewerSeedCount
        }
        pipeline3d = (Get-OrchControlWorldPipeline -ProjectRoot $repo)
        seeds = @($allSeeds)
        fullSeedCount = $metricPool.Count
        fastestFullMs = $fastestMs
        slowestFullMs = $slowestMs
        benchmarks = @(Get-OrchControlBenchmarks -ProjectRoot $repo)
        buildings = (Get-OrchControlBuildingLibrary -ProjectRoot $repo)
        history = @(Read-OrchControlSeedHistory -Root $Root -Limit 40)
    }
}
