<#
.SYNOPSIS
  Automated Bottleneck Ranker & Cumulative Savings Ledger (EXP-017).
  Reads workflow-metrics.jsonl, workflow-experiments.json, and claude/dispatch-metrics.jsonl,
  ranks the top 3 Gate 3 wall-clock bottlenecks, tallies promoted experiment time savings,
  selects the #1 nextTarget optimization, and writes workflow-optimizer-status.json.
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$FactoryRoot = 'A:\Zombera\artifacts\godot-factory',
    [string]$OutPath = ''
)

$ErrorActionPreference = 'Stop'
$sw = [System.Diagnostics.Stopwatch]::StartNew()
if ([string]::IsNullOrWhiteSpace($OutPath)) { $OutPath = Join-Path $FactoryRoot 'workflow-optimizer-status.json' }
$metricsPath = Join-Path $FactoryRoot 'workflow-metrics.jsonl'
$expsPath = Join-Path $FactoryRoot 'workflow-experiments.json'
$dispatchPath = Join-Path $FactoryRoot 'claude\dispatch-metrics.jsonl'

function Read-JsonLines([string]$Path) {
    $rows = New-Object System.Collections.ArrayList
    if (-not (Test-Path -LiteralPath $Path)) { return @() }
    foreach ($line in [System.IO.File]::ReadLines($Path)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { [void]$rows.Add(($line | ConvertFrom-Json)) } catch {}
    }
    return @($rows.ToArray())
}

function Safe-Num([object]$Val) { if ($null -eq $Val) { return 0.0 }; return [double]$Val }

$metrics = @(Read-JsonLines $metricsPath)
$gateRows = @($metrics | Where-Object { $_.lane -eq 'integrated' -or ([string]$_.tag -like 'gate-3-*') })
$latestGate = if ($gateRows.Count -gt 0) { $gateRows[$gateRows.Count - 1] } else { $null }

$buildMs = 0; $smokeMs = 0; $qaCaptureMs = 0; $criticMs = 0; $gpuLockWaitMs = 0; $tier1ProbeMs = 0.0; $totalGateMs = 0
$latestTag = ''; $latestTs = ''; $latestSmokeMode = 'standalone-headless'
$top3 = @()
if ($null -ne $latestGate) {
    $latestTag = [string]$latestGate.tag
    $latestTs = [string]$latestGate.tsUtc
    if ($null -ne $latestGate.smokeMode) { $latestSmokeMode = [string]$latestGate.smokeMode }
    $buildMs = [int](Safe-Num $latestGate.buildMs)
    $smokeMs = [int](Safe-Num $latestGate.smokeMs)
    $qaCaptureMs = [int](Safe-Num $latestGate.qaCaptureMs)
    $criticMs = [int](Safe-Num $latestGate.criticMs)
    $gpuLockWaitMs = [int](Safe-Num $latestGate.gpuLockWaitMs)
    $tier1ProbeMs = [math]::Round((Safe-Num $latestGate.tier1ProbeMs), 2)
    $totalGateMs = $buildMs + $smokeMs + $qaCaptureMs + $criticMs + $gpuLockWaitMs + [int][math]::Round($tier1ProbeMs)

    $denom = if ($totalGateMs -gt 0) { [double]$totalGateMs } else { 1.0 }
    $phases = @(
        [pscustomobject]@{ phase = 'qaCaptureMs';   ms = $qaCaptureMs }
        [pscustomobject]@{ phase = 'smokeMs';       ms = $smokeMs }
        [pscustomobject]@{ phase = 'criticMs';      ms = $criticMs }
        [pscustomobject]@{ phase = 'buildMs';       ms = $buildMs }
        [pscustomobject]@{ phase = 'gpuLockWaitMs'; ms = $gpuLockWaitMs }
        [pscustomobject]@{ phase = 'tier1ProbeMs';  ms = [int][math]::Round($tier1ProbeMs) }
    )
    $top3 = @($phases | Where-Object { $_.ms -gt 0 } | Sort-Object ms -Descending | Select-Object -First 3 | ForEach-Object {
        [ordered]@{
            phase = $_.phase
            ms = $_.ms
            sec = [math]::Round($_.ms / 1000.0, 2)
            pctShare = [math]::Round(($_.ms * 100.0) / $denom, 1)
        }
    })
}

