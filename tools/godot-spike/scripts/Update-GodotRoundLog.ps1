<#
.SYNOPSIS
  Generates/updates A:\Zombera\artifacts\godot-factory\ROUND_LOG.md with every Godot marathon round's
  metrics, Codex visual score, improvements summary, and embedded/linked screenshots + red-pen overlays.
  Windows PowerShell 5.1 compatible.
#>
param(
    [string]$FactoryRoot = 'A:\Zombera\artifacts\godot-factory',
    [string]$OutputPath = 'A:\Zombera\artifacts\godot-factory\ROUND_LOG.md'
)

$ErrorActionPreference = 'Stop'
$sb = New-Object System.Text.StringBuilder

function Add-Line([string]$s = '') { [void]$sb.AppendLine($s) }

function To-RelPath([string]$fullPath) {
    $rootNorm = ($FactoryRoot.TrimEnd('\', '/') + '\')
    if ($fullPath.StartsWith($rootNorm, [System.StringComparison]::OrdinalIgnoreCase)) {
        return ($fullPath.Substring($rootNorm.Length) -replace '\\', '/')
    }
    return ($fullPath -replace '\\', '/')
}

Add-Line '# Zombera Godot 4.7.2 Marathon — Visual Round Log & Improvements'
Add-Line ''
Add-Line ("_Auto-generated: {0} (local) | GPU: AMD Radeon RX 6800 XT (D3D12 Forward+) | Background Constant: `stremio-shell` active_" -f (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))
Add-Line ''

# 1. Summary Table from workflow-metrics.jsonl
$metricsPath = Join-Path $FactoryRoot 'workflow-metrics.jsonl'
if (Test-Path -LiteralPath $metricsPath) {
    Add-Line '## Workflow & Performance Ledger (`workflow-metrics.jsonl`)'
    Add-Line ''
    Add-Line '| Timestamp (UTC) | Tag | Lane | Build (ms) | Smoke (ms) | UI Sweep (ms) | QA Capture (ms) | Avg FPS | 1% Low | p95 Sim (ms) | Draw Calls | Codex | Warnings |'
    Add-Line '|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|'
    $lines = Get-Content -LiteralPath $metricsPath | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    foreach ($ln in $lines) {
        try {
            $m = $ln | ConvertFrom-Json
            $fmt = { param($v) if ($null -eq $v -or "$v" -eq '') { '-' } else { "$v" } }
            Add-Line ("| {0} | `{1}` | `{2}` | {3} | {4} | {5} | {6} | {7} | {8} | {9} | {10} | {11} | {12} |" -f `
                $m.tsUtc, $m.tag, $m.lane, (& $fmt $m.buildMs), (& $fmt $m.smokeMs), (& $fmt $m.uiSweepMs), `
                (& $fmt $m.qaCaptureMs), (& $fmt $m.avgFps), (& $fmt $m.onePctLowFps), (& $fmt $m.p95SimStepMs), `
                (& $fmt $m.drawCalls), (& $fmt $m.codexScore), (& $fmt $m.warnings))
        } catch {}
    }
    Add-Line ''
}

# 2. Collect all visual rounds across integrated/, claude/, and agy/
$roundDirs = New-Object System.Collections.ArrayList
$searchRoots = @(
    @{ Label = 'Integrated Gate'; Path = (Join-Path $FactoryRoot 'integrated') },
    @{ Label = 'Track A (Claude World/GFX)'; Path = (Join-Path $FactoryRoot 'claude') },
    @{ Label = 'Track B/C (Antigravity Actors/UI)'; Path = (Join-Path $FactoryRoot 'agy') }
)

foreach ($sr in $searchRoots) {
    if (-not (Test-Path -LiteralPath $sr.Path)) { continue }
    $subs = Get-ChildItem -LiteralPath $sr.Path -Directory | Where-Object {
        $_.Name -match '^(round-|gate-|g7-ui|exp004)|-proof$'
    }
    foreach ($d in $subs) {
        $pngs = @(Get-ChildItem -LiteralPath $d.FullName -Filter '*.png' -File -ErrorAction SilentlyContinue | Sort-Object Name)
        if ($pngs.Count -eq 0) { continue }
        $trackLabel = if ($d.Name -like '*-proof') { 'Track B/C (Tier-1 Playtest Proof)' } else { $sr.Label }
        [void]$roundDirs.Add([pscustomobject]@{
            Track = $trackLabel
            Name = $d.Name
            FullName = $d.FullName
            LastWrite = $d.LastWriteTime
            Pngs = $pngs
        })
    }
}

# 2b. Also index playtest-proof galleries under agy/cycles/*
$cyclesDir = Join-Path $FactoryRoot 'agy\cycles'
if (Test-Path -LiteralPath $cyclesDir) {
    foreach ($cyc in @(Get-ChildItem -LiteralPath $cyclesDir -Directory -ErrorAction SilentlyContinue)) {
        $proofDir = Join-Path $cyc.FullName 'playtest-proof'
        if (-not (Test-Path -LiteralPath $proofDir)) { continue }
        $pngs = @(Get-ChildItem -LiteralPath $proofDir -Filter '*.png' -File -ErrorAction SilentlyContinue | Sort-Object Name)
        if ($pngs.Count -eq 0) { continue }
        [void]$roundDirs.Add([pscustomobject]@{
            Track = 'Track B/C (Cycle Playtest Proof)'
            Name = "$($cyc.Name)/playtest-proof"
            FullName = $proofDir
            LastWrite = (Get-Item -LiteralPath $proofDir).LastWriteTime
            Pngs = $pngs
        })
    }
}

$sorted = @($roundDirs | Sort-Object LastWrite -Descending)

# 2c. Score & Performance Progression Table (Gate 3 Go/No-Go Bar)
$trendRows = New-Object System.Collections.ArrayList
foreach ($r in $sorted) {
    $telPath = Join-Path $r.FullName 'telemetry.json'
    $critPath = Join-Path $r.FullName 'critique.json'
    $hasTel = Test-Path -LiteralPath $telPath
    $hasCrit = Test-Path -LiteralPath $critPath
    if (-not $hasTel -and -not $hasCrit) { continue }

    $avgStr = '-'; $lowStr = '-'; $simStr = '-'; $vfxStr = '-'; $dcStr = '-'
    $scoreStr = '-'; $critStr = '-'
    $perfPass = $false; $visPass = $false

    if ($hasTel) {
        try {
            $t = Get-Content -LiteralPath $telPath -Raw | ConvertFrom-Json
            $avgVal = [double]$t.avgFps; $lowVal = [double]$t.onePctLowFps
            $avgStr = [math]::Round($avgVal, 1).ToString('0.0')
            $lowStr = [math]::Round($lowVal, 1).ToString('0.0')
            if ($null -ne $t.p95SimStepMs) { $simStr = [math]::Round([double]$t.p95SimStepMs, 2).ToString('0.00') + ' ms' }
            $vfxOk = $true
            if ($null -ne $t.vfxSpikeMs) {
                $vfxVal = [double]$t.vfxSpikeMs
                $vfxStr = [math]::Round($vfxVal, 2).ToString('0.00') + ' ms'
                $vfxOk = ($vfxVal -le 2.5)
            }
            if ($null -ne $t.drawCalls) { $dcStr = [string]([int]$t.drawCalls) }
            $perfPass = ($avgVal -ge 60.0 -and $lowVal -ge 45.0 -and $vfxOk)
        } catch {}
    }
    if ($hasCrit) {
        try {
            $c = Get-Content -LiteralPath $critPath -Raw | ConvertFrom-Json
            $defs = if ($null -ne $c.defects) { @($c.defects) } else { @() }
            $nCrit = @($defs | Where-Object { $_.severity -eq 'critical' }).Count
            $scVal = [double]$c.overallScore
            $scoreStr = "$scVal/100"
            $critStr = [string]$nCrit
            $visPass = ($scVal -ge 85.0 -and $nCrit -eq 0)
        } catch {}
    }

    $gateStatus = if ($hasTel -and $hasCrit) {
        if ($perfPass -and $visPass) { '**GATE PASS**' }
        elseif ($perfPass) { '**PERF PASS / VISUAL HOLD**' }
        else { 'HOLD' }
    } elseif ($hasTel) {
        if ($perfPass) { 'PERF PASS' } else { 'PERF HOLD' }
    } else {
        if ($visPass) { 'VISUAL PASS' } else { 'HOLD' }
    }

    [void]$trendRows.Add("| ``$($r.Name)`` | $($r.Track) | $avgStr | $lowStr | $simStr | $vfxStr | $dcStr | $scoreStr | $critStr | $gateStatus |")
}

if ($trendRows.Count -gt 0) {
    Add-Line '## Score & Performance Progression (Gate 3 Bar)'
    Add-Line ''
    Add-Line '_Go/No-Go Bar: Avg FPS >= 60 | 1% Low >= 45 | VFX Spike <= 2.5 ms | Codex Score >= 85 | Criticals == 0_'
    Add-Line ''
    Add-Line '| Round | Track | Avg FPS | 1% Low | p95 Sim | VFX Spike | Draw Calls | Codex Score | Criticals | Gate Bar |'
    Add-Line '|---|---|---:|---:|---:|---:|---:|---:|---:|---|'
    foreach ($tr in $trendRows) { Add-Line $tr }
    Add-Line ''
}

Add-Line '## Visual Rounds & Improvements (Newest First)'
Add-Line ''

foreach ($r in $sorted) {
    Add-Line ("---")
    Add-Line ("### {0} — `{1}` ({2})" -f $r.Track, $r.Name, $r.LastWrite.ToString('yyyy-MM-dd HH:mm'))
    Add-Line ''

    # Telemetry snippet if present
    $telPath = Join-Path $r.FullName 'telemetry.json'
    if (Test-Path -LiteralPath $telPath) {
        try {
            $t = Get-Content -LiteralPath $telPath -Raw | ConvertFrom-Json
            $vfx = if ($null -ne $t.vfxSpikeMs) { " | VFX Spike: **$([math]::Round($t.vfxSpikeMs, 2)) ms**" } else { '' }
            Add-Line ("- **Telemetry ({0} {1}):** Avg **$([math]::Round($t.avgFps, 1)) FPS** | 1% Low **$([math]::Round($t.onePctLowFps, 1)) FPS** | p95 Sim **$([math]::Round($t.p95SimStepMs, 2)) ms** | Draw Calls **$($t.drawCalls)** | VRAM **$([math]::Round($t.vramMb)) MB**{2}" -f $t.resolution, $t.driver, $vfx)
        } catch {}
    }

    # Codex Critique summary if present
    $critPath = Join-Path $r.FullName 'critique.json'
    if (Test-Path -LiteralPath $critPath) {
        try {
            $c = Get-Content -LiteralPath $critPath -Raw | ConvertFrom-Json
            $defs = @($c.defects)
            $nCrit = @($defs | Where-Object { $_.severity -eq 'critical' }).Count
            $nMaj  = @($defs | Where-Object { $_.severity -eq 'major' }).Count
            Add-Line ("- **Codex Critic:** Score **$($c.overallScore)/100** | Critical: **$nCrit** | Major: **$nMaj** — $($c.summary)")
            if ($defs.Count -gt 0) {
                $topDefs = $defs | Select-Object -First 4
                foreach ($d in $topDefs) {
                    Add-Line ('  - `#{0}` [{1} / `{2}`] **{3}** (`{4}`)' -f $d.id, $d.severity.ToUpper(), $d.lane, $d.title, $d.image)
                }
            }
        } catch {}
    }

    # Annotated Red-Pen overlays if present (use relative paths so IDE Markdown Preview renders inline!)
    $annDir = Join-Path $r.FullName 'annotated'
    $hasAnn = Test-Path -LiteralPath $annDir

    # 2-column side-by-side inline image gallery (shows Red-Pen annotated when available, else raw)
    Add-Line ''
    $shotItems = New-Object System.Collections.ArrayList
    foreach ($p in $r.Pngs) {
        $annFile = Join-Path $annDir $p.Name
        $useAnn = ($hasAnn -and (Test-Path -LiteralPath $annFile))
        $dispPath = if ($useAnn) { To-RelPath $annFile } else { To-RelPath $p.FullName }
        $rawRel = To-RelPath $p.FullName
        $badge = if ($useAnn) { "$($p.Name) (Red-Pen)" } else { $p.Name }
        [void]$shotItems.Add([pscustomobject]@{ Name = $p.Name; Badge = $badge; Disp = $dispPath; Raw = $rawRel; Ann = if ($useAnn) { To-RelPath $annFile } else { '' } })
    }

    for ($i = 0; $i -lt $shotItems.Count; $i += 2) {
        $a = $shotItems[$i]
        if ($i + 1 -lt $shotItems.Count) {
            $b = $shotItems[$i + 1]
            Add-Line ("| **$($a.Badge)** | **$($b.Badge)** |")
            Add-Line '|---|---|'
            Add-Line ("| ![$($a.Badge)]($($a.Disp)) | ![$($b.Badge)]($($b.Disp)) |")
            Add-Line ''
        } else {
            Add-Line ("| **$($a.Badge)** |")
            Add-Line '|---|'
            Add-Line ("| ![$($a.Badge)]($($a.Disp)) |")
            Add-Line ''
        }
    }
}

[IO.File]::WriteAllText($OutputPath, $sb.ToString(), (New-Object Text.UTF8Encoding($false)))
[ordered]@{ ok = $true; outputPath = $OutputPath; roundsIndexed = $sorted.Count } | ConvertTo-Json -Compress
