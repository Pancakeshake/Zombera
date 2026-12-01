<#
.SYNOPSIS
  One-Command Unattended Fleet-to-Gate3 Marathon Cycle Orchestrator (EXP-050).
  Executes the full autonomous delivery loop:
    1. Merge-GodotMarathonFleet.ps1 -CheckoutTargetBranch -SyncWorktrees (merges ready clean lanes,
       verifies guardrails + dotnet build --no-dependencies + headless parity smoke, syncs idle worktrees).
    2. Invoke-GodotGate3MergeAndRun.ps1 -RoundTag $RoundTag -Gate 3 (includes [GATE3_PREFLIGHT_ABORT],
       10s Godot crash fail-fast, O(N) DensestCluster, 6w streaming critic, durable lane-a-workpack.md).
    3. Evaluates overallScore vs TargetScore (95) & criticalCount == 0 and emits a concise summary JSON.
  Supports -DryRun for 100% zero-GPU pre-flight verification. Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$RoundTag,
    [string]$WorktreesRoot = 'A:\ZomberaTemp',
    [string]$TargetWorktree = 'A:\ZomberaTemp\wt-godot-agy',
    [string]$TargetBranch = 'godot/agy-sim-gameplay',
    [string]$ClaudeRef = 'godot/claude-world-gfx',
    [int]$Gate = 3,
    [int]$BenchmarkFrames = 120,
    [int]$StreamWorkers = 6,
    [double]$TargetScore = 95.0,
    [switch]$DryRun,
    [switch]$SkipFleetMerge,
    [switch]$SkipCritic,
    [switch]$KeepIntegratedBranch
)

$ErrorActionPreference = 'Stop'
$totalSw = [System.Diagnostics.Stopwatch]::StartNew()
$factoryRoot = 'A:\Zombera\artifacts\godot-factory'
$roundDir = Join-Path $factoryRoot "integrated\$RoundTag"

function Extract-LastJsonObject([string]$Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    $lines = @($Text -split "`r?`n")
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        $t = $lines[$i].Trim()
        if ($t.StartsWith('{') -and $t.EndsWith('}')) {
            try { return ($t | ConvertFrom-Json) } catch {}
        }
    }
    $idx = $Text.LastIndexOf('{')
    if ($idx -ge 0) {
        try { return ($Text.Substring($idx) | ConvertFrom-Json) } catch {}
    }
    return $null
}

function Read-Gate3RoundMetrics([string]$Dir, [double]$Target) {
    $critPath = Join-Path $Dir 'critique.json'
    $telPath  = Join-Path $Dir 'telemetry.json'
    $wpPath   = Join-Path $Dir 'lane-a-workpack.md'
    $score = $null; $critCount = $null; $totalDefects = 0; $avgFps = $null; $low1Fps = $null
    if (Test-Path -LiteralPath $critPath -PathType Leaf) {
        try {
            $c = [System.IO.File]::ReadAllText($critPath) | ConvertFrom-Json
            if ($null -ne $c.overallScore) { $score = [double]$c.overallScore }
            $critCount = 0
            $allDefects = New-Object System.Collections.ArrayList
            foreach ($d in @($c.defects)) { if ($null -ne $d) { [void]$allDefects.Add($d) } }
            if ($allDefects.Count -eq 0) {
                foreach ($s in @($c.shotScores)) { foreach ($d in @($s.defects)) { if ($null -ne $d) { [void]$allDefects.Add($d) } } }
            }
            foreach ($d in $allDefects) {
                $totalDefects++
                $sev = ([string]$d.severity).ToLowerInvariant()
                if ($sev -eq 'critical' -or $sev -eq 'p0' -or $sev -eq 'blocker') { $critCount++ }
            }
        } catch {}
    }
    if (Test-Path -LiteralPath $telPath -PathType Leaf) {
        try {
            $t = [System.IO.File]::ReadAllText($telPath) | ConvertFrom-Json
            if ($null -ne $t.avgFps) { $avgFps = [math]::Round([double]$t.avgFps, 1) }
            if ($null -ne $t.onePctLowFps) { $low1Fps = [math]::Round([double]$t.onePctLowFps, 1) }
        } catch {}
    }
    $targetMet = ($null -ne $score -and $score -ge $Target -and $null -ne $critCount -and $critCount -eq 0)
    $deltaToTarget = if ($null -ne $score) { [math]::Round($Target - $score, 1) } else { $null }
    return [ordered]@{
        roundDir = $Dir; critiquePresent = (Test-Path -LiteralPath $critPath -PathType Leaf)
        workpackPresent = (Test-Path -LiteralPath $wpPath -PathType Leaf); workpackPath = $wpPath
        overallScore = $score; targetScore = $Target; deltaToTarget = $deltaToTarget
        criticalCount = $critCount; totalDefects = $totalDefects
        avgFps = $avgFps; onePctLowFps = $low1Fps; targetMet = $targetMet
    }
}

