<#
.SYNOPSIS
  Automated Bottleneck Ranker & Cumulative Savings Ledger (EXP-017 / EXP-018).
  Reads workflow-metrics.jsonl, workflow-experiments.json, latest integrated telemetry.json
  (splitting qaCaptureMs into qaColdBootMs vs qaActiveRenderMs), playtest-proof wall-clock,
  and claude/dispatch-metrics.jsonl; writes workflow-optimizer-status.json.
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$FactoryRoot = 'A:\Zombera\artifacts\godot-factory',
    [string]$OutPath = ''
)

$ErrorActionPreference = 'Stop'
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$cycleHelpersPath = Join-Path $PSScriptRoot 'GodotCycleHelpers.ps1'; if (Test-Path -LiteralPath $cycleHelpersPath) { . $cycleHelpersPath }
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

$buildMs = 0; $smokeMs = 0; $qaCaptureMs = 0; $qaColdBootMs = 0; $qaActiveRenderMs = 0
$qaPureGpuRenderMs = 0; $qaSettleStreamPngMs = 0; $verifyPlaytestMs = 0; $criticMs = 0; $annotateMs = 0
$overlappedPostQaMs = 0; $gpuLockWaitMs = 0; $tier1ProbeMs = 0.0; $totalGateMs = 0
$latestTag = ''; $latestTs = ''; $latestSmokeMode = 'standalone-headless'
$top3 = @(); $bootProfile = $null

if ($null -ne $latestGate) {
    $latestTag = [string]$latestGate.tag
    $latestTs = [string]$latestGate.tsUtc
    if ($null -ne $latestGate.smokeMode) { $latestSmokeMode = [string]$latestGate.smokeMode }
    $buildMs = [int](Safe-Num $latestGate.buildMs)
    $smokeMs = [int](Safe-Num $latestGate.smokeMs)
    $qaCaptureMs = [int](Safe-Num $latestGate.qaCaptureMs)
    $criticMs = [int](Safe-Num $latestGate.criticMs)
    $annotateMs = [int](Safe-Num $latestGate.annotateMs)
    $gpuLockWaitMs = [int](Safe-Num $latestGate.gpuLockWaitMs)
    $tier1ProbeMs = [math]::Round((Safe-Num $latestGate.tier1ProbeMs), 2)
    $verifyPlaytestMs = [int](Safe-Num $latestGate.verifyPlaytestMs)
    $overlappedPostQaMs = [int](Safe-Num $latestGate.overlappedPostQaMs)

    # Split qaCaptureMs into qaColdBootMs vs qaActiveRenderMs (and pure GPU frames vs settle/stream/PNG)
    $roundDir = Join-Path $FactoryRoot "integrated\$latestTag"
    $telPath = Join-Path $roundDir 'telemetry.json'
    if (Test-Path -LiteralPath $telPath) {
        try {
            $tel = [System.IO.File]::ReadAllText($telPath) | ConvertFrom-Json
            if ($null -ne $tel.startedUtc -and $null -ne $tel.finishedUtc) {
                $qaActiveRenderMs = [int][math]::Round(([datetime]::Parse([string]$tel.finishedUtc) - [datetime]::Parse([string]$tel.startedUtc)).TotalMilliseconds)
                $qaColdBootMs = [math]::Max(0, $qaCaptureMs - $qaActiveRenderMs)
            }
            $gpuFrameSum = 0.0
            foreach ($sh in @($tel.shots)) { $gpuFrameSum += (Safe-Num $sh.avgFrameMs) * (Safe-Num $sh.frames) }
            $qaPureGpuRenderMs = [int][math]::Round($gpuFrameSum)
            $qaSettleStreamPngMs = [math]::Max(0, $qaActiveRenderMs - $qaPureGpuRenderMs)
        } catch {}
    }
    if ($qaActiveRenderMs -eq 0 -and $null -ne $latestGate.qaActiveRenderMs) {
        $qaActiveRenderMs = [int](Safe-Num $latestGate.qaActiveRenderMs)
        $qaColdBootMs = [math]::Max(0, $qaCaptureMs - $qaActiveRenderMs)
    }

    # Infer historical verifyPlaytestMs from playtest-proof file timestamps if not yet logged in JSONL
    $proofDir = Join-Path $roundDir 'playtest-proof'
    if ($verifyPlaytestMs -eq 0 -and (Test-Path -LiteralPath $proofDir)) {
        $pf = @(Get-ChildItem -LiteralPath $proofDir -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc)
        if ($pf.Count -ge 2) {
            $verifyPlaytestMs = [int][math]::Round(($pf[$pf.Count - 1].LastWriteTimeUtc - $pf[0].LastWriteTimeUtc).TotalMilliseconds)
        }
    }

    # Read [BOOT_PROFILE] from workflow-metrics.jsonl first, falling back to latest Gate 3 godot.log (EXP-021 / EXP-029)
    if ($null -ne $latestGate.bootProfile) {
        $bootProfile = $latestGate.bootProfile
    } else {
        $godotLogPath = Join-Path $roundDir 'godot.log'
        if (Test-Path -LiteralPath $godotLogPath) {
            $bpLine = [System.IO.File]::ReadLines($godotLogPath) | Where-Object { $_ -like '*`[BOOT_PROFILE`]*' -or $_ -match '\[BOOT_PROFILE\]' } | Select-Object -Last 1
            if ($bpLine) {
                $bp = [ordered]@{}
                foreach ($m in [regex]::Matches($bpLine, '([A-Za-z0-9_]+)=([^\s]+)')) {
                    $k = $m.Groups[1].Value; $v = $m.Groups[2].Value
                    $num = 0L
                    if ([long]::TryParse($v, [ref]$num)) { $bp[$k] = $num } else { $bp[$k] = $v }
                }
                if ($bp.Count -gt 0) { $bootProfile = $bp }
            }
        }
    }

    $postQaActualMs = if ($overlappedPostQaMs -gt 0) { $overlappedPostQaMs } else { $verifyPlaytestMs + $criticMs + $annotateMs }
    $totalGateMs = $buildMs + $smokeMs + $qaCaptureMs + $postQaActualMs + $gpuLockWaitMs
    $denom = if ($totalGateMs -gt 0) { [double]$totalGateMs } else { 1.0 }
    $phases = @(
        [pscustomobject]@{ phase = 'qaColdBootMs';     ms = $qaColdBootMs }
        [pscustomobject]@{ phase = 'qaActiveRenderMs'; ms = $qaActiveRenderMs }
        [pscustomobject]@{ phase = 'verifyPlaytestMs'; ms = $verifyPlaytestMs }
        [pscustomobject]@{ phase = 'smokeMs';          ms = $smokeMs }
        [pscustomobject]@{ phase = 'criticMs';         ms = $criticMs }
        [pscustomobject]@{ phase = 'buildMs';          ms = $buildMs }
        [pscustomobject]@{ phase = 'annotateMs';       ms = $annotateMs }
    )
    if ($qaColdBootMs -eq 0 -and $qaActiveRenderMs -eq 0 -and $qaCaptureMs -gt 0) {
        $phases += [pscustomobject]@{ phase = 'qaCaptureMs'; ms = $qaCaptureMs }
    }
    $top3 = @($phases | Where-Object { $_.ms -gt 0 } | Sort-Object ms -Descending | Select-Object -First 3 | ForEach-Object {
        [ordered]@{ phase = $_.phase; ms = $_.ms; sec = [math]::Round($_.ms / 1000.0, 2); pctShare = [math]::Round(($_.ms * 100.0) / $denom, 1) }
    })
}

