<#
.SYNOPSIS
  Fast (< 1s) Gate 3 readiness, 4-lane convergence, and per-shot perf regression checker (EXP-008 / EXP-012).
  Inspects Track A (wt-godot-claude + live CLI heartbeat), Track B (wt-godot-agy),
  integrated branch delta commits, and latest integrated/gate-3-r* telemetry & critique
  against the Gate 3 Go/No-Go Bar (overall + per-shot). Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$FactoryRoot = 'A:\Zombera\artifacts\godot-factory',
    [string]$AgyWorktree = 'A:\ZomberaTemp\wt-godot-agy',
    [string]$ClaudeWorktree = 'A:\ZomberaTemp\wt-godot-claude',
    [string]$IntegratedBranch = 'godot/integrated-gate3',
    [switch]$PrintShotTable
)

$ErrorActionPreference = 'Stop'
$BestAvgFps = 120.7; $BestOnePctLow = 102.9; $BestVfxMs = 0.50

function Get-GitSha([string]$Repo, [string]$Ref = 'HEAD') {
    if (-not (Test-Path -LiteralPath $Repo)) { return '' }
    $out = & git -C $Repo rev-parse --short $Ref 2>$null
    if ($LASTEXITCODE -ne 0) { return '' }
    return ([string]($out | Select-Object -First 1)).Trim()
}

function Get-UnmergedCount([string]$Repo, [string]$BaseRef, [string]$HeadRef = 'HEAD') {
    if ([string]::IsNullOrWhiteSpace($BaseRef) -or -not (Test-Path -LiteralPath $Repo)) { return 0 }
    $out = & git -C $Repo rev-list --count "$BaseRef..$HeadRef" 2>$null
    if ($LASTEXITCODE -ne 0) { return 0 }
    $val = 0
    if ([int]::TryParse(([string]($out | Select-Object -First 1)).Trim(), [ref]$val)) { return $val }
    return 0
}

function Fmt-Delta([double]$Val, [double]$Base, [string]$Unit = '') {
    $d = [math]::Round($Val - $Base, 2)
    $sign = if ($d -ge 0) { '+' } else { '' }
    return "$sign$d$Unit vs $Base$Unit best"
}

$claudeSha = Get-GitSha $ClaudeWorktree 'HEAD'
$agySha = Get-GitSha $AgyWorktree 'HEAD'
$integratedSha = Get-GitSha $AgyWorktree $IntegratedBranch
$claudeAhead = if ($integratedSha -ne '') { Get-UnmergedCount $ClaudeWorktree $integratedSha 'HEAD' } else { 0 }
$agyAhead = if ($integratedSha -ne '') { Get-UnmergedCount $AgyWorktree $IntegratedBranch 'HEAD' } else { 0 }
$claudeDirty = 0
if (Test-Path -LiteralPath $ClaudeWorktree) {
    $claudeDirty = @(& git -C $ClaudeWorktree status --short 2>$null | Where-Object { $_ -notmatch '^\?\? tools/(offline-world/simhost|orch-hub/src/.+/bin)/' }).Count
}

$liveInfo = $null
$cliRunsDir = Join-Path $FactoryRoot 'claude\cli-runs'
if (Test-Path -LiteralPath $cliRunsDir) {
    $latestLive = Get-ChildItem -LiteralPath $cliRunsDir -Filter '*-live.txt' -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -ne $latestLive) {
        $text = Get-Content -LiteralPath $latestLive.FullName -Raw -ErrorAction SilentlyContinue
        $text = if ($null -ne $text) { $text.Trim() } else { '' }
        $ageSec = [int][math]::Round(((Get-Date) - $latestLive.LastWriteTime).TotalSeconds)
        $liveInfo = [ordered]@{ file = $latestLive.Name; ageSec = $ageSec; active = (($text -notmatch 'type=exited') -and ($ageSec -lt 900)); line = $text }
    }
}

$latestGateName = ''; $avgFps = $null; $onePctLow = $null; $vfxSpike = $null; $p95Sim = $null; $score = $null; $criticals = $null
$perfPass = $false; $visualPass = $false; $gateBar = 'NO_DATA'
$perfBreaches = New-Object System.Collections.ArrayList
$offendingShots = New-Object System.Collections.ArrayList
$shotRows = New-Object System.Collections.ArrayList