# 1. Fleet Merge & Worktree Sync
$fleetScript = Join-Path $PSScriptRoot 'Merge-GodotMarathonFleet.ps1'
if (-not (Test-Path -LiteralPath $fleetScript -PathType Leaf)) {
    throw "Merge-GodotMarathonFleet.ps1 not found: $fleetScript"
}
$fleetObj = $null; $fleetMs = 0; $fleetOk = $true
if (-not $SkipFleetMerge) {
    $fSw = [System.Diagnostics.Stopwatch]::StartNew()
    $fParams = @{ WorktreesRoot = $WorktreesRoot; TargetWorktree = $TargetWorktree; TargetBranch = $TargetBranch }
    if ($DryRun) { $fParams.DryRun = $true } else { $fParams.CheckoutTargetBranch = $true; $fParams.SyncWorktrees = $true }
    $global:LASTEXITCODE = 0
    $fRaw = (& $fleetScript @fParams | Out-String).Trim()
    $fExit = if ($null -eq $LASTEXITCODE) { 0 } else { [int]$LASTEXITCODE }
    $fSw.Stop(); $fleetMs = [int]$fSw.ElapsedMilliseconds
    $fleetParsed = Extract-LastJsonObject $fRaw
    $fleetOk = ($fExit -eq 0 -and $null -ne $fleetParsed -and [bool]$fleetParsed.ok)
    if ($null -ne $fleetParsed) {
        $fleetObj = [ordered]@{
            ok = $fleetOk; elapsedMs = $fleetMs; targetShaBefore = $fleetParsed.targetShaBefore
            targetShaAfter = $fleetParsed.targetShaAfter; targetBranchCheckedOut = $fleetParsed.targetBranchCheckedOut
            readyCount = $fleetParsed.readyCount; readyLanes = @($fleetParsed.readyLanes)
            mergedCount = $fleetParsed.mergedCount; mergedLanes = @($fleetParsed.mergedLanes)
            conflictCount = $fleetParsed.conflictCount; syncedCount = $fleetParsed.syncedCount
            overlapCount = $fleetParsed.overlapCount; blockedReason = $fleetParsed.blockedReason
            smoke = $fleetParsed.smoke
        }
    } else {
        $fleetObj = [ordered]@{ ok = $false; elapsedMs = $fleetMs; error = "Unparseable fleet output (exit=$fExit)" }
    }
    if (-not $fleetOk -and -not $DryRun) {
        throw "Fleet merge failed before Gate 3: $($fleetObj | ConvertTo-Json -Compress)"
    }
}

