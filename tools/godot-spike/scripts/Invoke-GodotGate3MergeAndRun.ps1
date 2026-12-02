<#
.SYNOPSIS
  One-command Gate 3 R2+ merge, benchmark, live playtest verification, and readiness pipeline (EXP-009).
  Merges Track A (godot/claude-world-gfx) onto Track B (godot/agy-sim-gameplay) on branch
  godot/integrated-gate3, auto-resolves the known ZomberaWorldLocator.cs dual-path check if
  sole conflict, runs Run-GodotMarathonCycle.ps1, restores the branch, and prints readiness JSON.
#>
[CmdletBinding()]
param(
    [string]$RoundTag = "gate-3-r2",
    [string]$ClaudeRef = "godot/claude-world-gfx",
    [string]$AgyRef = "godot/agy-sim-gameplay",
    [int]$BenchmarkFrames = 120,
    [int]$FastVisualFrames = 0,
    [int]$Gate = 3,
    [int]$StreamWorkers = 4,
    [switch]$DryRun,
    [switch]$SkipCritic,
    [switch]$ForceSmoke,
    [switch]$FullWorldPlaytest,
    [switch]$KeepIntegratedBranch
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'GodotCycleHelpers.ps1'); . (Join-Path $PSScriptRoot 'GodotBottleneckHelpers.ps1')
$spike = Split-Path -Parent $PSScriptRoot
$wt = Split-Path -Parent (Split-Path -Parent $spike)
$factoryRoot = 'A:\Zombera\artifacts\godot-factory'
$outDir = Join-Path $factoryRoot "integrated\$RoundTag"
$integratedBranch = 'godot/integrated-gate3'

function Invoke-Git([string[]]$GitArgs) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $fastArgs = @('-c', 'core.autocrlf=false', '-c', 'core.fscache=true') + $GitArgs
        return (& git @fastArgs 2>&1)
    } finally {
        $ErrorActionPreference = $prev
    }
}

function Resolve-Sha([string]$Ref) {
    $out = Invoke-Git @('-C', $wt, 'rev-parse', '--short', $Ref)
    if ($LASTEXITCODE -ne 0) { throw "Failed to resolve git ref '$Ref' in $wt" }
    return ([string]($out | Select-Object -First 1)).Trim()
}

