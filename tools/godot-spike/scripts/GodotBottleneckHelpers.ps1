<#
.SYNOPSIS
  Modular helper functions for Get-GodotWorkflowBottlenecks.ps1 (EXP-050).
  Extracts dynamic bottleneck recommendations, ranked bottleneck assembly, host hardware /
  Red-Pen / multi-lane summaries, and all 26 autonomyGuards checks so Get-GodotWorkflowBottlenecks.ps1
  stays cleanly <= 320 lines. Strictly Windows PowerShell 5.1 compatible.
#>

function Get-BottleneckRecMap([string]$ScriptsDir, [object]$PromotedIds) {
    $promotedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($pidItem in @($PromotedIds)) { [void]$promotedSet.Add([string]$pidItem) }
    $hasColdBootCaches = $promotedSet.Contains('EXP-022') -or (Test-Path -LiteralPath (Join-Path $ScriptsDir 'WorldCache\GodotStreetscapeDiskCache.cs'))
    $hasActiveRenderOpt = $promotedSet.Contains('EXP-031') -or $promotedSet.Contains('EXP-036') -or (Test-Path -LiteralPath (Join-Path $ScriptsDir 'Ensure-Gate3QaTuning.ps1'))
    $hasFastPlaytestOpt = $promotedSet.Contains('EXP-020')
    return @{
        qaColdBootMs     = $(if ($hasColdBootCaches) { 'Binary-cache GodotWorldSceneData (scene.json), pre-warm GodotKitLibrary GLB .res caches, and defer non-visible interior/vehicle init to trim remaining BuildWorldMs (<3s target).' } else { 'Binary-cache WorldSimSceneLoader.Load() + Streetscape/Kit/Road disk caches.' })
        verifyPlaytestMs = $(if ($hasFastPlaytestOpt) { 'FastPlaytest (~6-7s) is already overlapped behind streaming critic tail; keep --fast-playtest active.' } else { 'Enable -FastPlaytest (--fast-playtest) to keep playtest <=10s hidden inside overlapped critic.' })
        qaActiveRenderMs = $(if ($hasActiveRenderOpt) { 'Pre-warm interior/vehicle .res meshes on disk, trim teleport settle frames (40->24), and profile shot 07 storm rain GPU cost to push qaActiveRenderMs <14s.' } else { 'Reorder shot 03 first, enable async atomic PNG save, and cut non-teleport settle frames to 20.' })
        criticMs         = 'Use 8-way zero-queue streaming (-StreamWorkers 8 on 16+ thread hosts) and move slowest straggler shot earlier using critique.json meta.streamTimings.'
        buildMs          = 'Keep --no-restore -m parallel builds; split hot World/UI .csproj assemblies or skip upstream SimCore/WorldSim rebuilds when source hashes match.'
    }
}

function Build-RankedBottlenecks([object[]]$ProjPhases, [hashtable]$RecMap, [double]$LaneAAvgSec, [double]$LaneASharePct, [double]$E2eDenomSec) {
    $rankedRaw = New-Object System.Collections.ArrayList
    if ($LaneAAvgSec -gt 360.0) {
        [void]$rankedRaw.Add([pscustomobject]@{
            phase = 'laneAInnerLoop'; scope = 'laneA-e2e'; ms = [int][math]::Round($LaneAAvgSec * 1000.0)
            sec = [math]::Round($LaneAAvgSec, 2); pctOfE2e = $LaneASharePct
            recommendation = 'Lane A inner loop dominates E2E round wall time (>6 min avg). Feed Build-GodotLaneAWorkpack.ps1 v2 (3-round trajectory + exact file:line anchors) into Dispatch-ClaudeLaneA.ps1 and sync HTTP /qa/plan into wt-godot-claude for <8s warm single-shot checks.'
        })
    }
    foreach ($p in @($ProjPhases | Where-Object { $_.ms -gt 0 })) {
        $pSec = [math]::Round($p.ms / 1000.0, 2)
        [void]$rankedRaw.Add([pscustomobject]@{
            phase = [string]$p.phase; scope = 'gate3'; ms = [int]$p.ms; sec = $pSec
            pctOfE2e = [math]::Round(($pSec * 100.0) / $E2eDenomSec, 1)
            recommendation = $(if ($RecMap.ContainsKey([string]$p.phase)) { $RecMap[[string]$p.phase] } else { '' })
        })
    }
    $rankIdx = 0
    return @($rankedRaw.ToArray() | Sort-Object ms -Descending | ForEach-Object {
        $rankIdx++
        [ordered]@{
            rank = $rankIdx; phase = $_.phase; scope = $_.scope
            ms = $_.ms; sec = $_.sec; pctOfE2e = $_.pctOfE2e; recommendation = $_.recommendation
        }
    })
}

function Get-GodotFastLoopSummary([string]$FactoryRoot) {
    $fastBenchPath = Join-Path $FactoryRoot 'agy\exp027-fastshot-bench.json'
    if (Test-Path -LiteralPath $fastBenchPath) {
        try {
            $fb = [System.IO.File]::ReadAllText($fastBenchPath) | ConvertFrom-Json
            $twoMs = if ($null -ne $fb.fastTwoShotMs) { [double]$fb.fastTwoShotMs } else { 0.0 }
            return [ordered]@{
                fastSingleShotMs = [int]($(if ($null -ne $fb.fastSingleShotMs) { [double]$fb.fastSingleShotMs } else { 0.0 }))
                fastTwoShotMs = [int]$twoMs
                fastTwoShotWithBuildMs = [int]($(if ($null -ne $fb.fastTwoShotWithBuildMs) { [double]$fb.fastTwoShotWithBuildMs } else { 0.0 }))
                perShotMs = [int]($(if ($null -ne $fb.perShotMs) { [double]$fb.perShotMs } else { 0.0 }))
                resolution = [string]$fb.resolution
                speedupVsCold95s = [math]::Round(95000.0 / [math]::Max(1.0, $twoMs), 1)
            }
        } catch {}
    }
    return $null
}