# Parse promoted experiments ledger & cumulative time savings
$promotedCount = 0; $allTimeSavedMs = 0.0; $gate3SavedMs = 0.0; $promotedIds = New-Object System.Collections.ArrayList
$savingsBreakdown = New-Object System.Collections.ArrayList
$promotedCriticMs = $null; $promotedSmokeMs = $null
if (Test-Path -LiteralPath $expsPath) {
    $expDoc = [System.IO.File]::ReadAllText($expsPath) | ConvertFrom-Json
    foreach ($e in @($expDoc.experiments)) {
        if ($e.decision -ne 'promoted') { continue }
        $promotedCount++
        [void]$promotedIds.Add([string]$e.id)
        $m = [string]$e.metric
        $base = Safe-Num $e.baselineValue; $meas = Safe-Num $e.measuredValue
        if ($m -like '*Ms' -and $base -gt $meas) {
            $saved = [math]::Round($base - $meas, 2)
            $allTimeSavedMs += $saved
            $isGate3 = ($m -in @('criticMs', 'gate3SmokeMs', 'smokeMs', 'qaCaptureMs', 'buildMs', 'readinessCheckMs', 'roundLogUpdateMs'))
            if ($isGate3) { $gate3SavedMs += $saved }
            if ($m -eq 'criticMs') { $promotedCriticMs = [int]$meas }
            if ($m -in @('gate3SmokeMs', 'smokeMs')) { $promotedSmokeMs = [int]$meas }
            [void]$savingsBreakdown.Add([ordered]@{ id = [string]$e.id; metric = $m; savedMs = $saved; gate3Phase = $isGate3 })
        }
    }
}

# Project next Gate 3 cycle applying promoted EXP-014/015 if latest Gate 3 row predates them
$projSmokeMs = if ($smokeMs -gt 0 -and $null -ne $promotedSmokeMs) { $promotedSmokeMs } else { $smokeMs }
$projCriticMs = if ($null -ne $promotedCriticMs -and $criticMs -gt $promotedCriticMs) { $promotedCriticMs } else { $criticMs }
$projTotalMs = $buildMs + $projSmokeMs + $qaCaptureMs + $projCriticMs + $gpuLockWaitMs + [int][math]::Round($tier1ProbeMs)
$projDenom = if ($projTotalMs -gt 0) { [double]$projTotalMs } else { 1.0 }
$projTop3 = @(
    [pscustomobject]@{ phase = 'qaCaptureMs'; ms = $qaCaptureMs }
    [pscustomobject]@{ phase = 'criticMs';    ms = $projCriticMs }
    [pscustomobject]@{ phase = 'buildMs';     ms = $buildMs }
    [pscustomobject]@{ phase = 'smokeMs';     ms = $projSmokeMs }
) | Where-Object { $_.ms -gt 0 } | Sort-Object ms -Descending | Select-Object -First 3 | ForEach-Object {
    [ordered]@{ phase = $_.phase; ms = $_.ms; sec = [math]::Round($_.ms / 1000.0, 2); pctShare = [math]::Round(($_.ms * 100.0) / $projDenom, 1) }
}