function Inspect-DirtyScripts([string]$RepoDir, [switch]$AutoCleanCrlf) {
    $porcelain = @(Invoke-Git @('-C', $RepoDir, 'status', '--porcelain', '--', 'tools/godot-spike/scripts/') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($porcelain.Count -eq 0) { return [pscustomobject]@{ RealDirty = @(); CrlfOnly = @() } }
    $realDiffSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($d in @(Invoke-Git @('-C', $RepoDir, 'diff', '--ignore-cr-at-eol', '--name-only', '--', 'tools/godot-spike/scripts/'))) {
        $t = ([string]$d).Trim(); if ($t -ne '') { [void]$realDiffSet.Add($t) }
    }
    $realDirty = New-Object System.Collections.ArrayList
    $crlfOnly = New-Object System.Collections.ArrayList
    foreach ($line in $porcelain) {
        $xy = if ($line.Length -ge 2) { $line.Substring(0, 2) } else { '??' }
        $rel = if ($line.Length -gt 3) { $line.Substring(3).Trim().Trim('"') } else { $line.Trim() }
        if ($xy -eq '??' -or $xy[0] -ne ' ') {
            [void]$realDirty.Add($line)
        } elseif ($realDiffSet.Contains($rel)) {
            [void]$realDirty.Add($line)
        } else {
            [void]$crlfOnly.Add($rel)
        }
    }
    if ($AutoCleanCrlf -and $crlfOnly.Count -gt 0) {
        foreach ($cf in $crlfOnly) { $null = Invoke-Git @('-C', $RepoDir, 'checkout', '--', $cf) }
        Write-Host "[GATE3_MERGE] Auto-cleaned $($crlfOnly.Count) CRLF-only file(s): $($crlfOnly -join ', ')"
    }
    return [pscustomobject]@{ RealDirty = @($realDirty.ToArray()); CrlfOnly = @($crlfOnly.ToArray()) }
}

# 1. Verify no real uncommitted edits in tools/godot-spike/scripts/ (ignore/auto-clean pure CRLF flips)
$dirtyInspect = Inspect-DirtyScripts $wt -AutoCleanCrlf:(-not $DryRun)
$dirtyScripts = @($dirtyInspect.RealDirty)
$crlfOnlyScripts = @($dirtyInspect.CrlfOnly)
$claudeSha = Resolve-Sha $ClaudeRef
$agySha = Resolve-Sha $AgyRef

$effectiveFrames = if ($FastVisualFrames -gt 0) { $FastVisualFrames } else { $BenchmarkFrames }
$skipSmokeEffective = (-not $ForceSmoke -and $Gate -ge 3)
$fastPlaytestEffective = (-not $FullWorldPlaytest -and $Gate -ge 3)
$streamWorkersEffective = if ($StreamWorkers -gt 0) { $StreamWorkers } else { 4 }
$noDepsEligible = (Get-UpstreamLibsState $wt).DllsUpToDate
$intRoot = Join-Path $factoryRoot 'integrated'
$curRoundNum = if ($RoundTag -match '(\d+)$') { [int]$Matches[1] } else { [int]::MaxValue }
$prevCritiquePath = ''
if (Test-Path -LiteralPath $intRoot) {
    $prevCand = @(Get-ChildItem -LiteralPath $intRoot -Directory -Filter 'gate-3-r*' -ErrorAction SilentlyContinue |
        ForEach-Object { $cp = Join-Path $_.FullName 'critique.json'; if (Test-Path -LiteralPath $cp -PathType Leaf) { $n = if ($_.Name -match '(\d+)$') { [int]$Matches[1] } else { 0 }; [pscustomobject]@{ N = $n; Name = $_.Name; Path = $cp } } } |
        Where-Object { $_.Name -ne $RoundTag -and $_.N -lt $curRoundNum } | Sort-Object N -Descending | Select-Object -First 1)
    if ($prevCand.Count -gt 0) { $prevCritiquePath = $prevCand[0].Path }
}
$prevRoundDir = if ($prevCritiquePath -ne '') { Split-Path -Parent $prevCritiquePath } else { '' }

$cycleParams = [ordered]@{
    Tag = $RoundTag; Lane = 'integrated'; OutDir = $outDir; QaSuite = $true; FlatQaOut = $true
    VerifyPlaytest = $true; AutoIngestCritique = $true; Gate = $Gate; BenchmarkFrames = $effectiveFrames
    StreamWorkers = $streamWorkersEffective
}
if ($prevRoundDir -ne '') { $cycleParams.PrevRoundDir = $prevRoundDir }
if ($noDepsEligible) { $cycleParams.NoDependencies = $true }
if ($skipSmokeEffective) { $cycleParams.SkipSmoke = $true }
if ($ForceSmoke) { $cycleParams.ForceSmoke = $true }
if ($fastPlaytestEffective) { $cycleParams.FastPlaytest = $true }
if (-not $SkipCritic) { $cycleParams.RunCritic = $true }

if ($DryRun) {
    [ordered]@{
        ok = $true; dryRun = $true; roundTag = $RoundTag; worktree = $wt
        agyRef = $AgyRef; agySha = $agySha; claudeRef = $ClaudeRef; claudeSha = $claudeSha
        integratedBranch = $integratedBranch; outDir = $outDir
        dirtyScriptCount = $dirtyScripts.Count; dirtyScripts = @($dirtyScripts)
        crlfOnlyCount = $crlfOnlyScripts.Count; crlfOnlyScripts = @($crlfOnlyScripts)
        readyToRun = ($dirtyScripts.Count -eq 0); benchmarkFrames = $effectiveFrames; fastVisualFrames = $FastVisualFrames
        streamWorkers = $streamWorkersEffective; noDepsEligible = $noDepsEligible; skipSmoke = $skipSmokeEffective; forceSmoke = [bool]$ForceSmoke; fastPlaytest = $fastPlaytestEffective
        smokeMode = $(if ($skipSmokeEffective) { 'inline-qa-verified' } else { 'standalone-headless' })
        skipCritic = [bool]$SkipCritic; keepIntegratedBranch = [bool]$KeepIntegratedBranch; prevCritiquePath = $prevCritiquePath
    } | ConvertTo-Json -Compress -Depth 4
    exit 0
}

if ($dirtyScripts.Count -gt 0) {
    throw "Refusing merge: $wt has $($dirtyScripts.Count) uncommitted change(s) under tools/godot-spike/scripts/: $($dirtyScripts -join '; ')"
}

function Resolve-WorldLocatorConflict([string]$WorktreeDir) {
    # AGY branch ZomberaWorldLocator.cs includes both G15 standalone DataDir/CacheDir AND wb-par-seed-1 default.
    $rel = 'tools/godot-spike/scripts/ZomberaWorldLocator.cs'
    $null = Invoke-Git @('-C', $WorktreeDir, 'checkout', '--ours', '--', $rel)
    if ($LASTEXITCODE -ne 0) { return $false }
    $null = Invoke-Git @('-C', $WorktreeDir, 'add', '--', $rel)
    return ($LASTEXITCODE -eq 0)
}

function Resolve-TerrainSplatConflict([string]$WorktreeDir) {
    # Take Track A (Claude) terrain_splat.gdshader and preserve G8's editable_chunk_rects discard cutout.
    $rel = 'tools/godot-spike/shaders/terrain_splat.gdshader'
    $null = Invoke-Git @('-C', $WorktreeDir, 'checkout', '--theirs', '--', $rel)
    if ($LASTEXITCODE -ne 0) { return $false }
    $full = Join-Path $WorktreeDir ($rel -replace '/', '\')
    $txt = [System.IO.File]::ReadAllText($full)
    $origTxt = $txt
    if ($txt -notlike '*editable_chunk_rects*') {
        $uniAnchor = 'uniform float wetness : hint_range(0.0, 1.0) = 0.0;'
        $fragAnchor = 'void fragment() {'
        if ($txt -notlike "*$uniAnchor*" -or $txt -notlike "*$fragAnchor*") { return $false }
        $txt = $txt.Replace($uniAnchor, "$uniAnchor`nuniform vec4 editable_chunk_rects[8];`nuniform int editable_chunk_count = 0;")
        $cutout = "$fragAnchor`n`tfor (int i = 0; i < editable_chunk_count; i++) {`n`t`tvec4 r = editable_chunk_rects[i];`n`t`tif (v_world_pos.x >= r.x && v_world_pos.x <= r.z && v_world_pos.z >= r.y && v_world_pos.z <= r.w) { discard; }`n`t}"
        $txt = $txt.Replace($fragAnchor, $cutout)
    }
    # EXP-054 self-retiring guard: Track A ebd7d7c22 alpine band (65..145m + raw linear vec3(0.24..0.28))
    # hit 72% of inhabited wb-par-seed-1 lots (Y=108..138m) and blew them out to chalk-white; lift to true
    # peaks (250..420m) with IEC linear dark colors until Track A fixes shaders/terrain_splat.gdshader upstream.
    if ($txt.Contains('smoothstep(65.0, 145.0, v_world_pos.y)')) {
        $txt = $txt.Replace('smoothstep(65.0, 145.0, v_world_pos.y)', 'smoothstep(250.0, 420.0, v_world_pos.y)')
        $txt = $txt.Replace('vec3(0.14, 0.20, 0.13)', 'vec3(0.017, 0.033, 0.015)')
        $txt = $txt.Replace('vec3(0.24, 0.25, 0.28)', 'vec3(0.047, 0.051, 0.065)')
    }
    if ($txt -ne $origTxt) { [System.IO.File]::WriteAllText($full, $txt, (New-Object System.Text.UTF8Encoding($false))) }
    $null = Invoke-Git @('-C', $WorktreeDir, 'add', '--', $rel)
    return ($LASTEXITCODE -eq 0)
}

function Ensure-CriticRoundDirSupport([string]$WorktreeDir) {
    $rel = 'tools/godot-spike/scripts/Run-CodexGodotCritic.ps1'
    $full = Join-Path $WorktreeDir ($rel -replace '/', '\')
    if (-not (Test-Path -LiteralPath $full)) { return }
    $rawTxt = [System.IO.File]::ReadAllText($full)
    if ($rawTxt -match '\[string\]\$RoundDir\b') { $null = Ensure-SerialCriticDeltaAnchor $full; return }

    $norm = $rawTxt.Replace("`r`n", "`n")
    $paramRegex = '(\[int\]\$Round\s*=\s*0,)'
    $blockRegex = '(?s)if\s*\(\$Round\s*-le\s*0\)\s*\{.*?\}\s*\$roundDir\s*=\s*Join-Path[^\r\n]+'
    if (-not [regex]::IsMatch($norm, $paramRegex) -or -not [regex]::IsMatch($norm, $blockRegex)) {
        throw "Ensure-CriticRoundDirSupport: expected patterns not found in $full"
    }

    $newBlock = @'
if (-not [string]::IsNullOrWhiteSpace($RoundDir)) {
    $roundDir = $RoundDir
} else {
    if ($Round -le 0) {
        $Round = Get-ChildItem -LiteralPath $factory -Directory -Filter 'round-*' |
            ForEach-Object { [int]($_.Name -replace '^round-', '') } | Sort-Object -Descending | Select-Object -First 1
    }
    $roundDir = Join-Path $factory ('round-{0:D2}' -f $Round)
}
'@.Replace("`r`n", "`n").TrimEnd()

    $patched = [regex]::Replace($norm, $paramRegex, "`$1`n    [string]`$`$RoundDir = '',", 1)
    $patched = [regex]::Replace($patched, $blockRegex, $newBlock.Replace('$', '$$'), 1).Replace("`n", "`r`n")
    [System.IO.File]::WriteAllText($full, $patched, (New-Object System.Text.UTF8Encoding($false)))

    if (-not (Get-Command -Name $full).Parameters.ContainsKey('RoundDir')) {
        throw "Ensure-CriticRoundDirSupport: -RoundDir verification FAILED after patching $full"
    }
    $null = Ensure-SerialCriticDeltaAnchor $full
}

Write-Host "[GATE3_MERGE] Plan: $integratedBranch = $AgyRef ($agySha) + $ClaudeRef ($claudeSha) -> $outDir"
$switched = $false
try {
    $mergeSw = [System.Diagnostics.Stopwatch]::StartNew()
    $stepSw = [System.Diagnostics.Stopwatch]::StartNew()
    $null = Invoke-Git @('-C', $wt, 'checkout', '-B', $integratedBranch, $AgyRef)
    if ($LASTEXITCODE -ne 0) { throw "git checkout -B $integratedBranch $AgyRef failed" }
    $switched = $true
    $checkoutMs = [int]$stepSw.ElapsedMilliseconds

    $stepSw.Restart()
    $mergeOut = Invoke-Git @('-C', $wt, 'merge', $ClaudeRef, '--no-edit')
    $mergeExit = $LASTEXITCODE
    $mergeCmdMs = [int]$stepSw.ElapsedMilliseconds
    $resolveMs = 0
    if ($mergeExit -ne 0) {
        $stepSw.Restart()
        $conflicts = @(Invoke-Git @('-C', $wt, 'diff', '--name-only', '--diff-filter=U') | ForEach-Object { ([string]$_).Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        $allowed = @('tools/godot-spike/scripts/ZomberaWorldLocator.cs', 'tools/godot-spike/shaders/terrain_splat.gdshader', 'tools/godot-spike/scripts/ZomberaEntityRenderer.cs', 'tools/godot-spike/scripts/ZomberaCameraController.cs')
        $unknown = @($conflicts | Where-Object { $allowed -notcontains $_ })
        if ($conflicts.Count -gt 0 -and $unknown.Count -eq 0) {
            $okAll = $true
            foreach ($c in $conflicts) {
                if ($c -eq 'tools/godot-spike/scripts/ZomberaWorldLocator.cs') {
                    Write-Host "[GATE3_MERGE] Auto-resolving ZomberaWorldLocator.cs (G15 standalone + wb-par-seed-1)..."
                    if (-not (Resolve-WorldLocatorConflict $wt)) { $okAll = $false }
                } elseif ($c -eq 'tools/godot-spike/shaders/terrain_splat.gdshader') {
                    Write-Host "[GATE3_MERGE] Auto-resolving terrain_splat.gdshader (Track A shader + G8 editable_chunk_rects cutout)..."
                    if (-not (Resolve-TerrainSplatConflict $wt)) { $okAll = $false }
                } elseif ($c -eq 'tools/godot-spike/scripts/ZomberaEntityRenderer.cs' -or $c -eq 'tools/godot-spike/scripts/ZomberaCameraController.cs') {
                    Write-Host "[GATE3_MERGE] Auto-resolving $c (Track B strict superset)..."
                    $null = Invoke-Git @('-C', $wt, 'checkout', '--ours', '--', $c); $null = Invoke-Git @('-C', $wt, 'add', $c)
                    if ($LASTEXITCODE -ne 0) { $okAll = $false }
                }
            }
            if ($okAll) {
                $null = Invoke-Git @('-C', $wt, 'commit', '--no-edit')
                $okAll = ($LASTEXITCODE -eq 0)
            }
            if (-not $okAll) {
                $null = Invoke-Git @('-C', $wt, 'merge', '--abort')
                throw "Failed to auto-resolve known conflict(s): $($conflicts -join ', '); merge aborted."
            }
        } else {
            $null = Invoke-Git @('-C', $wt, 'merge', '--abort')
            throw "Unexpected merge conflict(s): $($conflicts -join ', '); merge aborted."
        }
        $resolveMs = [int]$stepSw.ElapsedMilliseconds
    }

    $stepSw.Restart()
    Ensure-CriticRoundDirSupport $wt
    # EXP-040: ALWAYS pass -NoCommit to ephemeral tuners (fixes 71.5s -KeepIntegratedBranch tuneMs spike!)
    foreach ($tuner in @(
        @{ Tag = 'GATE3_QA_TUNE';      File = 'Ensure-Gate3QaTuning.ps1' },
        @{ Tag = 'GATE3_STREET_CACHE'; File = 'Ensure-Gate3StreetCache.ps1' },
        @{ Tag = 'GATE3_TERRAIN_FAST'; File = 'Ensure-Gate3TerrainFast.ps1' },
        @{ Tag = 'GATE3_ROAD_CACHE';   File = 'Ensure-Gate3RoadCache.ps1' }
    )) {
        $tPath = Join-Path $PSScriptRoot $tuner.File
        if (Test-Path -LiteralPath $tPath) {
            $tOut = if ($tuner.File -eq 'Ensure-Gate3QaTuning.ps1' -and $prevCritiquePath -ne '') {
                (& $tPath -WorktreeDir $wt -PrevCritiquePath $prevCritiquePath -NoCommit | Out-String).Trim()
            } else {
                (& $tPath -WorktreeDir $wt -NoCommit | Out-String).Trim()
            }
            Write-Host "[$($tuner.Tag)] $tOut"
        }
    }
    $tuneMs = [int]$stepSw.ElapsedMilliseconds
    $mergeSw.Stop()
    Write-Host "[GATE3_MERGE_TIME] mergeMs=$($mergeSw.ElapsedMilliseconds) checkoutMs=$checkoutMs mergeCmdMs=$mergeCmdMs resolveMs=$resolveMs tuneMs=$tuneMs"
    # EXP-049/059: Pre-flight hard abort on fatal static invariants ([SIGN_ATLAS_*] / [SHADER_NO_RETURN_IN_PROCESSOR]) BEFORE build or GPU!
    $invScript = Join-Path $PSScriptRoot 'Verify-GodotVisualInvariants.ps1'
    if (Test-Path -LiteralPath $invScript -PathType Leaf) {
        $invRaw = (& $invScript -Worktree $wt | Out-String)
        $invIdx = $invRaw.IndexOf('{')
        $invObj = if ($invIdx -ge 0) { try { $invRaw.Substring($invIdx) | ConvertFrom-Json } catch { $null } } else { $null }
        if ($null -ne $invObj -and $null -ne $invObj.failures) {
            $fatalInv = @($invObj.failures | Where-Object { [string]$_ -match '^\[(SIGN_ATLAS_BOUNDS|SIGN_ATLAS_GLYPHS|SHADER_NO_RETURN_IN_PROCESSOR)\]' })
            if ($fatalInv.Count -gt 0) {
                $fMsg = "[GATE3_PREFLIGHT_ABORT] Fatal crash-level static invariant(s) detected before build/GPU ($($fatalInv.Count)): $($fatalInv -join ' | ')"
                Write-Host $fMsg
                throw $fMsg
            }
        }
    }
    $priorityScript = Join-Path $PSScriptRoot 'Set-GodotContenderPriority.ps1'
    $priorityLowered = $false
    if (Test-Path -LiteralPath $priorityScript) {
        try {
            $pOut = & $priorityScript
            $priorityLowered = $true
            Write-Host "[CONTENDER_PRIORITY] $pOut"
        } catch {
            Write-Warning "Set-GodotContenderPriority failed: $($_.Exception.Message)"
        }
    }
    $global:LASTEXITCODE = 0
    if ((Get-UpstreamLibsState $wt).DllsUpToDate) { $cycleParams.NoDependencies = $true } else { $cycleParams.Remove('NoDependencies') }
    $cycleScript = Join-Path $PSScriptRoot 'Run-GodotMarathonCycle.ps1'
    $cycleFailure = $null
    try {
        & $cycleScript @cycleParams
        if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) { $cycleFailure = "Run-GodotMarathonCycle.ps1 failed with exit code $LASTEXITCODE" }
    } catch {
        $cycleFailure = $_.Exception.Message
    }
    if ($null -ne $cycleFailure -and -not ((Test-Path -LiteralPath (Join-Path $outDir 'critique.json')) -and (Test-Path -LiteralPath (Join-Path $outDir 'telemetry.json')))) {
        throw $cycleFailure
    }
    if ($null -ne $cycleFailure) {
        Write-Host "[GATE3_DEFERRED_FAIL] Cycle reported '$cycleFailure' AFTER critique+telemetry landed; finalizing readiness/workpack/baseline first..."
    }
} finally {
    if ($priorityLowered -and (Test-Path -LiteralPath $priorityScript)) {
        try {
            $pRestore = & $priorityScript -Restore
            Write-Host "[CONTENDER_PRIORITY] $pRestore"
        } catch {}
    }
    if ($switched -and -not $KeepIntegratedBranch) {
        $genScPartial = Join-Path $wt 'tools\godot-spike\scripts\World\GodotStreetscapeDresser.DiskCache.cs'
        if (Test-Path -LiteralPath $genScPartial) { Remove-Item -LiteralPath $genScPartial -Force -ErrorAction SilentlyContinue }
        $null = Invoke-Git @('-C', $wt, 'checkout', '--', 'tools/godot-spike/scripts/Qa/', 'tools/godot-spike/scripts/World/GodotStreetscapeDresser.cs', 'tools/godot-spike/scripts/World/BuildingKitAssigner.cs', 'tools/godot-spike/scripts/World/GodotLotGrader.cs', 'tools/godot-spike/scripts/World/GodotTerrainAndWaterBuilder.cs', 'tools/godot-spike/scripts/ZomberaSceneBuilder.cs', 'tools/godot-spike/scripts/Run-CodexGodotCritic.ps1')
        $null = Invoke-Git @('-C', $wt, 'checkout', $AgyRef)
    } elseif ($switched -and $KeepIntegratedBranch) {
        # EXP-043: Commit ephemeral post-QA tuning snapshot on godot/integrated-gate3 (0 dirty tracked files on exit!)
        $postMod = @(Invoke-Git @('-C', $wt, 'status', '--porcelain', '--', 'tools/godot-spike/scripts/') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        if ($postMod.Count -gt 0) {
            $null = Invoke-Git @('-C', $wt, 'add', '--', 'tools/godot-spike/scripts/')
            $null = Invoke-Git @('-C', $wt, 'commit', '--no-verify', '-m', "chore(godot-qa): ephemeral Gate 3 tuning snapshot ($RoundTag)")
            if ($LASTEXITCODE -ne 0) {
                $genScPartial = Join-Path $wt 'tools\godot-spike\scripts\World\GodotStreetscapeDresser.DiskCache.cs'
                if (Test-Path -LiteralPath $genScPartial) { Remove-Item -LiteralPath $genScPartial -Force -ErrorAction SilentlyContinue }
                $null = Invoke-Git @('-C', $wt, 'checkout', '--', 'tools/godot-spike/scripts/')
            }
            Write-Host "[GATE3_KEEP_BRANCH] Clean tree on $integratedBranch (0 dirty tracked files)"
        }
    }
}

$readyScript = Join-Path $PSScriptRoot 'Check-GodotGateReadiness.ps1'
$readyObj = $null
if (Test-Path -LiteralPath $readyScript) {
    $readyLines = @(& $readyScript -PrintShotTable)
    foreach ($rl in $readyLines) { Write-Host $rl }
    $jsonLine = @($readyLines | Where-Object { ([string]$_).Trim().StartsWith('{') } | Select-Object -Last 1)
    if ($jsonLine.Count -gt 0) { try { $readyObj = ($jsonLine[0] | ConvertFrom-Json) } catch {} }
}

# EXP-032 Upgrade #3: Perf-Regression Hold, gate3-baseline.json tracking, & auto-next-brief.md generation
if ($null -ne $readyObj -and $null -ne $readyObj.latestGate3) {
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $g3 = $readyObj.latestGate3
    $basePath = Join-Path $factoryRoot 'gate3-baseline.json'
    $autoBriefDir = Join-Path $factoryRoot 'claude\dispatches'
    $autoBriefPath = Join-Path $autoBriefDir 'auto-next-brief.md'
    New-Item -ItemType Directory -Force -Path $autoBriefDir | Out-Null

    $prevBase = $null
    if (Test-Path -LiteralPath $basePath) { try { $prevBase = [System.IO.File]::ReadAllText($basePath) | ConvertFrom-Json } catch {} }
    $lastGoodRound = if ($null -ne $prevBase -and $null -ne $prevBase.lastGoodGate3Round) { [string]$prevBase.lastGoodGate3Round } else { '' }
    $lastGoodSha   = if ($null -ne $prevBase -and $null -ne $prevBase.lastGoodGate3Sha)   { [string]$prevBase.lastGoodGate3Sha }   else { '' }
    $perfAudit = Resolve-Gate3EffectivePerfAudit -RoundDir $outDir -LatestGate3 $g3 -StatusPath (Join-Path $factoryRoot 'gate3-status.json')
    $perfReg = (-not [bool]$perfAudit.perfPass)
    $scoreNum = if ($null -ne $g3.score) { [double]$g3.score } else { 0.0 }
    $nowIso = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    $roundWorkpackPath = Join-Path $outDir 'lane-a-workpack.md'
    $wpScript = Join-Path $PSScriptRoot 'Build-GodotLaneAWorkpack.ps1'
    if (-not (Test-Path -LiteralPath $roundWorkpackPath) -and (Test-Path -LiteralPath $wpScript) -and (Test-Path -LiteralPath (Join-Path $outDir 'critique.json'))) {
        try {
            $wpRaw0 = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $wpScript -RoundDir $outDir -OutPath $roundWorkpackPath | Out-String).Trim()
            if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $roundWorkpackPath)) { Write-Host "[AUTO_WORKPACK] Backfilled $roundWorkpackPath" }
        } catch { Write-Host "[AUTO_WORKPACK_WARN] $($_.Exception.Message)" }
    }

    if (-not $perfReg -and $null -eq $cycleFailure) {
        $lastGoodRound = $RoundTag; $lastGoodSha = $claudeSha
        $baseDoc = [ordered]@{
            schema = 'zombera-godot-gate3-baseline/1'; updatedUtc = $nowIso
            promoted = $true; perfRegression = $false; perfNote = $perfAudit.perfNote
            lastGoodGate3Round = $lastGoodRound; lastGoodGate3Sha = $lastGoodSha
            lastAttemptedRound = $RoundTag; agySha = $agySha
            avgFps = $g3.avgFps; onePctLow = $g3.onePctLow; unthrottledAvgFps = $perfAudit.unthrottledAvgFps; unthrottledGpuP50Ms = $perfAudit.unthrottledGpuP50Ms; score = $g3.score; gateBar = $(if ([bool]$g3.visualPass) { 'GATE PASS' } else { 'PERF PASS / VISUAL HOLD' })
        }
        [System.IO.File]::WriteAllText($basePath, ($baseDoc | ConvertTo-Json -Depth 4), $utf8NoBom)
        Write-Host "[GATE3_BASELINE] Promoted $RoundTag (claude=$claudeSha rawAvg=$($g3.avgFps) raw1%low=$($g3.onePctLow) unthrottledAvg=$($perfAudit.unthrottledAvgFps) uP50=$($perfAudit.unthrottledGpuP50Ms)ms perfNote=$($perfAudit.perfNote) score=$($g3.score))"

        if ($scoreNum -lt 95.0) {
            $wpBuilt = $false
            if (Test-Path -LiteralPath $roundWorkpackPath) {
                Copy-Item -LiteralPath $roundWorkpackPath -Destination $autoBriefPath -Force
                $wpBuilt = $true
                Write-Host "[AUTO_NEXT_BRIEF] Promoted EXP-047 durable workpack -> $autoBriefPath"
            } elseif (Test-Path -LiteralPath $wpScript) {
                try {
                    $wpRaw = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $wpScript -RoundDir $outDir -OutPath $autoBriefPath | Out-String).Trim()
                    $wpIdx = $wpRaw.IndexOf('{')
                    $wpObj = if ($wpIdx -ge 0) { $wpRaw.Substring($wpIdx) | ConvertFrom-Json } else { $null }
                    if ($LASTEXITCODE -eq 0 -and $null -ne $wpObj -and $wpObj.ok -and (Test-Path -LiteralPath $autoBriefPath)) {
                        $wpBuilt = $true
                        Copy-Item -LiteralPath $autoBriefPath -Destination (Join-Path $outDir 'lane-a-workpack.md') -Force
                        Write-Host "[AUTO_NEXT_BRIEF] Built EXP-035 Lane A workpack -> $autoBriefPath (lines=$($wpObj.lineCount) defects=$($wpObj.defectCount) owners=$($wpObj.ownerFileCount) invFail=$($wpObj.invariantFailures))"
                    }
                } catch {
                    Write-Host "[AUTO_NEXT_BRIEF_WARN] Workpack builder fallback: $($_.Exception.Message)"
                }
            }
            if (-not $wpBuilt) {
                $critPath = Join-Path $outDir 'critique.json'
                $weakTxt = '- Inspect weakest shots from latest Gate 3 critique.'
                if (Test-Path -LiteralPath $critPath) {
                    $cr = [System.IO.File]::ReadAllText($critPath) | ConvertFrom-Json
                    $w2 = @($cr.shotScores | Sort-Object score | Select-Object -First 2)
                    if ($w2.Count -gt 0) {
                        $weakTxt = ($w2 | ForEach-Object { "- **$($_.image)** ($($_.score)/100): $($_.verdict)" }) -join "`n"
                    }
                }
                $blTxt = '- Check artifacts/godot-factory/backlog.json for open Track A P0/P1 defects.'
                $blPath = Join-Path $factoryRoot 'backlog.json'
                if (Test-Path -LiteralPath $blPath) {
                    $bl = [System.IO.File]::ReadAllText($blPath) | ConvertFrom-Json
                    $topOpen = @($bl.items | Where-Object { $_.status -notin @('done', 'closed') -and ([string]$_.lane -like '*a-*' -or [string]$_.lane -like '*world*') } | Select-Object -First 3)
                    if ($topOpen.Count -gt 0) {
                        $blTxt = ($topOpen | ForEach-Object { "- [$($_.priority)] **$($_.id)**: $($_.title)" }) -join "`n"
                    }
                }
                $visBrief = @"
# Auto-Generated Next Visual Polish Brief (After $RoundTag — Score $($g3.score)/100, Perf PASS)
Generated: $nowIso | Last Good Baseline: $lastGoodRound ($lastGoodSha)

## Focus on the 2 Weakest Shots First
$weakTxt

## Top Open Track A Backlog Items
$blTxt

## Verification Workflow
1. Use Capture-GodotQaSuite.ps1 -NoBuild -Frames 15 -OutDir <dir> (or Capture-GodotSingleShotFast.ps1 if /qa/plan exists) to iterate visually.
2. Run Verify-GodotVisualInvariants.ps1 -Worktree A:\ZomberaTemp\wt-godot-claude before committing.
3. Commit cleanly on godot/claude-world-gfx and let Invoke-GodotGate3MergeAndRun.ps1 measure official Gate 3 perf.
"@
                [System.IO.File]::WriteAllText($autoBriefPath, $visBrief, $utf8NoBom)
                Write-Host "[AUTO_NEXT_BRIEF] Wrote fallback 2-shot visual brief -> $autoBriefPath"
            }
        }
    } elseif ($perfReg) {
        $baseDoc = [ordered]@{
            schema = 'zombera-godot-gate3-baseline/1'; updatedUtc = $nowIso
            promoted = $false; perfRegression = $true; playtestFailed = ($null -ne $cycleFailure)
            lastGoodGate3Round = $lastGoodRound; lastGoodGate3Sha = $lastGoodSha
            lastAttemptedRound = $RoundTag; attemptedClaudeSha = $claudeSha; agySha = $agySha
            avgFps = $g3.avgFps; onePctLow = $g3.onePctLow; unthrottledAvgFps = $perfAudit.unthrottledAvgFps; unthrottledGpuP50Ms = $perfAudit.unthrottledGpuP50Ms; perfNote = $perfAudit.perfNote; score = $g3.score
            offendingShots = @($g3.offendingShots); perfRegressionSummary = [string]$g3.perfRegressionSummary
        }
        [System.IO.File]::WriteAllText($basePath, ($baseDoc | ConvertTo-Json -Depth 4), $utf8NoBom)
        $diffStat = if ($lastGoodSha -ne '') { (Invoke-Git @('-C', $wt, 'diff', '--stat', "$lastGoodSha..$ClaudeRef")) -join "`n" } else { '(no prior baseline SHA recorded yet)' }
        $perfBrief = @"
# P0 PERF REGRESSION HOLD — Fix Before Any Visual Polish ($RoundTag NOT PROMOTED)
Generated: $nowIso | Preserved Last Good Baseline: $lastGoodRound ($lastGoodSha) | Regressed SHA: $claudeSha

## Regression Summary
$($g3.perfRegressionSummary)

## Offending Shots
$(($g3.offendingShots | ForEach-Object { "- $_" }) -join "`n")

## Diff Since Last Good Baseline ($lastGoodSha..$claudeSha)
``````
$diffStat
``````

## Required Action
1. Diagnose and revert/optimize the perf-regressing change (check OmniLight cap <= 6, shader texture/loop cost, and draw-call spikes).
2. Run `Verify-GodotVisualInvariants.ps1 -Worktree A:\ZomberaTemp\wt-godot-claude` and `Capture-GodotSingleShotFast.ps1` on the offending shot(s).
3. Commit cleanly on `godot/claude-world-gfx` for immediate Gate 3 re-verification.
"@
        [System.IO.File]::WriteAllText($autoBriefPath, $perfBrief, $utf8NoBom)
        Write-Host "[GATE3_HOLD] PERF_REGRESSION detected! Preserved lastGood=$lastGoodRound ($lastGoodSha); wrote P0 fix brief -> $autoBriefPath (workpack preserved at $roundWorkpackPath)"
    } else {
        $baseDoc = [ordered]@{
            schema = 'zombera-godot-gate3-baseline/1'; updatedUtc = $nowIso
            promoted = $false; perfRegression = $false; playtestFailed = $true
            lastGoodGate3Round = $lastGoodRound; lastGoodGate3Sha = $lastGoodSha
            lastAttemptedRound = $RoundTag; attemptedClaudeSha = $claudeSha; agySha = $agySha
            avgFps = $g3.avgFps; onePctLow = $g3.onePctLow; unthrottledAvgFps = $perfAudit.unthrottledAvgFps; unthrottledGpuP50Ms = $perfAudit.unthrottledGpuP50Ms; perfNote = $perfAudit.perfNote; score = $g3.score
            playtestError = [string]$cycleFailure
        }
        [System.IO.File]::WriteAllText($basePath, ($baseDoc | ConvertTo-Json -Depth 4), $utf8NoBom)
        if (Test-Path -LiteralPath $roundWorkpackPath) { Copy-Item -LiteralPath $roundWorkpackPath -Destination $autoBriefPath -Force }
        Write-Host "[GATE3_HOLD] Playtest gate failed on $RoundTag; preserved lastGood=$lastGoodRound ($lastGoodSha) and durable workpack -> $roundWorkpackPath"
    }
}
if ($null -ne $cycleFailure) { throw $cycleFailure }