$intDir = Join-Path $FactoryRoot 'integrated'
if (Test-Path -LiteralPath $intDir) {
    $gateDir = Get-ChildItem -LiteralPath $intDir -Directory -Filter 'gate-3-r*' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -ne $gateDir) {
        $latestGateName = $gateDir.Name
        $telPath = Join-Path $gateDir.FullName 'telemetry.json'
        $critPath = Join-Path $gateDir.FullName 'critique.json'
        $t = $null; $c = $null; $scoreByImg = @{}; $defsByImg = @{}
        if (Test-Path -LiteralPath $critPath) {
            $c = Get-Content -LiteralPath $critPath -Raw | ConvertFrom-Json
            $score = [double]$c.overallScore
            $defs = if ($null -ne $c.defects) { @($c.defects) } else { @() }
            $criticals = @($defs | Where-Object { $_.severity -eq 'critical' }).Count
            $visualPass = ($score -ge 85.0 -and $criticals -eq 0)
            foreach ($ss in @($c.shotScores)) { if ($null -ne $ss.image) { $scoreByImg[[string]$ss.image] = $ss.score } }
            foreach ($df in $defs) {
                if ($null -ne $df.image) {
                    if (-not $defsByImg.ContainsKey([string]$df.image)) { $defsByImg[[string]$df.image] = New-Object System.Collections.ArrayList }
                    [void]$defsByImg[[string]$df.image].Add($df)
                }
            }
        }
        if (Test-Path -LiteralPath $telPath) {
            $t = Get-Content -LiteralPath $telPath -Raw | ConvertFrom-Json
            $avgFps = [math]::Round([double]$t.avgFps, 1)
            $onePctLow = [math]::Round([double]$t.onePctLowFps, 1)
            $vfxSpike = if ($null -ne $t.vfxSpikeMs) { [math]::Round([double]$t.vfxSpikeMs, 2) } else { 0.0 }
            $p95Sim = if ($null -ne $t.p95SimStepMs) { [math]::Round([double]$t.p95SimStepMs, 2) } else { 0.0 }
            if ($avgFps -lt 60.0) { [void]$perfBreaches.Add("avgFps=$avgFps (<60; $(Fmt-Delta $avgFps $BestAvgFps ' FPS'))") }
            if ($onePctLow -lt 45.0) { [void]$perfBreaches.Add("onePctLow=$onePctLow (<45; $(Fmt-Delta $onePctLow $BestOnePctLow ' FPS'))") }
            if ($vfxSpike -gt 2.5) { [void]$perfBreaches.Add("vfxSpike=${vfxSpike}ms (>2.5ms; $(Fmt-Delta $vfxSpike $BestVfxMs 'ms'))") }
            if ($p95Sim -gt 2.0) { [void]$perfBreaches.Add("p95Sim=${p95Sim}ms (>2.0ms)") }

            foreach ($sh in @($t.shots)) {
                $fKey = if ($null -ne $sh.file) { [string]$sh.file } else { "$($sh.name).png" }
                $sAvg = [math]::Round([double]$sh.avgFps, 1)
                $sLow = [math]::Round([double]$sh.onePctLowFps, 1)
                $sGpu = if ($null -ne $sh.gpuP99Ms) { [math]::Round([double]$sh.gpuP99Ms, 2) } else { 0.0 }
                $sVfx = if ($null -ne $sh.vfxSpikeMs) { [math]::Round([double]$sh.vfxSpikeMs, 2) } else { 0.0 }
                $reasons = New-Object System.Collections.ArrayList
                if ($sAvg -lt 60.0) { [void]$reasons.Add("avg=$sAvg") }
                if ($sLow -lt 45.0) { [void]$reasons.Add("1%low=$sLow") }
                if ($sGpu -gt 16.6) { [void]$reasons.Add("gpuP99=${sGpu}ms") }
                if ($sVfx -gt 2.5) { [void]$reasons.Add("vfx=${sVfx}ms") }
                if ($reasons.Count -gt 0) { [void]$offendingShots.Add("${fKey}($($reasons -join ','))") }

                $sSc = if ($scoreByImg.ContainsKey($fKey)) { $scoreByImg[$fKey] } else { $null }
                $nC = 0; $nM = 0; $topDef = '-'
                if ($defsByImg.ContainsKey($fKey)) {
                    $dArr = @($defsByImg[$fKey].ToArray())
                    $nC = @($dArr | Where-Object { $_.severity -eq 'critical' }).Count
                    $nM = @($dArr | Where-Object { $_.severity -eq 'major' }).Count
                    $topObj = $dArr | Sort-Object @{ Expression = { if ($_.severity -eq 'critical') { 0 } elseif ($_.severity -eq 'major') { 1 } else { 2 } } } | Select-Object -First 1
                    if ($null -ne $topObj) { $topDef = "[$($topObj.severity.ToUpper())] $($topObj.title)" }
                }
                [void]$shotRows.Add([ordered]@{ file = $fKey; score = $sSc; avgFps = $sAvg; onePctLow = $sLow; gpuP99Ms = $sGpu; vfxSpikeMs = $sVfx; crit = $nC; maj = $nM; perfFail = ($reasons.Count -gt 0); topDefect = $topDef })
            }
            $perfPass = ($perfBreaches.Count -eq 0 -and $offendingShots.Count -eq 0)
        }
        $gateBar = if ($perfPass -and $visualPass) { 'GATE PASS' } elseif ($perfPass) { 'PERF PASS / VISUAL HOLD' } else { 'HOLD' }
    }
}

