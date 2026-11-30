<#
.SYNOPSIS
  Fast (< 1s) Gate 3 readiness & 4-lane convergence checker (EXP-008).
  Inspects Track A (wt-godot-claude + live CLI heartbeat), Track B (wt-godot-agy),
  integrated branch delta commits, and latest integrated/gate-3-r* telemetry & critique
  against the Gate 3 Go/No-Go Bar. Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$FactoryRoot = 'A:\Zombera\artifacts\godot-factory',
    [string]$AgyWorktree = 'A:\ZomberaTemp\wt-godot-agy',
    [string]$ClaudeWorktree = 'A:\ZomberaTemp\wt-godot-claude',
    [string]$IntegratedBranch = 'godot/integrated-gate3'
)

$ErrorActionPreference = 'Stop'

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

$latestGateName = ''; $avgFps = $null; $onePctLow = $null; $vfxSpike = $null; $score = $null; $criticals = $null
$perfPass = $false; $visualPass = $false; $gateBar = 'NO_DATA'
$intDir = Join-Path $FactoryRoot 'integrated'
if (Test-Path -LiteralPath $intDir) {
    $gateDir = Get-ChildItem -LiteralPath $intDir -Directory -Filter 'gate-3-r*' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($null -ne $gateDir) {
        $latestGateName = $gateDir.Name
        $telPath = Join-Path $gateDir.FullName 'telemetry.json'
        $critPath = Join-Path $gateDir.FullName 'critique.json'
        if (Test-Path -LiteralPath $telPath) {
            $t = Get-Content -LiteralPath $telPath -Raw | ConvertFrom-Json
            $avgFps = [math]::Round([double]$t.avgFps, 1)
            $onePctLow = [math]::Round([double]$t.onePctLowFps, 1)
            $vfxSpike = if ($null -ne $t.vfxSpikeMs) { [math]::Round([double]$t.vfxSpikeMs, 2) } else { 0.0 }
            $perfPass = ($avgFps -ge 60.0 -and $onePctLow -ge 45.0 -and $vfxSpike -le 2.5)
        }
        if (Test-Path -LiteralPath $critPath) {
            $c = Get-Content -LiteralPath $critPath -Raw | ConvertFrom-Json
            $score = [double]$c.overallScore
            $defs = if ($null -ne $c.defects) { @($c.defects) } else { @() }
            $criticals = @($defs | Where-Object { $_.severity -eq 'critical' }).Count
            $visualPass = ($score -ge 85.0 -and $criticals -eq 0)
        }
        $gateBar = if ($perfPass -and $visualPass) { 'GATE PASS' } elseif ($perfPass) { 'PERF PASS / VISUAL HOLD' } else { 'HOLD' }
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
        round = $latestGateName; avgFps = $avgFps; onePctLow = $onePctLow; vfxSpikeMs = $vfxSpike
        score = $score; criticals = $criticals; perfPass = $perfPass; visualPass = $visualPass
        gatePass = ($perfPass -and $visualPass); gateBar = $gateBar
    }
} | ConvertTo-Json -Compress -Depth 5