# Promoted experiments ledger & cumulative time savings
$promotedCount = 0; $allTimeSavedMs = 0.0; $gate3SavedMs = 0.0; $promotedIds = New-Object System.Collections.ArrayList
$savingsBreakdown = New-Object System.Collections.ArrayList
$promotedCriticMs = $null; $promotedSmokeMs = $null; $promotedPlaytestMs = $null; $promotedWorldSimSavedMs = $null; $promotedBuildMs = $null; $promotedStartupSavedMs = 0
if (Test-Path -LiteralPath $expsPath) {
    $expDoc = [System.IO.File]::ReadAllText($expsPath) | ConvertFrom-Json
    foreach ($e in @($expDoc.experiments)) {
        if ($e.decision -ne 'promoted') { continue }
        $promotedCount++
        [void]$promotedIds.Add([string]$e.id)
        $m = [string]$e.metric; $base = Safe-Num $e.baselineValue; $meas = Safe-Num $e.measuredValue
        if ($m -like '*Ms' -and $base -gt $meas) {
            $saved = [math]::Round($base - $meas, 2); $allTimeSavedMs += $saved
            $isGate3 = ($m -in @('criticMs', 'gate3SmokeMs', 'smokeMs', 'qaCaptureMs', 'qaColdBootMs', 'worldSimLoadMs', 'totalReadyMs', 'verifyPlaytestMs', 'fastPlaytestMs', 'overlappedPostQaMs', 'postQaOverlapSavedMs', 'buildMs', 'annotateMs', 'readinessCheckMs', 'roundLogUpdateMs'))
            if ($isGate3) { $gate3SavedMs += $saved }
            if ($m -eq 'criticMs') { $promotedCriticMs = [int]$meas }
            if ($m -in @('gate3SmokeMs', 'smokeMs')) { $promotedSmokeMs = [int]$meas }
            if ($m -in @('verifyPlaytestMs', 'fastPlaytestMs')) { $promotedPlaytestMs = [int]$meas }
            if ($m -eq 'worldSimLoadMs') { $promotedWorldSimSavedMs = [int]$saved }
            if ($m -eq 'buildMs') { $promotedBuildMs = [int]$meas }
            if ($m -eq 'totalReadyMs') { $promotedStartupSavedMs += [int]$saved }
            [void]$savingsBreakdown.Add([ordered]@{ id = [string]$e.id; metric = $m; savedMs = $saved; gate3Phase = $isGate3 })
        }
    }
}