$perfRegLine = ''
if ($latestGateName -ne '' -and ($perfBreaches.Count -gt 0 -or $offendingShots.Count -gt 0)) {
    $deltaTxt = "deltas[avg=$(Fmt-Delta $avgFps $BestAvgFps ' FPS'), 1%low=$(Fmt-Delta $onePctLow $BestOnePctLow ' FPS'), vfx=$(Fmt-Delta $vfxSpike $BestVfxMs 'ms')]"
    $perfRegLine = "[PERF_REGRESSION] $latestGateName | overall=$($perfBreaches -join '; ') | shots=$($offendingShots -join '; ') | $deltaTxt"
}

if ($PrintShotTable -and $latestGateName -ne '') {
    if ($perfRegLine -ne '') { Write-Host $perfRegLine } else { Write-Host "[PERF_OK] $latestGateName | avg=$avgFps FPS, 1%low=$onePctLow FPS, vfx=${vfxSpike}ms, p95Sim=${p95Sim}ms" }
    Write-Host "| Shot | Score | Avg FPS | 1% Low | GPU p99 | VFX Spike | Crit/Maj | Top Defect |"
    Write-Host "|---|---:|---:|---:|---:|---:|---:|---|"
    foreach ($sr in $shotRows) {
        $scS = if ($null -ne $sr.score) { "$($sr.score)/100" } else { '-' }
        $flg = if ($sr.crit -gt 0 -and $sr.perfFail) { '[CRIT+PERF]' } elseif ($sr.crit -gt 0) { '[CRIT]' } elseif ($sr.perfFail) { '[PERF]' } else { '[OK]' }
        Write-Host "| $flg $($sr.file) | $scS | $($sr.avgFps) | $($sr.onePctLow) | $($sr.gpuP99Ms)ms | $($sr.vfxSpikeMs)ms | $($sr.crit)/$($sr.maj) | $($sr.topDefect) |"
    }
}

[ordered]@{
    ok = $true
    tsUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    branches = [ordered]@{
        claudeHead = $claudeSha; claudeDirty = $claudeDirty; claudeUnmergedCommits = $claudeAhead
        agyHead = $agySha; agyUnmergedCommits = $agyAhead
        integratedBranch = $IntegratedBranch; integratedHead = $integratedSha
        mergePending = ($claudeAhead -gt 0 -or $agyAhead -gt 0)
    }
    claudeLive = $liveInfo
    latestGate3 = [ordered]@{
        round = $latestGateName; avgFps = $avgFps; onePctLow = $onePctLow; vfxSpikeMs = $vfxSpike; p95SimStepMs = $p95Sim
        score = $score; criticals = $criticals; perfPass = $perfPass; visualPass = $visualPass
        gatePass = ($perfPass -and $visualPass); gateBar = $gateBar
        perfRegression = ($perfBreaches.Count -gt 0 -or $offendingShots.Count -gt 0)
        perfRegressions = @($perfBreaches.ToArray())
        offendingShots = @($offendingShots.ToArray())
        perfRegressionSummary = $perfRegLine
    }
} | ConvertTo-Json -Compress -Depth 5