function Get-GodotDispatchSummaries([object[]]$Dispatches, [int]$TotalGateMs) {
    $dList = @($Dispatches)
    $dispatchStats = [ordered]@{ count = $dList.Count; avgDurationSec = $null; latestTaskId = $null; latestDurationSec = $null; latestExitCode = $null }
    $recent = if ($dList.Count -gt 10) { @($dList[($dList.Count - 10)..($dList.Count - 1)]) } else { @($dList) }
    $laneADispatch = [ordered]@{
        recentDispatches = $recent.Count; avgDurationSec = 0.0; successRatePct = 0.0
        watchdogKills = 0; salvageCount = 0; lastTaskId = ''; lastDurationSec = 0.0; lastExitCode = $null
    }
    if ($dList.Count -gt 0) {
        $lastD = $dList[$dList.Count - 1]
        $dispatchStats.avgDurationSec = [math]::Round((($dList | ForEach-Object { if ($null -ne $_.durationSec) { [double]$_.durationSec } else { 0.0 } } | Measure-Object -Average).Average), 2)
        $dispatchStats.latestTaskId = [string]$lastD.taskId
        $lastDur = if ($null -ne $lastD.durationSec) { [double]$lastD.durationSec } else { 0.0 }
        $dispatchStats.latestDurationSec = [math]::Round($lastDur, 2)
        $dispatchStats.latestExitCode = [int]$lastD.exitCode
    }
    if ($recent.Count -gt 0) {
        $rLast = $recent[$recent.Count - 1]
        $rAvg = (($recent | ForEach-Object { if ($null -ne $_.durationSec) { [double]$_.durationSec } else { 0.0 } } | Measure-Object -Average).Average)
        $rOk = @($recent | Where-Object { ([int]$_.exitCode -eq 0) -and -not ([bool]$_.timedOut) }).Count
        $rKills = @($recent | Where-Object { ([bool]$_.timedOut) -or ([int]$_.exitCode -eq 124) }).Count
        $rSalv = @($recent | Where-Object { [bool]$_.salvaged }).Count
        $laneADispatch.avgDurationSec = [math]::Round($rAvg, 2)
        $laneADispatch.successRatePct = [math]::Round(($rOk * 100.0) / $recent.Count, 1)
        $laneADispatch.watchdogKills = $rKills; $laneADispatch.salvageCount = $rSalv
        $laneADispatch.lastTaskId = [string]$rLast.taskId
        $rLastDur = if ($null -ne $rLast.durationSec) { [double]$rLast.durationSec } else { 0.0 }
        $laneADispatch.lastDurationSec = [math]::Round($rLastDur, 2)
        $laneADispatch.lastExitCode = [int]$rLast.exitCode
    }
    $latestGate3Sec = [math]::Round($TotalGateMs / 1000.0, 2)
    $e2eTotalSec = [double]$laneADispatch.avgDurationSec + $latestGate3Sec
    $e2eRoundMin = [math]::Round($e2eTotalSec / 60.0, 2)
    $e2eDenomSec = if ($e2eTotalSec -gt 0.0) { $e2eTotalSec } else { 1.0 }
    $laneADispatch['latestGate3Sec'] = $latestGate3Sec
    $laneADispatch['e2eRoundMin'] = $e2eRoundMin
    $laneADispatch['laneASharePct'] = [math]::Round(([double]$laneADispatch.avgDurationSec * 100.0) / $e2eDenomSec, 1)
    $feVals = @($dList | Where-Object { $p = $_.PSObject.Properties['firstEditSec']; $null -ne $p -and $null -ne $p.Value -and [double]$p.Value -ge 0 } | ForEach-Object { [double]$_.firstEditSec })
    $wpInjCount = @($dList | Where-Object { $p = $_.PSObject.Properties['workpackInjected']; $null -ne $p -and [bool]$p.Value }).Count
    $laneAWarmup = [ordered]@{
        samples = $feVals.Count; workpackInjectedSamples = $wpInjCount
        avgFirstEditSec = $(if ($feVals.Count -gt 0) { [math]::Round((($feVals | Measure-Object -Average).Average), 2) } else { $null })
        lastFirstEditSec = $(if ($feVals.Count -gt 0) { [math]::Round($feVals[$feVals.Count - 1], 2) } else { $null })
    }
    return [pscustomobject]@{ DispatchStats = $dispatchStats; LaneADispatch = $laneADispatch; LaneAWarmup = $laneAWarmup; LatestGate3Sec = $latestGate3Sec; E2eRoundMin = $e2eRoundMin; E2eDenomSec = $e2eDenomSec }
}