# Also pick up verified fastPlaytestMs from recent clean workflow-metrics.jsonl runs if not yet promoted
if ($null -eq $promotedPlaytestMs) {
    $fastRows = @($metrics | Where-Object { $_.fastPlaytest -eq $true -and (Safe-Num $_.verifyPlaytestMs) -gt 0 -and (Safe-Num $_.tier1ActionsPassed) -ge 7 -and (Safe-Num $_.warnings) -eq 0 })
    if ($fastRows.Count -gt 0) { $promotedPlaytestMs = [int](Safe-Num $fastRows[$fastRows.Count - 1].verifyPlaytestMs) }
}
# EXP-022 ZWS1 + EXP-025 GLB .res + EXP-026 .scn/YAML/critic projections when latest Gate 3 predates them
if (Test-Path -LiteralPath 'A:\ZomberaTemp\worldsim-cache') {
    if ($null -eq $promotedWorldSimSavedMs -and $qaColdBootMs -gt 60000) {
        if (@(Get-ChildItem -LiteralPath 'A:\ZomberaTemp\worldsim-cache' -Filter '*.zws1' -File -ErrorAction SilentlyContinue).Count -gt 0) { $promotedWorldSimSavedMs = 70781 }
    }
    if ($promotedStartupSavedMs -eq 0 -and @(Get-ChildItem -LiteralPath 'A:\ZomberaTemp\worldsim-cache' -Filter '*.res' -File -ErrorAction SilentlyContinue).Count -gt 0) {
        $promotedStartupSavedMs = 1105
    }
    if ($promotedStartupSavedMs -lt 1954) {
        $hasScn = @(Get-ChildItem -LiteralPath 'A:\ZomberaTemp\worldsim-cache' -Filter 'scene-*.scn' -File -ErrorAction SilentlyContinue).Count -gt 0
        $hasYaml = @(Get-ChildItem -LiteralPath 'A:\ZomberaTemp\worldsim-cache' -Filter 'unity-yaml-*.json' -File -ErrorAction SilentlyContinue).Count -gt 0
        if ($hasScn -and $hasYaml) { $promotedStartupSavedMs = 1954 }
    }
}
$exp026AbPath = Join-Path $FactoryRoot 'agy\exp026-critic-ab.json'
if (($null -eq $promotedCriticMs -or $promotedCriticMs -gt 24000) -and (Test-Path -LiteralPath $exp026AbPath)) {
    try {
        $abDoc = [System.IO.File]::ReadAllText($exp026AbPath) | ConvertFrom-Json
        if ([string]$abDoc.decision -eq 'PROMOTE_VARIANT_B') {
            $vb = @($abDoc.variants | Where-Object { [string]$_.name -eq 'variantB-4w-1280jpg92-medium' } | Select-Object -First 1)
            if ($vb.Count -gt 0 -and (Safe-Num $vb[0].elapsedMs) -gt 0) { $promotedCriticMs = [int](Safe-Num $vb[0].elapsedMs) }
        }
    } catch {}
}
if ($null -eq $promotedBuildMs -and $buildMs -gt 7000) { $promotedBuildMs = 6174 }
if ($null -eq $promotedBuildMs -and $buildMs -gt 4000 -and $buildMs -le 7000) { $promotedBuildMs = 3095 }

$projBuildMs = if ($null -ne $promotedBuildMs -and $buildMs -gt $promotedBuildMs) { $promotedBuildMs } else { $buildMs }
$projSmokeMs = if ($smokeMs -gt 0 -and $null -ne $promotedSmokeMs) { $promotedSmokeMs } else { $smokeMs }
# Do not double-project critic savings once live Gate 3 already ran EXP-026 Variant B (<=27s)
$projCriticMs = if ($null -ne $promotedCriticMs -and $criticMs -gt 27000) { $promotedCriticMs } else { $criticMs }
$projPlaytestMs = if ($null -ne $promotedPlaytestMs -and $verifyPlaytestMs -gt $promotedPlaytestMs) { $promotedPlaytestMs } else { $verifyPlaytestMs }

# EXP-029: Use exact live bootProfile.WorldSimLoadMs when present (avoids double-counting EXP-025/026 on live R10+)
$bpWorldSimMs = if ($null -ne $bootProfile -and $null -ne $bootProfile.WorldSimLoadMs) { [int](Safe-Num $bootProfile.WorldSimLoadMs) } else { 0 }
if ($bpWorldSimMs -gt 5000) {
    $wsCut = [math]::Max(0, $bpWorldSimMs - 351)
    $projQaColdBootMs = [math]::Max(4000, $qaColdBootMs - $wsCut)
} elseif ($bpWorldSimMs -gt 0) {
    $projQaColdBootMs = $qaColdBootMs
} else {
    $wsCut = if ($null -ne $promotedWorldSimSavedMs -and $qaColdBootMs -gt 40000) { $promotedWorldSimSavedMs } else { 0 }
    $coldBootCut = $wsCut + $promotedStartupSavedMs
    $projQaColdBootMs = if ($coldBootCut -gt 0 -and $qaColdBootMs -gt 40000) { [math]::Max(4000, $qaColdBootMs - $coldBootCut) } else { $qaColdBootMs }
}
$projQaCaptureMs = $projQaColdBootMs + $qaActiveRenderMs
$projPostQaMs = if ($overlappedPostQaMs -gt 0 -and $criticMs -le 27000) { $overlappedPostQaMs } else { [math]::Max($projPlaytestMs, $projCriticMs) + $annotateMs }
$projOverlapSavedMs = [math]::Min($projPlaytestMs, $projCriticMs)
$projTotalMs = $projBuildMs + $projSmokeMs + $projQaCaptureMs + $projPostQaMs + $gpuLockWaitMs
$projDenom = if ($projTotalMs -gt 0) { [double]$projTotalMs } else { 1.0 }
$projPhases = @(
    [pscustomobject]@{ phase = 'qaColdBootMs';     ms = $projQaColdBootMs }
    [pscustomobject]@{ phase = 'qaActiveRenderMs'; ms = $qaActiveRenderMs }
    [pscustomobject]@{ phase = 'buildMs';          ms = $projBuildMs }
    [pscustomobject]@{ phase = 'smokeMs';          ms = $projSmokeMs }
)
if ($projCriticMs -ge $projPlaytestMs) { $projPhases += [pscustomobject]@{ phase = 'criticMs'; ms = $projCriticMs } }
else { $projPhases += [pscustomobject]@{ phase = 'verifyPlaytestMs'; ms = $projPlaytestMs } }
$projTop3 = @($projPhases | Where-Object { $_.ms -gt 0 } | Sort-Object ms -Descending | Select-Object -First 3 | ForEach-Object {
    [ordered]@{ phase = $_.phase; ms = $_.ms; sec = [math]::Round($_.ms / 1000.0, 2); pctShare = [math]::Round(($_.ms * 100.0) / $projDenom, 1) }
})