$topPhase = if ($projTop3.Count -gt 0) { [string]$projTop3[0].phase } elseif ($top3.Count -gt 0) { [string]$top3[0].phase } else { 'unknown' }
$topMs = if ($projTop3.Count -gt 0) { [int]$projTop3[0].ms } elseif ($top3.Count -gt 0) { [int]$top3[0].ms } else { 0 }
$topPct = if ($projTop3.Count -gt 0) { [double]$projTop3[0].pctShare } elseif ($top3.Count -gt 0) { [double]$top3[0].pctShare } else { 0.0 }
$recMap = @{
    qaCaptureMs   = 'Reduce 8-shot QA capture time (cold world/206-GLB load + 960 frames): reuse warm scene/shader cache or split fast 15-frame visual sweeps vs 120-frame perf signoff.'
    criticMs      = 'Optimize parallel Codex critic latency (dynamic worker partitioning or targeted changed-shot diff critic).'
    smokeMs       = 'Skip redundant pre-QA cold smoke boot during Gate 3 runs via inline QA log/telemetry verification.'
    buildMs       = 'Reduce dotnet build time via incremental build / assembly split for hot scripts.'
    gpuLockWaitMs = 'Reduce .gpu.lock contention by staggering Track A/B captures and shortening fast visual sweeps.'
}
$recAction = if ($recMap.ContainsKey($topPhase)) { $recMap[$topPhase] } else { 'Profile latest Gate 3 run to identify dominant wall-clock phase.' }

# Optional Lane A dispatch telemetry summary
$dispatches = @(Read-JsonLines $dispatchPath)
$dispatchStats = [ordered]@{ count = $dispatches.Count; avgDurationSec = $null; latestTaskId = $null; latestDurationSec = $null; latestExitCode = $null }
if ($dispatches.Count -gt 0) {
    $avgDur = ($dispatches | ForEach-Object { Safe-Num $_.durationSec } | Measure-Object -Average).Average
    $lastD = $dispatches[$dispatches.Count - 1]
    $dispatchStats.avgDurationSec = [math]::Round($avgDur, 2)
    $dispatchStats.latestTaskId = [string]$lastD.taskId
    $dispatchStats.latestDurationSec = [math]::Round((Safe-Num $lastD.durationSec), 2)
    $dispatchStats.latestExitCode = [int]$lastD.exitCode
}

$sw.Stop()
$status = [ordered]@{
    schema = 'zombera-godot-workflow-optimizer-status/1'
    generatedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    computeMs = [int]$sw.ElapsedMilliseconds
    latestGate3 = [ordered]@{
        tag = $latestTag; tsUtc = $latestTs; smokeMode = $latestSmokeMode
        buildMs = $buildMs; smokeMs = $smokeMs; qaCaptureMs = $qaCaptureMs; criticMs = $criticMs
        gpuLockWaitMs = $gpuLockWaitMs; tier1ProbeMs = $tier1ProbeMs
        totalGateMs = $totalGateMs; totalGateSec = [math]::Round($totalGateMs / 1000.0, 2)
    }
    top3Bottlenecks = @($top3)
    projectedNextGate3 = [ordered]@{
        totalGateMs = $projTotalMs; totalGateSec = [math]::Round($projTotalMs / 1000.0, 2)
        top3Remaining = @($projTop3)
    }
    cumulativeSavings = [ordered]@{
        promotedCount = $promotedCount
        promotedIds = @($promotedIds.ToArray())
        gate3CycleSavedMs = [math]::Round($gate3SavedMs, 2)
        gate3CycleSavedSec = [math]::Round($gate3SavedMs / 1000.0, 2)
        allPromotedTimeSavedMs = [math]::Round($allTimeSavedMs, 2)
        allPromotedTimeSavedSec = [math]::Round($allTimeSavedMs / 1000.0, 2)
        breakdown = @($savingsBreakdown.ToArray())
    }
    laneADispatches = $dispatchStats
    nextTarget = [ordered]@{
        phase = $topPhase; remainingMs = $topMs; remainingSec = [math]::Round($topMs / 1000.0, 2)
        pctOfNextGate3 = $topPct; recommendation = $recAction
    }
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$outParent = Split-Path -Parent $OutPath
if ($outParent -and -not (Test-Path -LiteralPath $outParent)) { New-Item -ItemType Directory -Force -Path $outParent | Out-Null }
[System.IO.File]::WriteAllText($OutPath, ($status | ConvertTo-Json -Depth 6), $utf8NoBom)
$status | ConvertTo-Json -Depth 5 -Compress