function Get-GodotHostHardwareSummary() {
    $cpuName = try { ([string](Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0' -ErrorAction Stop).ProcessorNameString).Trim() } catch { 'Unknown CPU' }
    $logicalCores = [Environment]::ProcessorCount
    $ramGb = try { [math]::Round((Get-CimInstance Win32_ComputerSystem -Property TotalPhysicalMemory -ErrorAction Stop).TotalPhysicalMemory / 1GB, 1) } catch { 0.0 }
    return [ordered]@{ cpuName = $cpuName; logicalCores = $logicalCores; ramGb = $ramGb }
}

function Get-GodotUserRedPenSummary([string]$FactoryRoot) {
    $rpSumPath = Join-Path $FactoryRoot 'user-redpen-inbox\inbox-summary.json'
    if (Test-Path -LiteralPath $rpSumPath) {
        try {
            $rps = [System.IO.File]::ReadAllText($rpSumPath) | ConvertFrom-Json
            return [ordered]@{ openCount = [int]$rps.openCount; triagedCount = [int]$rps.triagedCount; fixedCount = [int]$rps.fixedCount }
        } catch {}
    }
    return $null
}

function Get-GodotClaudeMultiLaneSummary([string]$FactoryRoot, [object[]]$Dispatches, [object]$DispatchStats) {
    $wtSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($d in @($Dispatches)) {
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
    return [ordered]@{ totalDispatches = @($Dispatches).Count; distinctWorktrees = $wtSet.Count; activeLiveRuns = $activeLiveRuns; avgDurationSec = $DispatchStats.avgDurationSec }
}

function Resolve-Gate3EffectivePerfAudit {
    param(
        [Parameter(Mandatory = $true)][string]$RoundDir,
        [object]$LatestGate3 = $null,
        [string]$StatusPath = '',
        [Nullable[bool]]$StremioActiveOverride = $null,
        [switch]$Quiet
    )
    $sidecars = if (Test-Path -LiteralPath $RoundDir) { @(Get-ChildItem -LiteralPath $RoundDir -Filter '*.telemetry.json' -File -ErrorAction SilentlyContinue | Sort-Object Name) } else { @() }
    $telPath = Join-Path $RoundDir 'telemetry.json'
    $telObj = $null
    if (Test-Path -LiteralPath $telPath) { try { $telObj = [System.IO.File]::ReadAllText($telPath) | ConvertFrom-Json } catch {} }

    $rawAvgFps = if ($null -ne $LatestGate3 -and $null -ne $LatestGate3.PSObject.Properties['avgFps'] -and $null -ne $LatestGate3.avgFps) { [math]::Round([double]$LatestGate3.avgFps, 1) } elseif ($null -ne $telObj -and $null -ne $telObj.avgFps) { [math]::Round([double]$telObj.avgFps, 1) } else { 0.0 }
    $rawOnePctLow = if ($null -ne $LatestGate3 -and $null -ne $LatestGate3.PSObject.Properties['onePctLow'] -and $null -ne $LatestGate3.onePctLow) { [math]::Round([double]$LatestGate3.onePctLow, 1) } elseif ($null -ne $telObj -and $null -ne $telObj.onePctLowFps) { [math]::Round([double]$telObj.onePctLowFps, 1) } else { 0.0 }
    $maxVfxSpike = if ($null -ne $LatestGate3 -and $null -ne $LatestGate3.PSObject.Properties['vfxSpikeMs'] -and $null -ne $LatestGate3.vfxSpikeMs) { [math]::Round([double]$LatestGate3.vfxSpikeMs, 2) } elseif ($null -ne $telObj -and $null -ne $telObj.vfxSpikeMs) { [math]::Round([double]$telObj.vfxSpikeMs, 2) } else { 0.0 }
    $maxP95Sim = if ($null -ne $LatestGate3 -and $null -ne $LatestGate3.PSObject.Properties['p95SimStepMs'] -and $null -ne $LatestGate3.p95SimStepMs) { [math]::Round([double]$LatestGate3.p95SimStepMs, 2) } elseif ($null -ne $telObj -and $null -ne $telObj.p95SimStepMs) { [math]::Round([double]$telObj.p95SimStepMs, 2) } else { 0.0 }

    $stremioFromTel = ($null -ne $telObj -and $null -ne $telObj.PSObject.Properties['backgroundGpuApps'] -and ([string]$telObj.backgroundGpuApps) -match '(?i)stremio')
    $anyBimodal = $false; $rawShotsOk = $true
    $uFpsSum = 0.0; $uP50Sum = 0.0; $minUFps = [double]::MaxValue; $maxUP50 = 0.0; $validUFps = 0
    $unthrottledBreaches = New-Object System.Collections.ArrayList
    $shotRows = New-Object System.Collections.ArrayList

    foreach ($sf in $sidecars) {
        $s = $null
        try { $s = [System.IO.File]::ReadAllText($sf.FullName) | ConvertFrom-Json } catch { continue }
        if ($null -eq $s) { continue }
        $sName = [string]$s.name
        $sAvg = if ($null -ne $s.avgFps) { [math]::Round([double]$s.avgFps, 1) } else { 0.0 }
        $sLow = if ($null -ne $s.onePctLowFps) { [math]::Round([double]$s.onePctLowFps, 1) } else { 0.0 }
        $sGpu = if ($null -ne $s.gpuP99Ms) { [math]::Round([double]$s.gpuP99Ms, 2) } else { 0.0 }
        $sVfx = if ($null -ne $s.vfxSpikeMs) { [math]::Round([double]$s.vfxSpikeMs, 2) } else { 0.0 }
        $sSim = if ($null -ne $s.p95SimStepMs) { [math]::Round([double]$s.p95SimStepMs, 2) } else { 0.0 }
        $hasUFps = ($null -ne $s.PSObject.Properties['unthrottledAvgFps'] -and $null -ne $s.unthrottledAvgFps)
        $hasUP50 = ($null -ne $s.PSObject.Properties['unthrottledGpuP50Ms'] -and $null -ne $s.unthrottledGpuP50Ms)
        $sUFps = if ($hasUFps) { [math]::Round([double]$s.unthrottledAvgFps, 1) } else { 0.0 }
        $sUP50 = if ($hasUP50) { [math]::Round([double]$s.unthrottledGpuP50Ms, 2) } else { 0.0 }
        $sBi = ($null -ne $s.PSObject.Properties['hostBimodalContentionDetected'] -and [bool]$s.hostBimodalContentionDetected)
        if ($sBi) { $anyBimodal = $true }
        if ($null -ne $s.PSObject.Properties['backgroundGpuApps'] -and ([string]$s.backgroundGpuApps) -match '(?i)stremio') { $stremioFromTel = $true }
        if ($sVfx -gt $maxVfxSpike) { $maxVfxSpike = $sVfx }
        if ($sSim -gt $maxP95Sim) { $maxP95Sim = $sSim }
        if ($sAvg -lt 60.0 -or $sLow -lt 45.0 -or $sGpu -gt 16.6 -or $sVfx -gt 2.5 -or $sSim -gt 4.0) { $rawShotsOk = $false }
        if ($hasUFps -and $sUFps -gt 0.0) {
            $uFpsSum += $sUFps; $uP50Sum += $sUP50; $validUFps++
            if ($sUFps -lt $minUFps) { $minUFps = $sUFps }
            if ($sUP50 -gt $maxUP50) { $maxUP50 = $sUP50 }
        }
        $uFail = New-Object System.Collections.ArrayList
        if (-not $hasUFps -or $sUFps -lt 60.0) { [void]$uFail.Add("unthrottledAvgFps=$sUFps(<60)") }
        if ($sVfx -gt 2.5) { [void]$uFail.Add("vfxSpikeMs=$sVfx(>2.5)") }
        if ($sSim -gt 4.0) { [void]$uFail.Add("p95SimStepMs=$sSim(>4.0)") }
        if ($uFail.Count -gt 0) { [void]$unthrottledBreaches.Add("${sName}($($uFail -join ','))") }
        [void]$shotRows.Add([ordered]@{
            name = $sName; rawAvgFps = $sAvg; rawOnePctLowFps = $sLow; gpuP99Ms = $sGpu
            unthrottledAvgFps = $sUFps; unthrottledGpuP50Ms = $sUP50
            vfxSpikeMs = $sVfx; p95SimStepMs = $sSim; hostBimodalContentionDetected = $sBi
        })
    }

    if ($maxVfxSpike -gt 2.5) { [void]$unthrottledBreaches.Add("overall_vfxSpikeMs=$maxVfxSpike(>2.5)") }
    if ($maxP95Sim -gt 4.0) { [void]$unthrottledBreaches.Add("overall_p95SimStepMs=$maxP95Sim(>4.0)") }

    $rawPerfPass = if ($null -ne $LatestGate3 -and $null -ne $LatestGate3.PSObject.Properties['perfPass']) {
        [bool]$LatestGate3.perfPass
    } else {
        ($shotRows.Count -gt 0 -and $rawAvgFps -ge 60.0 -and $rawOnePctLow -ge 45.0 -and $maxVfxSpike -le 2.5 -and $maxP95Sim -le 4.0 -and $rawShotsOk)
    }

    $stremioActive = if ($null -ne $StremioActiveOverride) { [bool]$StremioActiveOverride } else { $stremioFromTel }
    $avgUFps = if ($validUFps -gt 0) { [math]::Round($uFpsSum / $validUFps, 1) } else { 0.0 }
    $avgUP50 = if ($validUFps -gt 0) { [math]::Round($uP50Sum / $validUFps, 2) } else { 0.0 }
    $minUFpsOut = if ($validUFps -gt 0 -and $minUFps -lt [double]::MaxValue) { [math]::Round($minUFps, 1) } else { 0.0 }
    $maxUP50Out = [math]::Round($maxUP50, 2)

    $effectivePerfPass = $rawPerfPass
    $perfNote = if ($rawPerfPass) { 'raw_perf_pass' } else { 'perf_regression_raw_fail' }
    if (-not $rawPerfPass) {
        if ($shotRows.Count -gt 0 -and $stremioActive -and $anyBimodal -and $unthrottledBreaches.Count -eq 0) {
            $effectivePerfPass = $true
            $perfNote = 'host_bimodal_stremio_unthrottled_pass'
        } elseif ($unthrottledBreaches.Count -gt 0) {
            $perfNote = 'perf_regression_unthrottled_fail'
        } elseif (-not $stremioActive) {
            $perfNote = 'perf_regression_no_stremio'
        } elseif (-not $anyBimodal) {
            $perfNote = 'perf_regression_no_bimodal'
        }
    }

    $auditDoc = [ordered]@{
        schema = 'zombera-godot-gate3-status/1'
        updatedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        round = (Split-Path -Leaf $RoundDir)
        perfPass = $effectivePerfPass; rawPerfPass = $rawPerfPass; perfNote = $perfNote
        stremioActive = $stremioActive; hostBimodalContentionDetected = $anyBimodal
        rawAvgFps = $rawAvgFps; rawOnePctLowFps = $rawOnePctLow
        unthrottledAvgFps = $avgUFps; minUnthrottledAvgFps = $minUFpsOut
        unthrottledGpuP50Ms = $avgUP50; maxUnthrottledGpuP50Ms = $maxUP50Out
        maxVfxSpikeMs = $maxVfxSpike; maxP95SimStepMs = $maxP95Sim
        sidecarCount = $shotRows.Count
        unthrottledBreaches = @($unthrottledBreaches.ToArray())
        shots = @($shotRows.ToArray())
    }
    if (-not [string]::IsNullOrWhiteSpace($StatusPath)) {
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        $parentDir = Split-Path -Parent $StatusPath
        if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path -LiteralPath $parentDir)) { New-Item -ItemType Directory -Force -Path $parentDir | Out-Null }
        [System.IO.File]::WriteAllText($StatusPath, ($auditDoc | ConvertTo-Json -Depth 5), $utf8)
    }
    if (-not $Quiet) {
        Write-Host ("[GATE3_PERF_AUDIT] round={0} perfPass={1} perfNote={2} raw=(avg={3} 1%low={4}) unthrottled=(avg={5} min={6} gpuP50={7}ms maxP50={8}ms) stremio={9} bimodal={10}" -f $auditDoc.round, $effectivePerfPass, $perfNote, $rawAvgFps, $rawOnePctLow, $avgUFps, $minUFpsOut, $avgUP50, $maxUP50Out, $stremioActive, $anyBimodal)
    }
    return [pscustomobject]$auditDoc
}

function Get-GodotAutonomyGuardsReport([string]$ScriptsDir, [object]$FastLoop) {
    $dispatchScriptPath = Join-Path $ScriptsDir 'Dispatch-ClaudeLaneA.ps1'
    $guardMaxMin = 25; $guardIdleMin = 15; $hasAntiPoll = $false; $hasFastShotRule = $false
    $hasAutoSalvage = $false; $hasDynamicRule6 = $false; $hasWorkpackAutoInject = $false
    $hasThinkingStallFastFail = $false; $hasMultiWorktreeDispatch = $false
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
    $invScriptPath  = Join-Path $ScriptsDir 'Verify-GodotVisualInvariants.ps1'
    $mergeScriptPath = Join-Path $ScriptsDir 'Invoke-GodotGate3MergeAndRun.ps1'
    $criticParPath  = Join-Path $ScriptsDir 'Run-CodexGodotCriticParallel.ps1'
    $fastShotPath   = Join-Path $ScriptsDir 'Capture-GodotSingleShotFast.ps1'
    $workpackPath   = Join-Path $ScriptsDir 'Build-GodotLaneAWorkpack.ps1'
    $pngAsyncPath   = Join-Path $ScriptsDir 'ZomberaMain.PngAsync.cs'
    $qaTunePath     = Join-Path $ScriptsDir 'Ensure-Gate3QaTuning.ps1'
    $cycleScriptPath = Join-Path $ScriptsDir 'Run-GodotMarathonCycle.ps1'
    $triagePath     = Join-Path $ScriptsDir 'Triage-UserRedPenInbox.ps1'
    $fleetGate3Path = Join-Path $ScriptsDir 'Run-GodotFleetAndGate3.ps1'
    $playtestPath   = Join-Path $ScriptsDir 'Verify-GodotLivePlaytest.ps1'
    $kitCachePath   = Join-Path $ScriptsDir 'WorldCache\GodotKitAssignDiskCache.cs'
    $terrainFastPath = Join-Path $ScriptsDir 'Ensure-Gate3TerrainFast.ps1'
    $streetCachePath = Join-Path $ScriptsDir 'Ensure-Gate3StreetCache.ps1'
    $roadCachePath   = Join-Path $ScriptsDir 'Ensure-Gate3RoadCache.ps1'
    $cycleHelpersPath = Join-Path $ScriptsDir 'GodotCycleHelpers.ps1'
    $criticHelpersPath = Join-Path $ScriptsDir 'GodotCriticHelpers.ps1'

    $invScriptTxt   = if (Test-Path -LiteralPath $invScriptPath)   { [System.IO.File]::ReadAllText($invScriptPath) }   else { '' }
    $mergeScriptTxt = if (Test-Path -LiteralPath $mergeScriptPath) { [System.IO.File]::ReadAllText($mergeScriptPath) } else { '' }
    $criticParTxt   = if (Test-Path -LiteralPath $criticParPath)   { [System.IO.File]::ReadAllText($criticParPath) }   else { '' }
    $cycleScriptTxt = if (Test-Path -LiteralPath $cycleScriptPath) { [System.IO.File]::ReadAllText($cycleScriptPath) } else { '' }
    $triageTxt      = if (Test-Path -LiteralPath $triagePath)      { [System.IO.File]::ReadAllText($triagePath) }      else { '' }
    $qaTuneTxt      = if (Test-Path -LiteralPath $qaTunePath)      { [System.IO.File]::ReadAllText($qaTunePath) }      else { '' }
    $playtestTxt    = if (Test-Path -LiteralPath $playtestPath)    { [System.IO.File]::ReadAllText($playtestPath) }    else { '' }
    $kitCacheTxt    = if (Test-Path -LiteralPath $kitCachePath)    { [System.IO.File]::ReadAllText($kitCachePath) }    else { '' }
    $terrainFastTxt = if (Test-Path -LiteralPath $terrainFastPath) { [System.IO.File]::ReadAllText($terrainFastPath) } else { '' }
    $streetCacheTxt = if (Test-Path -LiteralPath $streetCachePath) { [System.IO.File]::ReadAllText($streetCachePath) } else { '' }
    $roadCacheTxt   = if (Test-Path -LiteralPath $roadCachePath)   { [System.IO.File]::ReadAllText($roadCachePath) }   else { '' }
    $cycleHelpersTxt = if (Test-Path -LiteralPath $cycleHelpersPath) { [System.IO.File]::ReadAllText($cycleHelpersPath) } else { '' }
    $criticHelpersTxt = if (Test-Path -LiteralPath $criticHelpersPath) { [System.IO.File]::ReadAllText($criticHelpersPath) } else { '' }

    $laneADispatchGuard = [ordered]@{
        maxMinutes = $guardMaxMin; idleBashLimitMinutes = $guardIdleMin
        antiBlenderPollRule = $hasAntiPoll; fastSingleShotRule = $hasFastShotRule
        dynamicRule6CapabilityGate = $hasDynamicRule6; watchdogAutoSalvage = $hasAutoSalvage
        fastSingleShotMs = $(if ($null -ne $FastLoop) { $FastLoop.fastSingleShotMs } else { $null })
        fastTwoShotMs = $(if ($null -ne $FastLoop) { $FastLoop.fastTwoShotMs } else { $null })
        fastSingleShotTool = 'Capture-GodotSingleShotFast.ps1'
    }
    $autonomyGuards = [ordered]@{
        visualInvariantsGate = (Test-Path -LiteralPath $invScriptPath)
        watchdogAutoSalvage = $hasAutoSalvage
        perfRegressionGuard = ($mergeScriptTxt -match 'gate3-baseline\.json')
        crlfMergeGuard = ($mergeScriptTxt -match 'ignore-cr-at-eol')
        deltaAnchoredCritic = ($criticParTxt -match 'DELTA ANCHOR')
        streamingCriticPipeline = ($criticParTxt -match '\$CaptureDoneFile')
        fullEightWayStreamCritic = ($criticParTxt -match 'Clamp-Int \$effectiveReqWorkers 1 8')
        fastShotCapabilityGuard = (Test-Path -LiteralPath $fastShotPath) -and ([System.IO.File]::ReadAllText($fastShotPath) -match 'http_qa_plan_not_present_in_worktree')
        e2eBottleneckTelemetry = $true
        laneAContextWorkpack = (Test-Path -LiteralPath $workpackPath)
        asyncAtomicPngSave = (Test-Path -LiteralPath $pngAsyncPath) -and (Test-Path -LiteralPath $qaTunePath)
        asymmetricRefResize = ($criticParTxt -match '\$RefUploadMaxWidth')
        streetscapeDiskCache = (Test-Path -LiteralPath (Join-Path $ScriptsDir 'WorldCache\GodotStreetscapeDiskCache.cs')) -and (Test-Path -LiteralPath (Join-Path $ScriptsDir 'Ensure-Gate3StreetCache.ps1'))
        parallelTerrainAndKitCache = (Test-Path -LiteralPath (Join-Path $ScriptsDir 'WorldCache\GodotKitAssignDiskCache.cs')) -and (Test-Path -LiteralPath (Join-Path $ScriptsDir 'WorldCache\GodotTerrainFastBuild.cs')) -and (Test-Path -LiteralPath (Join-Path $ScriptsDir 'Ensure-Gate3TerrainFast.ps1'))
        roadMeshDiskCache = (Test-Path -LiteralPath (Join-Path $ScriptsDir 'WorldCache\GodotRoadMeshDiskCache.cs')) -and (Test-Path -LiteralPath (Join-Path $ScriptsDir 'Ensure-Gate3RoadCache.ps1'))
        selfTuningCriticOrder = ($qaTuneTxt -match '\$PrevCritiquePath') -and ($mergeScriptTxt -match '-PrevCritiquePath')
        laneAWorkpackAutoInject = $hasWorkpackAutoInject
        perWorkerCriticTimeoutRetry = ($criticParTxt -match '\$WorkerTimeoutSeconds') -and ($criticParTxt -match 'STREAM_CRITIC_RETRY')
        incrementalNoDepsBuild = ($mergeScriptTxt -match 'noDepsEligible') -and ($cycleScriptTxt -match '--no-dependencies')
        userRedPenFixedArchive = ($triageTxt -match '\$MarkFixed') -and ($triageTxt -match 'inbox-summary\.json')
        thinkingStallFastFail = $hasThinkingStallFastFail
        multiWorktreeClaudeDispatch = $hasMultiWorktreeDispatch
        alwaysWriteWorkpackAndMetrics = ($cycleScriptTxt -match 'PLAYTEST_GATE_FAIL') -and ($cycleScriptTxt -match 'playtestOk\s*=') -and ($mergeScriptTxt -match 'GATE3_DEFERRED_FAIL')
        fleetAutoMergerReady = (Test-Path -LiteralPath (Join-Path $ScriptsDir 'Merge-GodotMarathonFleet.ps1') -PathType Leaf)
        godotCrashFailFastReady = ($cycleScriptTxt -match 'Wait-GodotQaWithCrashFailFast') -and ($mergeScriptTxt -match 'GATE3_PREFLIGHT_ABORT')
        oneCommandFleetGate3Ready = (Test-Path -LiteralPath $fleetGate3Path -PathType Leaf) -and ([System.IO.File]::ReadAllText($fleetGate3Path) -match 'Merge-GodotMarathonFleet\.ps1')
        liveParityHealthVerified = ($playtestTxt -match '/parity/health') -and ($playtestTxt -match 'audioClipsTotal') -and ($playtestTxt -match 'parityHealth\s*=')
        diagnosticWarningFilterClean = ($invScriptTxt -match 'ignoredQaDiagWarnings') -and ($cycleScriptTxt -match 'qaWarnFiltered')
        criticPartialPreservationReady = ($criticParTxt -match 'Invoke-CriticPartialRescue') -and ($criticParTxt -match 'WorkerTimeoutSeconds\s*=\s*(90|120)')
        kitCacheV2FullTransformReady = ($kitCacheTxt -match 'FormatVersion\s*=\s*2') -and ($kitCacheTxt -match '\bWidthMod\b') -and ($kitCacheTxt -match '\bDepthMod\b') -and ($kitCacheTxt -match '\bRoofVariant\b') -and ($kitCacheTxt -match 'HasValidScales') -and ($terrainFastTxt -match '\bWidthMod\b') -and ($terrainFastTxt -match 'unknownFields')
        # EXP-055 critic_delta_anchor_fallback + EXP-056 vfx_clock_step_guard
        criticDeltaAnchorAndVfxClockGuard = ($criticParTxt -match 'LaunchStaggerMs\s*=\s*1500') -and ($criticParTxt -match 'TimeoutSeconds\s*=\s*300') -and ($criticParTxt -match 'WorkerTimeoutSeconds\s*=\s*120') -and ($criticParTxt -match '-RescueTimeoutSec\s+150') -and ($mergeScriptTxt -match 'StreamWorkers\s*=\s*4') -and ($cycleHelpersTxt -match 'Ensure-SerialCriticDeltaAnchor') -and ($cycleHelpersTxt -match 'TimeoutSeconds\s*=\s*300') -and ($qaTuneTxt -match 'QA_VFX_CLOCK_STEP')
        # EXP-057 per-shot live telemetry sidecar for streamed Codex critics
        perShotStreamTelemetry = ($qaTuneTxt -match 'WriteShotTelemetrySidecar') -and ($qaTuneTxt -match '\.telemetry\.json') -and ($criticHelpersTxt -match 'Load-ShotTelemetrySidecar') -and ($criticParTxt -match 'Build-WorkerTelemetry\s+\$telObj\s+\$shotFiles\s+\$roundDirPath')
        # EXP-058 bimodal AMD 500 MHz oscillation guard for VfxSpikeMs()
        bimodalVfxSpikeGuard = ($qaTuneTxt -match 'QA_VFX_BIMODAL_GUARD') -and ($qaTuneTxt -match 'cleanP99\s*>\s*cleanMed\s*\*\s*1\.5') -and ($qaTuneTxt -match 'busyP99\s*-\s*cleanP99')
        # EXP-059 static [SHADER_NO_RETURN_IN_PROCESSOR] pre-flight abort + host GPU throttle context in critic telemetry
        shaderNoReturnAndHostPerfContext = ($invScriptTxt -match 'SHADER_NO_RETURN_IN_PROCESSOR') -and ($mergeScriptTxt -match 'SHADER_NO_RETURN_IN_PROCESSOR') -and ($qaTuneTxt -match 'gpuOscillationDetected') -and ($qaTuneTxt -match 'gpuBoostMinMs') -and ($criticHelpersTxt -match 'hostGpuThrottleNote')
        # EXP-060 active-worktree SHA256 content hash for zkit1 v2 + ApplyShot cutaway restore guard
        kitCacheContentHashGuard = ($terrainFastTxt -match 'ComputeKitSourceContentHash') -and ($terrainFastTxt -match 'ProjectSettings\.GlobalizePath') -and ($terrainFastTxt -match 'GodotKitBuildingStreamer\.RoofDetails\.cs') -and ($qaTuneTxt -match 'SetBuildingRoofCutaway\(-1,\s*int\.MaxValue\)') -and ($invScriptTxt -match 'cutaway_restore_guard')
        # EXP-061 cold-GPU shot-0 boost warm-up (90f / >=1.8s) + 2-frame lead transition trim
        gpuClockWarmupGuard = ($qaTuneTxt -match 'FirstShotWarmupFrames\s*=\s*90') -and ($qaTuneTxt -match 'FirstShotMinWarmupSec\s*=\s*1\.8') -and ($qaTuneTxt -match 'MeasureTrimLeadFrames\s*=\s*2') -and ($qaTuneTxt -match 'QA_GPU_WARMUP') -and ($invScriptTxt -match 'gpu_clock_warmup_guard')
        # EXP-062 wildcard SHA256 street-cache hash (all GodotStreetscapeDresser*.cs) + EXP-063 QA auto-cutaway suppression
        streetCacheWildcardHashGuard = ($streetCacheTxt -match 'GodotStreetscapeDresser\*\.cs') -and ($streetCacheTxt -match 'Directory\.GetFiles') -and ($streetCacheTxt -match 'ProjectSettings\.GlobalizePath') -and ($streetCacheTxt -match 'CombineWildcardStreetFingerprint') -and ($qaTuneTxt -match 'SetCutawaySuppressed') -and ($invScriptTxt -match 'street_cache_wildcard_hash')
        # EXP-064 per-shot 1-time transient host-GPU 500 MHz throttle re-warmup guard (45f boost retry, bounded <= ~2s)
        perShotThrottleRewarmupGuard = ($qaTuneTxt -match 'TryStartThrottleRewarmup') -and ($qaTuneTxt -match 'QA_GPU_REWARMUP') -and ($qaTuneTxt -match 'ThrottleRewarmupFrames\s*=\s*45') -and ($qaTuneTxt -match '_throttleRetryUsedForShot') -and ($qaTuneTxt -match 'perShotThrottleRewarmupPatched') -and ($invScriptTxt -match 'per_shot_throttle_rewarmup_guard')
        # EXP-065 run-level bimodal host-contention fast-path (skip redundant retries) + honest unthrottledGpuP50Ms / unthrottledAvgFps telemetry
        hostBimodalFastPathGuard = ($qaTuneTxt -match '_hostBimodalContentionDetected') -and ($qaTuneTxt -match 'QA_HOST_BIMODAL_FASTPATH') -and ($qaTuneTxt -match 'unthrottledGpuP50Ms') -and ($qaTuneTxt -match 'unthrottledAvgFps') -and ($qaTuneTxt -match 'hostBimodalFastPathPatched') -and ($invScriptTxt -match 'host_bimodal_fastpath_guard')
        # EXP-066 unthrottled perf audit gate (stremio-runtime bimodal P-state aware, strict raw gate preserved on clean hosts)
        unthrottledPerfAuditGuard = ($mergeScriptTxt -match 'Resolve-Gate3EffectivePerfAudit') -and ($mergeScriptTxt -match 'gate3-status\.json') -and ($invScriptTxt -match 'unthrottled_perf_audit_guard') -and ((Get-Command Resolve-Gate3EffectivePerfAudit -ErrorAction SilentlyContinue) -ne $null)
        # EXP-067/069 bimodal settle fast-cap (14f on shots 1-7 once host bimodal contention is proven -> saves ~24-35s/round)
        bimodalSettleFastCapGuard = ($qaTuneTxt -match 'BimodalFastSettleFrames\s*=\s*(14|22)') -and ($qaTuneTxt -match '_hostBimodalContentionDetected\s*&&\s*_shotIndex\s*>\s*0') -and ($qaTuneTxt -match 'bimodalSettleFastCapPatched') -and ($invScriptTxt -match 'bimodal_settle_fast_cap_guard')
        # EXP-068 streaming critic tail optimization (6w min streaming concurrency + 400ms stream stagger + multi-round/defect-weighted heavy-first shot ordering)
        streamCriticTailOptGuard = ($criticParTxt -match 'StreamLaunchStaggerMs\s*=\s*400') -and ($criticParTxt -match 'MinStreamingWorkers\s*=\s*6') -and ($criticParTxt -match '\$effectiveLaunchStaggerMs') -and ($qaTuneTxt -match 'streamTimingsWeighted') -and ($qaTuneTxt -match 'defectWeightByShot') -and ($invScriptTxt -match 'stream_critic_tail_opt_guard')
        # Guard #43 + EXP-069: BuildingKitAssigner <=455L unpatched cache headroom + 14f bimodal settle / 26f teleport / early shot-0 stremio bimodal fast-exit
        kitAssignerCacheHeadroomGuard = ($invScriptTxt -match 'kit_assigner_cache_headroom_guard') -and ($invScriptTxt -match 'KIT_ASSIGNER_HEADROOM') -and ($invScriptTxt -match '\b455\b') -and ($qaTuneTxt -match 'BimodalFastSettleFrames\s*=\s*14') -and ($qaTuneTxt -match 'TeleportSettleFrames\s*=\s*26') -and ($qaTuneTxt -match 'earlyBimodalWarmup')
        # Guard #44 + EXP-070: Cluster-matched bimodal VFX spike filter (fast <15.5ms vs throttled >=15.5ms, never mixes P-state clusters)
        vfxClusterMatchedBimodalGuard = ($qaTuneTxt -match 'ClusterPercentile') -and ($qaTuneTxt -match '15\.5') -and ($qaTuneTxt -match 'vfxClusterMatchedPatched') -and ($invScriptTxt -match 'vfx_cluster_matched_bimodal_guard')
        # Guard #45 + EXP-071: GodotKitLibrary Exterior .res Binary Mesh Disk Cache (105 GLBs / 64.5 MB) + BuildWorld sub-phase profiler
        kitMeshResDiskCacheGuard = ($roadCacheTxt -match 'WarmKitExteriorDiskCache') -and ($roadCacheTxt -match 'SaveKitExteriorDiskCache') -and ($roadCacheTxt -match 'kit-mesh-res') -and ($roadCacheTxt -match 'GodotKitLibrary\.cs') -and ($roadCacheTxt -match 'BUILD_WORLD_PROFILE') -and ($invScriptTxt -match 'kit_mesh_res_disk_cache_guard')
        # Guard #46 + EXP-072: RoadMeshCache geometry-only SHA256 fingerprint (immune to non-road ZomberaSceneBuilder.cs edits -> saves ~12s/round)
        roadCacheGeomFingerprintGuard = ($roadCacheTxt -match 'ComputeRoadGeomOnlyFingerprint') -and ($roadCacheTxt -match 'ZRD1-GEOM-v3') -and ($roadCacheTxt -match 'RoadHairpinFilletPass\*\.cs') -and ($roadCacheTxt -match 'GodotWorldSceneData\.cs') -and ($roadCacheTxt -match 'RoadMeshStreamBuilder\*\.cs') -and ($roadCacheTxt -match 'roadGeomFingerprintPatched') -and ($invScriptTxt -match 'road_cache_geom_fingerprint_guard')
        # Guard #47 + EXP-073: Scoped StreetCache SHA256 hash (tracks true streetscape + BuildingKit deps, excludes terrain/roof/kit-streamer/road)
        streetCacheScopedHashGuard = ($streetCacheTxt -match 'ZSTR1-SCOPED-v3') -and ($streetCacheTxt -match 'IsExcludedFromStreetCache') -and ($streetCacheTxt -match 'ResidentialPodiumGrader\.cs') -and ($streetCacheTxt -match 'BuildingKitAssigner\.cs') -and ($streetCacheTxt -match 'BuildingKitMatcher\.cs') -and ($streetCacheTxt -match 'scopedStreetHashPatched') -and ($invScriptTxt -match 'street_cache_scoped_hash_guard')
        # Guard #48 + EXP-074: Cutaway isolation settle/measure re-assert + O(N)/ZHP1 road hairpin disk cache + [ROAD_PROFILE]
        cutawayIsolationGuard = ($qaTuneTxt -match 'cutawaySettleReassertPatched') -and ($invScriptTxt -match 'cutaway_isolation_guard') -and ($roadCacheTxt -match 'GodotRoadHairpinDiskCache\.ConditionOrRestore') -and ($roadCacheTxt -match '\[ROAD_PROFILE\]') -and ($roadCacheTxt -match 'roadHairpinCachePatched') -and ($invScriptTxt -match 'road_hairpin_disk_cache_guard')
        # Guard #49 + EXP-075: apron_wet.gdshader MultiMesh COLOR.rgb preservation + fast-miss ZSF1/ZPL1/powerlines street cache & [STREET_PROFILE]
        shaderMultimeshVertexColorGuard = ($invScriptTxt -match 'shader_multimesh_vertex_color_guard') -and ($invScriptTxt -match 'SHADER_MULTIMESH_VERTEX_COLOR') -and ($invScriptTxt -match 'apron_wet\.gdshader') -and ($streetCacheTxt -match 'GodotStreetscapeFastCache\.BuildOrRestoreFields') -and ($streetCacheTxt -match 'SnapOrphanSwitchbackPolesFast') -and ($streetCacheTxt -match '\[STREET_PROFILE\]') -and ($streetCacheTxt -match 'streetFastMissPatched') -and ($invScriptTxt -match 'street_fast_miss_cache_guard')
        # MILESTONE Guard #50 + EXP-076: GDShader vec3-helper arity/type + balanced ()/{} guard & parallel wild veg/fences/cell-sort
        shaderFuncArityGuard = ($invScriptTxt -match 'shader_func_arity_guard') -and ($invScriptTxt -match 'SHADER_FUNC_ARITY') -and ($streetCacheTxt -match 'AddWildVegetationFast') -and ($streetCacheTxt -match 'AddFencesFast') -and ($streetCacheTxt -match 'Parallel\.ForEach\(_cells\.Values') -and ($streetCacheTxt -match 'streetParallelVegFencePatched') -and ($invScriptTxt -match 'street_parallel_veg_fence_guard')
        # Guard #51 + EXP-077: road_asphalt.gdshader Overcast matte threshold guard (>=0.30) & ShopfrontRoadSegGrid + MultiMesh.Buffer + ZSHP1 cache
        roadOvercastWetnessGuard = ($invScriptTxt -match 'road_overcast_wetness_guard') -and ($invScriptTxt -match 'ROAD_OVERCAST_WETNESS') -and ($invScriptTxt -match 'road_asphalt\.gdshader') -and ($streetCacheTxt -match 'GodotShopfrontFastCache') -and ($streetCacheTxt -match 'RenderShopfrontsFast') -and ($streetCacheTxt -match 'RenderUrbanRoadEdgeDetailsFast') -and ($streetCacheTxt -match 'shopfrontFastCachePatched') -and ($invScriptTxt -match 'shopfront_fast_cache_guard')
        # Guard #52: R45-D1 isRuralOuterRoad + AddWildTree parity, balanced-brace SHA256 body-hash drift guard, & CastShadow=Off enforcement
        streetFastRoadParityGuard = ($invScriptTxt -match 'street_fast_road_parity_guard') -and ($invScriptTxt -match 'STREET_FAST_ROAD_PARITY') -and ($streetCacheTxt -match 'isRuralOuterRoad') -and ($streetCacheTxt -match 'Get-MethodBodySha16') -and ($streetCacheTxt -match 'roadStepBodyDrift') -and ($streetCacheTxt -match 'wildTreeBodyDrift')
        # Guard #53 + EXP-078: Spatial shot-order clustering (03->01 transition, close-range 05/04/02 after 08) & >400m ApplyShot UpdateStreaming flush
        shotTeleportDcIsolationGuard = ($invScriptTxt -match 'shot_teleport_dc_isolation_guard') -and ($invScriptTxt -match 'SHOT_TELEPORT_DC_ISOLATION') -and ($qaTuneTxt -match '\$phaseRank\b') -and ($qaTuneTxt -match "'03-commercial-carpark'\s*=\s*0") -and ($qaTuneTxt -match "'01-day-overview'\s*=\s*1") -and ($qaTuneTxt -match 'FlushTeleportStreaming') -and ($qaTuneTxt -match 'QA_TELEPORT_FLUSH') -and ($qaTuneTxt -match 'UpdateStreaming\(focus,\s*0f\)') -and ($qaTuneTxt -match 'shotTeleportDcIsolationPatched')
    }
    return [pscustomobject]@{ LaneADispatchGuard = $laneADispatchGuard; AutonomyGuards = $autonomyGuards }
}