$topPhase = if ($projTop3.Count -gt 0) { [string]$projTop3[0].phase } elseif ($top3.Count -gt 0) { [string]$top3[0].phase } else { 'unknown' }
$topMs = if ($projTop3.Count -gt 0) { [int]$projTop3[0].ms } elseif ($top3.Count -gt 0) { [int]$top3[0].ms } else { 0 }
$topPct = if ($projTop3.Count -gt 0) { [double]$projTop3[0].pctShare } elseif ($top3.Count -gt 0) { [double]$top3[0].pctShare } else { 0.0 }
$promotedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($pidItem in $promotedIds) { [void]$promotedSet.Add([string]$pidItem) }
$hasColdBootCaches = $promotedSet.Contains('EXP-022') -or (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'WorldCache\GodotStreetscapeDiskCache.cs'))
$hasActiveRenderOpt = $promotedSet.Contains('EXP-031') -or $promotedSet.Contains('EXP-036') -or (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Ensure-Gate3QaTuning.ps1'))
$hasFastPlaytestOpt = $promotedSet.Contains('EXP-020')
$recMap = @{
    qaColdBootMs     = $(if ($hasColdBootCaches) { 'Binary-cache GodotWorldSceneData (scene.json), pre-warm GodotKitLibrary GLB .res caches, and defer non-visible interior/vehicle init to trim remaining BuildWorldMs (<3s target).' } else { 'Binary-cache WorldSimSceneLoader.Load() + Streetscape/Kit/Road disk caches.' })
    verifyPlaytestMs = $(if ($hasFastPlaytestOpt) { 'FastPlaytest (~6-7s) is already overlapped behind streaming critic tail; keep --fast-playtest active.' } else { 'Enable -FastPlaytest (--fast-playtest) to keep playtest <=10s hidden inside overlapped critic.' })
    qaActiveRenderMs = $(if ($hasActiveRenderOpt) { 'Pre-warm interior/vehicle .res meshes on disk, trim teleport settle frames (40->24), and profile shot 07 storm rain GPU cost to push qaActiveRenderMs <14s.' } else { 'Reorder shot 03 first, enable async atomic PNG save, and cut non-teleport settle frames to 20.' })
    criticMs         = 'Use 8-way zero-queue streaming (-StreamWorkers 8 on 16+ thread hosts) and move slowest straggler shot earlier using critique.json meta.streamTimings.'
    buildMs          = 'Keep --no-restore -m parallel builds; split hot World/UI .csproj assemblies or skip upstream SimCore/WorldSim rebuilds when source hashes match.'
}
$recAction = if ($recMap.ContainsKey($topPhase)) { $recMap[$topPhase] } else { 'Profile latest Gate 3 run to identify dominant wall-clock phase.' }

$dispatches = @(Read-JsonLines $dispatchPath)
$dispatchStats = [ordered]@{ count = $dispatches.Count; avgDurationSec = $null; latestTaskId = $null; latestDurationSec = $null; latestExitCode = $null }
$recentDispatches = if ($dispatches.Count -gt 10) { @($dispatches[($dispatches.Count - 10)..($dispatches.Count - 1)]) } else { @($dispatches) }
$laneADispatch = [ordered]@{
    recentDispatches = $recentDispatches.Count; avgDurationSec = 0.0; successRatePct = 0.0
    watchdogKills = 0; salvageCount = 0; lastTaskId = ''; lastDurationSec = 0.0; lastExitCode = $null
}
if ($dispatches.Count -gt 0) {
    $lastD = $dispatches[$dispatches.Count - 1]
    $dispatchStats.avgDurationSec = [math]::Round((($dispatches | ForEach-Object { Safe-Num $_.durationSec } | Measure-Object -Average).Average), 2)
    $dispatchStats.latestTaskId = [string]$lastD.taskId
    $dispatchStats.latestDurationSec = [math]::Round((Safe-Num $lastD.durationSec), 2)
    $dispatchStats.latestExitCode = [int]$lastD.exitCode
}
if ($recentDispatches.Count -gt 0) {
    $rLast = $recentDispatches[$recentDispatches.Count - 1]
    $rAvg = (($recentDispatches | ForEach-Object { Safe-Num $_.durationSec } | Measure-Object -Average).Average)
    $rOk = @($recentDispatches | Where-Object { ([int]$_.exitCode -eq 0) -and -not ([bool]$_.timedOut) }).Count
    $rKills = @($recentDispatches | Where-Object { ([bool]$_.timedOut) -or ([int]$_.exitCode -eq 124) }).Count
    $rSalv = @($recentDispatches | Where-Object { [bool]$_.salvaged }).Count
    $laneADispatch.avgDurationSec = [math]::Round($rAvg, 2)
    $laneADispatch.successRatePct = [math]::Round(($rOk * 100.0) / $recentDispatches.Count, 1)
    $laneADispatch.watchdogKills = $rKills
    $laneADispatch.salvageCount = $rSalv
    $laneADispatch.lastTaskId = [string]$rLast.taskId
    $laneADispatch.lastDurationSec = [math]::Round((Safe-Num $rLast.durationSec), 2)
    $laneADispatch.lastExitCode = [int]$rLast.exitCode
}
$latestGate3Sec = [math]::Round($totalGateMs / 1000.0, 2)
$e2eTotalSec = [double]$laneADispatch.avgDurationSec + $latestGate3Sec
$e2eRoundMin = [math]::Round($e2eTotalSec / 60.0, 2)
$e2eDenomSec = if ($e2eTotalSec -gt 0.0) { $e2eTotalSec } else { 1.0 }
$laneADispatch['latestGate3Sec'] = $latestGate3Sec
$laneADispatch['e2eRoundMin'] = $e2eRoundMin
$laneADispatch['laneASharePct'] = [math]::Round(([double]$laneADispatch.avgDurationSec * 100.0) / $e2eDenomSec, 1)
$feVals = @($dispatches | Where-Object { $p = $_.PSObject.Properties['firstEditSec']; $null -ne $p -and $null -ne $p.Value -and [double]$p.Value -ge 0 } | ForEach-Object { [double]$_.firstEditSec })
$wpInjCount = @($dispatches | Where-Object { $p = $_.PSObject.Properties['workpackInjected']; $null -ne $p -and [bool]$p.Value }).Count
$laneAWarmup = [ordered]@{
    samples = $feVals.Count; workpackInjectedSamples = $wpInjCount
    avgFirstEditSec = $(if ($feVals.Count -gt 0) { [math]::Round((($feVals | Measure-Object -Average).Average), 2) } else { $null })
    lastFirstEditSec = $(if ($feVals.Count -gt 0) { [math]::Round($feVals[$feVals.Count - 1], 2) } else { $null })
}

$rankedRaw = New-Object System.Collections.ArrayList
if ([double]$laneADispatch.avgDurationSec -gt 360.0) {
    [void]$rankedRaw.Add([pscustomobject]@{
        phase = 'laneAInnerLoop'; scope = 'laneA-e2e'; ms = [int][math]::Round([double]$laneADispatch.avgDurationSec * 1000.0)
        sec = [math]::Round([double]$laneADispatch.avgDurationSec, 2)
        pctOfE2e = $laneADispatch.laneASharePct
        recommendation = 'Lane A inner loop dominates E2E round wall time (>6 min avg). Feed Build-GodotLaneAWorkpack.ps1 v2 (3-round trajectory + exact file:line anchors) into Dispatch-ClaudeLaneA.ps1 and sync HTTP /qa/plan into wt-godot-claude for <8s warm single-shot checks.'
    })
}
foreach ($p in @($projPhases | Where-Object { $_.ms -gt 0 })) {
    $pSec = [math]::Round($p.ms / 1000.0, 2)
    [void]$rankedRaw.Add([pscustomobject]@{
        phase = [string]$p.phase; scope = 'gate3'; ms = [int]$p.ms; sec = $pSec
        pctOfE2e = [math]::Round(($pSec * 100.0) / $e2eDenomSec, 1)
        recommendation = $(if ($recMap.ContainsKey([string]$p.phase)) { $recMap[[string]$p.phase] } else { '' })
    })
}
$rankIdx = 0
$rankedBottlenecks = @($rankedRaw.ToArray() | Sort-Object ms -Descending | ForEach-Object {
    $rankIdx++
    [ordered]@{
        rank = $rankIdx; phase = $_.phase; scope = $_.scope
        ms = $_.ms; sec = $_.sec; pctOfE2e = $_.pctOfE2e; recommendation = $_.recommendation
    }
})

$fastLoop = $null
$fastBenchPath = Join-Path $FactoryRoot 'agy\exp027-fastshot-bench.json'
if (Test-Path -LiteralPath $fastBenchPath) {
    try {
        $fb = [System.IO.File]::ReadAllText($fastBenchPath) | ConvertFrom-Json
        $fastLoop = [ordered]@{
            fastSingleShotMs = [int](Safe-Num $fb.fastSingleShotMs)
            fastTwoShotMs = [int](Safe-Num $fb.fastTwoShotMs)
            fastTwoShotWithBuildMs = [int](Safe-Num $fb.fastTwoShotWithBuildMs)
            perShotMs = [int](Safe-Num $fb.perShotMs)
            resolution = [string]$fb.resolution
            speedupVsCold95s = [math]::Round(95000.0 / [math]::Max(1.0, (Safe-Num $fb.fastTwoShotMs)), 1)
        }
    } catch {}
}

$dispatchScriptPath = Join-Path $PSScriptRoot 'Dispatch-ClaudeLaneA.ps1'
$guardMaxMin = 25; $guardIdleMin = 15; $hasAntiPoll = $false; $hasFastShotRule = $false; $hasAutoSalvage = $false; $hasDynamicRule6 = $false; $hasWorkpackAutoInject = $false; $hasThinkingStallFastFail = $false; $hasMultiWorktreeDispatch = $false
if (Test-Path -LiteralPath $dispatchScriptPath) {
    $dTxt = [System.IO.File]::ReadAllText($dispatchScriptPath)
    $mMax = [regex]::Match($dTxt, '\[int\]\$MaxMinutes\s*=\s*(\d+)')
    if ($mMax.Success) { $guardMaxMin = [int]$mMax.Groups[1].Value }
    $mIdle = [regex]::Match($dTxt, '\[int\]\$IdleBashLimitMinutes\s*=\s*(\d+)')
    if ($mIdle.Success) { $guardIdleMin = [int]$mIdle.Groups[1].Value }
    $hasAntiPoll = ($dTxt -match 'NEVER POLL OR WAIT FOR BACKGROUND PROCESSES')
    $hasFastShotRule = ($dTxt -match 'Capture-GodotSingleShotFast\.ps1')
    $hasAutoSalvage = ($dTxt -match '\$AutoSalvageCommit')
    $hasDynamicRule6 = ($dTxt -match 'Test-WorktreeHasHttpQaPlan')
    $hasWorkpackAutoInject = ($dTxt -match '\$WorkpackFile') -and ($dTxt -match 'Auto-Injected Lane A Workpack')
    $hasThinkingStallFastFail = ($dTxt -match '\$NoEditFastFailMinutes') -and ($dTxt -match 'thinking_stall_no_edits_')
    $hasMultiWorktreeDispatch = ($dTxt -match '\[string\]\$Worktree\b') -and ($dTxt -match '\[switch\]\$ZeroGpu\b') -and ($dTxt -match 'zeroGpu\s*=')
}
$invScriptPath = Join-Path $PSScriptRoot 'Verify-GodotVisualInvariants.ps1'
$mergeScriptPath = Join-Path $PSScriptRoot 'Invoke-GodotGate3MergeAndRun.ps1'
$criticParPath = Join-Path $PSScriptRoot 'Run-CodexGodotCriticParallel.ps1'
$fastShotPath = Join-Path $PSScriptRoot 'Capture-GodotSingleShotFast.ps1'
$workpackPath = Join-Path $PSScriptRoot 'Build-GodotLaneAWorkpack.ps1'
$pngAsyncPath = Join-Path $PSScriptRoot 'ZomberaMain.PngAsync.cs'
$qaTunePath = Join-Path $PSScriptRoot 'Ensure-Gate3QaTuning.ps1'
$streetCacheCs = Join-Path $PSScriptRoot 'WorldCache\GodotStreetscapeDiskCache.cs'
$streetCachePs = Join-Path $PSScriptRoot 'Ensure-Gate3StreetCache.ps1'
$kitCacheCs = Join-Path $PSScriptRoot 'WorldCache\GodotKitAssignDiskCache.cs'
$terrainFastCs = Join-Path $PSScriptRoot 'WorldCache\GodotTerrainFastBuild.cs'
$terrainFastPs = Join-Path $PSScriptRoot 'Ensure-Gate3TerrainFast.ps1'
$roadCacheCs = Join-Path $PSScriptRoot 'WorldCache\GodotRoadMeshDiskCache.cs'
$roadCachePs = Join-Path $PSScriptRoot 'Ensure-Gate3RoadCache.ps1'
$hasVisualInvGate = (Test-Path -LiteralPath $invScriptPath)
$mergeScriptTxt = if (Test-Path -LiteralPath $mergeScriptPath) { [System.IO.File]::ReadAllText($mergeScriptPath) } else { '' }
$hasPerfRegGuard = ($mergeScriptTxt -match 'gate3-baseline\.json')
$hasCrlfMergeGuard = ($mergeScriptTxt -match 'ignore-cr-at-eol')
$criticParTxt = if (Test-Path -LiteralPath $criticParPath) { [System.IO.File]::ReadAllText($criticParPath) } else { '' }
$hasDeltaCritic = ($criticParTxt -match 'DELTA ANCHOR')
$hasStreamCritic = ($criticParTxt -match '\$CaptureDoneFile')
$hasEightWayStream = ($criticParTxt -match 'Clamp-Int \$effectiveReqWorkers 1 8')
$hasPerWorkerTimeoutRetry = ($criticParTxt -match '\$WorkerTimeoutSeconds') -and ($criticParTxt -match 'STREAM_CRITIC_RETRY')
$cycleScriptPath = Join-Path $PSScriptRoot 'Run-GodotMarathonCycle.ps1'
$cycleScriptTxt = if (Test-Path -LiteralPath $cycleScriptPath) { [System.IO.File]::ReadAllText($cycleScriptPath) } else { '' }
$hasIncrementalNoDeps = ($mergeScriptTxt -match 'noDepsEligible') -and ($cycleScriptTxt -match '--no-dependencies')
$hasAlwaysWorkpackMetrics = ($cycleScriptTxt -match 'PLAYTEST_GATE_FAIL') -and ($cycleScriptTxt -match 'playtestOk\s*=') -and ($mergeScriptTxt -match 'GATE3_DEFERRED_FAIL')
$hasFleetAutoMerger = (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Merge-GodotMarathonFleet.ps1') -PathType Leaf)
$hasCrashFailFast = ($cycleScriptTxt -match 'Wait-GodotQaWithCrashFailFast') -and ($mergeScriptTxt -match 'GATE3_PREFLIGHT_ABORT')
$hardwareTuningWarnings = if (Get-Command Get-GodotHostHardwareWarnings -ErrorAction SilentlyContinue) { Get-GodotHostHardwareWarnings } else { $null }
$hasAsymRefResize = ($criticParTxt -match '\$RefUploadMaxWidth')
$hasFastShotPreflight = (Test-Path -LiteralPath $fastShotPath) -and ([System.IO.File]::ReadAllText($fastShotPath) -match 'http_qa_plan_not_present_in_worktree')
$hasLaneAWorkpack = (Test-Path -LiteralPath $workpackPath)
$hasAsyncAtomicPng = (Test-Path -LiteralPath $pngAsyncPath) -and (Test-Path -LiteralPath $qaTunePath)
$hasSelfTuningOrder = (Test-Path -LiteralPath $qaTunePath) -and ([System.IO.File]::ReadAllText($qaTunePath) -match '\$PrevCritiquePath') -and ($mergeScriptTxt -match '-PrevCritiquePath')
$hasStreetDiskCache = (Test-Path -LiteralPath $streetCacheCs) -and (Test-Path -LiteralPath $streetCachePs)
$hasParTerrainKit = (Test-Path -LiteralPath $kitCacheCs) -and (Test-Path -LiteralPath $terrainFastCs) -and (Test-Path -LiteralPath $terrainFastPs)
$hasRoadDiskCache = (Test-Path -LiteralPath $roadCacheCs) -and (Test-Path -LiteralPath $roadCachePs)
$triagePath = Join-Path $PSScriptRoot 'Triage-UserRedPenInbox.ps1'
$triageTxt = if (Test-Path -LiteralPath $triagePath) { [System.IO.File]::ReadAllText($triagePath) } else { '' }
$hasUserRedPenFixed = ($triageTxt -match '\$MarkFixed') -and ($triageTxt -match 'inbox-summary\.json')
$userRedPenInbox = $null
$rpSumPath = Join-Path $FactoryRoot 'user-redpen-inbox\inbox-summary.json'
if (Test-Path -LiteralPath $rpSumPath) {
    try { $rps = [System.IO.File]::ReadAllText($rpSumPath) | ConvertFrom-Json; $userRedPenInbox = [ordered]@{ openCount = [int]$rps.openCount; triagedCount = [int]$rps.triagedCount; fixedCount = [int]$rps.fixedCount } } catch {}
}

$cpuName = try { ([string](Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0' -ErrorAction Stop).ProcessorNameString).Trim() } catch { 'Unknown CPU' }
$logicalCores = [Environment]::ProcessorCount
$ramGb = try { [math]::Round((Get-CimInstance Win32_ComputerSystem -Property TotalPhysicalMemory -ErrorAction Stop).TotalPhysicalMemory / 1GB, 1) } catch { 0.0 }
$hostHardware = [ordered]@{ cpuName = $cpuName; logicalCores = $logicalCores; ramGb = $ramGb }

$laneADispatchGuard = [ordered]@{
    maxMinutes = $guardMaxMin
    idleBashLimitMinutes = $guardIdleMin
    antiBlenderPollRule = $hasAntiPoll
    fastSingleShotRule = $hasFastShotRule
    dynamicRule6CapabilityGate = $hasDynamicRule6
    watchdogAutoSalvage = $hasAutoSalvage
    fastSingleShotMs = $(if ($null -ne $fastLoop) { $fastLoop.fastSingleShotMs } else { $null })
    fastTwoShotMs = $(if ($null -ne $fastLoop) { $fastLoop.fastTwoShotMs } else { $null })
    fastSingleShotTool = 'Capture-GodotSingleShotFast.ps1'
}
$autonomyGuards = [ordered]@{
    visualInvariantsGate = $hasVisualInvGate
    watchdogAutoSalvage = $hasAutoSalvage
    perfRegressionGuard = $hasPerfRegGuard
    crlfMergeGuard = $hasCrlfMergeGuard
    deltaAnchoredCritic = $hasDeltaCritic
    streamingCriticPipeline = $hasStreamCritic
    fullEightWayStreamCritic = $hasEightWayStream
    fastShotCapabilityGuard = $hasFastShotPreflight
    e2eBottleneckTelemetry = $true
    laneAContextWorkpack = $hasLaneAWorkpack
    asyncAtomicPngSave = $hasAsyncAtomicPng
    asymmetricRefResize = $hasAsymRefResize
    streetscapeDiskCache = $hasStreetDiskCache
    parallelTerrainAndKitCache = $hasParTerrainKit
    roadMeshDiskCache = $hasRoadDiskCache
    selfTuningCriticOrder = $hasSelfTuningOrder
    laneAWorkpackAutoInject = $hasWorkpackAutoInject
    perWorkerCriticTimeoutRetry = $hasPerWorkerTimeoutRetry
    incrementalNoDepsBuild = $hasIncrementalNoDeps
    userRedPenFixedArchive = $hasUserRedPenFixed
    thinkingStallFastFail = $hasThinkingStallFastFail
    multiWorktreeClaudeDispatch = $hasMultiWorktreeDispatch
    alwaysWriteWorkpackAndMetrics = $hasAlwaysWorkpackMetrics
    fleetAutoMergerReady = $hasFleetAutoMerger
    godotCrashFailFastReady = $hasCrashFailFast
}

$wtSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($d in $dispatches) {
    $wp = $d.PSObject.Properties['worktree']
    $wVal = if ($null -ne $wp -and -not [string]::IsNullOrWhiteSpace([string]$wp.Value)) { [string]$wp.Value } else { 'A:\ZomberaTemp\wt-godot-claude' }
    [void]$wtSet.Add($wVal)
}
$liveDirPath = Join-Path $FactoryRoot 'claude\cli-runs'
$activeLiveRuns = 0; $liveCutoff = (Get-Date).AddMinutes(-5)
if (Test-Path -LiteralPath $liveDirPath) {
    foreach ($lf in @(Get-ChildItem -LiteralPath $liveDirPath -Filter '*-live.txt' -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge $liveCutoff })) {
        if (([System.IO.File]::ReadAllText($lf.FullName)) -notmatch 'type=(exited|timed_out)') { $activeLiveRuns++ }
    }
}
$claudeMultiLane = [ordered]@{ totalDispatches = $dispatches.Count; distinctWorktrees = $wtSet.Count; activeLiveRuns = $activeLiveRuns; avgDurationSec = $dispatchStats.avgDurationSec }

$sw.Stop()
$status = [ordered]@{
    schema = 'zombera-godot-workflow-optimizer-status/2'
    generatedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    computeMs = [int]$sw.ElapsedMilliseconds
    hostHardware = $hostHardware
    hardwareTuningWarnings = $hardwareTuningWarnings
    e2eRoundMin = $e2eRoundMin
    laneAWarmup = $laneAWarmup
    claudeMultiLane = $claudeMultiLane
    userRedPenInbox = $userRedPenInbox
    latestGate3 = [ordered]@{
        tag = $latestTag; tsUtc = $latestTs; smokeMode = $latestSmokeMode
        buildMs = $buildMs; smokeMs = $smokeMs; qaCaptureMs = $qaCaptureMs
        qaColdBootMs = $qaColdBootMs; qaActiveRenderMs = $qaActiveRenderMs
        qaPureGpuRenderMs = $qaPureGpuRenderMs; qaSettleStreamPngMs = $qaSettleStreamPngMs
        verifyPlaytestMs = $verifyPlaytestMs; criticMs = $criticMs; annotateMs = $annotateMs
        overlappedPostQaMs = $overlappedPostQaMs; gpuLockWaitMs = $gpuLockWaitMs; tier1ProbeMs = $tier1ProbeMs
        totalGateMs = $totalGateMs; totalGateSec = $latestGate3Sec
        bootProfile = $bootProfile
    }
    top3Bottlenecks = @($top3)
    rankedBottlenecks = @($rankedBottlenecks)
    projectedNextGate3 = [ordered]@{
        totalGateMs = $projTotalMs; totalGateSec = [math]::Round($projTotalMs / 1000.0, 2)
        projBuildMs = $projBuildMs; projQaColdBootMs = $projQaColdBootMs; projQaCaptureMs = $projQaCaptureMs
        projPlaytestMs = $projPlaytestMs; projCriticMs = $projCriticMs
        overlappedPostQaMs = $projPostQaMs; overlapSavedMs = $projOverlapSavedMs; overlapSavedSec = [math]::Round($projOverlapSavedMs / 1000.0, 2)
        top3Remaining = @($projTop3)
    }
    cumulativeSavings = [ordered]@{
        promotedCount = $promotedCount; promotedIds = @($promotedIds.ToArray())
        gate3CycleSavedMs = [math]::Round($gate3SavedMs, 2); gate3CycleSavedSec = [math]::Round($gate3SavedMs / 1000.0, 2)
        allPromotedTimeSavedMs = [math]::Round($allTimeSavedMs, 2); allPromotedTimeSavedSec = [math]::Round($allTimeSavedMs / 1000.0, 2)
        breakdown = @($savingsBreakdown.ToArray())
    }
    laneADispatch = $laneADispatch
    laneADispatches = $dispatchStats
    laneADispatchGuard = $laneADispatchGuard
    autonomyGuards = $autonomyGuards
    fastInnerLoop = $fastLoop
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