# 2. Gate 3 Integrated Merge + Benchmark + Critic + Playtest
$targetGate3 = Join-Path $TargetWorktree 'tools\godot-spike\scripts\Invoke-GodotGate3MergeAndRun.ps1'
$gate3Script = if (-not $DryRun -and (Test-Path -LiteralPath $targetGate3 -PathType Leaf)) { $targetGate3 } else { Join-Path $PSScriptRoot 'Invoke-GodotGate3MergeAndRun.ps1' }
if (-not (Test-Path -LiteralPath $gate3Script -PathType Leaf)) {
    throw "Invoke-GodotGate3MergeAndRun.ps1 not found: $gate3Script"
}
$g3Sw = [System.Diagnostics.Stopwatch]::StartNew()
$g3Params = @{
    RoundTag = $RoundTag; ClaudeRef = $ClaudeRef; AgyRef = $TargetBranch
    Gate = $Gate; BenchmarkFrames = $BenchmarkFrames; StreamWorkers = $StreamWorkers
}
if ($DryRun) { $g3Params.DryRun = $true }
if ($SkipCritic) { $g3Params.SkipCritic = $true }
if ($KeepIntegratedBranch) { $g3Params.KeepIntegratedBranch = $true }

$gate3Ok = $true; $gate3Err = ''; $gate3DryObj = $null
$global:LASTEXITCODE = 0
try {
    if ($DryRun) {
        $g3Raw = (& $gate3Script @g3Params | Out-String).Trim()
        $gate3DryObj = Extract-LastJsonObject $g3Raw
        $gate3Ok = ($LASTEXITCODE -eq 0 -and $null -ne $gate3DryObj -and [bool]$gate3DryObj.ok)
    } else {
        & $gate3Script @g3Params
        if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) { $gate3Ok = $false; $gate3Err = "Invoke-GodotGate3MergeAndRun exited with $LASTEXITCODE" }
    }
} catch {
    $gate3Ok = $false; $gate3Err = $_.Exception.Message
}
$g3Sw.Stop()

# 3. Evaluate Score vs Target (95) & criticalCount == 0
$evalDir = $roundDir
$evalRoundTag = $RoundTag
if ($DryRun -and -not (Test-Path -LiteralPath (Join-Path $roundDir 'critique.json')) -and $null -ne $gate3DryObj -and -not [string]::IsNullOrWhiteSpace([string]$gate3DryObj.prevCritiquePath)) {
    $evalDir = Split-Path -Parent ([string]$gate3DryObj.prevCritiquePath)
    $evalRoundTag = Split-Path -Leaf $evalDir
}
$metrics = Read-Gate3RoundMetrics $evalDir $TargetScore
$allOk = ($fleetOk -and $gate3Ok)
$nextAction = if ($DryRun) {
    "DryRun verified (readyLanes=$($fleetObj.readyCount), prevBaseline=$evalRoundTag score=$($metrics.overallScore)/$TargetScore crit=$($metrics.criticalCount)); remove -DryRun for live Gate 3."
} elseif (-not $gate3Ok) {
    "Gate 3 failed ($gate3Err); inspect $roundDir and lane-a-workpack.md."
} elseif ($metrics.targetMet) {
    "TARGET_REACHED: $RoundTag hit $($metrics.overallScore)/100 (>= $TargetScore) with 0 critical defects!"
} else {
    "Dispatch next Lane A polish round using $($metrics.workpackPath) (score=$($metrics.overallScore)/$TargetScore, crit=$($metrics.criticalCount))."
}

$totalSw.Stop()
$summary = [ordered]@{
    schema = 'zombera-godot-fleet-and-gate3/1'
    ok = $allOk; dryRun = [bool]$DryRun; roundTag = $RoundTag; evaluatedRound = $evalRoundTag
    elapsedMs = [int]$totalSw.ElapsedMilliseconds
    fleet = $fleetObj
    gate3 = [ordered]@{
        ok = $gate3Ok; elapsedMs = [int]$g3Sw.ElapsedMilliseconds; error = $gate3Err
        script = $gate3Script; dryRunPreview = $gate3DryObj
    }
    scorecard = $metrics
    nextAction = $nextAction
}
$summary | ConvertTo-Json -Depth 6 -Compress
if (-not $allOk) { exit 1 }
