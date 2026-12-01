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
    [switch]$DryRun,
    [switch]$SkipCritic,
    [switch]$ForceSmoke,
    [switch]$FullWorldPlaytest,
    [switch]$KeepIntegratedBranch
)

$ErrorActionPreference = 'Stop'
$spike = Split-Path -Parent $PSScriptRoot
$wt = Split-Path -Parent (Split-Path -Parent $spike)
$factoryRoot = 'A:\Zombera\artifacts\godot-factory'
$outDir = Join-Path $factoryRoot "integrated\$RoundTag"
$integratedBranch = 'godot/integrated-gate3'

function Invoke-Git([string[]]$GitArgs) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        return (& git @GitArgs 2>&1)
    } finally {
        $ErrorActionPreference = $prev
    }
}

function Resolve-Sha([string]$Ref) {
    $out = Invoke-Git @('-C', $wt, 'rev-parse', '--short', $Ref)
    if ($LASTEXITCODE -ne 0) { throw "Failed to resolve git ref '$Ref' in $wt" }
    return ([string]($out | Select-Object -First 1)).Trim()
}

# 1. Verify no uncommitted edits in tools/godot-spike/scripts/
$dirtyScripts = @(Invoke-Git @('-C', $wt, 'status', '--porcelain', '--', 'tools/godot-spike/scripts/') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$claudeSha = Resolve-Sha $ClaudeRef
$agySha = Resolve-Sha $AgyRef

$effectiveFrames = if ($FastVisualFrames -gt 0) { $FastVisualFrames } else { $BenchmarkFrames }
$skipSmokeEffective = (-not $ForceSmoke -and $Gate -ge 3)
$fastPlaytestEffective = (-not $FullWorldPlaytest -and $Gate -ge 3)

$cycleParams = [ordered]@{
    Tag = $RoundTag
    Lane = 'integrated'
    OutDir = $outDir
    QaSuite = $true
    FlatQaOut = $true
    VerifyPlaytest = $true
    AutoIngestCritique = $true
    Gate = $Gate
    BenchmarkFrames = $effectiveFrames
}
if ($skipSmokeEffective) { $cycleParams.SkipSmoke = $true }
if ($ForceSmoke) { $cycleParams.ForceSmoke = $true }
if ($fastPlaytestEffective) { $cycleParams.FastPlaytest = $true }
if (-not $SkipCritic) { $cycleParams.RunCritic = $true }

if ($DryRun) {
    [ordered]@{
        ok = $true
        dryRun = $true
        roundTag = $RoundTag
        worktree = $wt
        agyRef = $AgyRef; agySha = $agySha
        claudeRef = $ClaudeRef; claudeSha = $claudeSha
        integratedBranch = $integratedBranch
        outDir = $outDir
        dirtyScriptCount = $dirtyScripts.Count
        dirtyScripts = @($dirtyScripts)
        readyToRun = ($dirtyScripts.Count -eq 0)
        benchmarkFrames = $effectiveFrames
        fastVisualFrames = $FastVisualFrames
        skipSmoke = $skipSmokeEffective
        forceSmoke = [bool]$ForceSmoke
        fastPlaytest = $fastPlaytestEffective
        smokeMode = $(if ($skipSmokeEffective) { 'inline-qa-verified' } else { 'standalone-headless' })
        skipCritic = [bool]$SkipCritic
        keepIntegratedBranch = [bool]$KeepIntegratedBranch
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
    if ($txt -notlike '*editable_chunk_rects*') {
        $uniAnchor = 'uniform float wetness : hint_range(0.0, 1.0) = 0.0;'
        $fragAnchor = 'void fragment() {'
        if ($txt -notlike "*$uniAnchor*" -or $txt -notlike "*$fragAnchor*") { return $false }
        $txt = $txt.Replace($uniAnchor, "$uniAnchor`nuniform vec4 editable_chunk_rects[8];`nuniform int editable_chunk_count = 0;")
        $cutout = "$fragAnchor`n`tfor (int i = 0; i < editable_chunk_count; i++) {`n`t`tvec4 r = editable_chunk_rects[i];`n`t`tif (v_world_pos.x >= r.x && v_world_pos.x <= r.z && v_world_pos.z >= r.y && v_world_pos.z <= r.w) { discard; }`n`t}"
        $txt = $txt.Replace($fragAnchor, $cutout)
        [System.IO.File]::WriteAllText($full, $txt, (New-Object System.Text.UTF8Encoding($false)))
    }
    $null = Invoke-Git @('-C', $WorktreeDir, 'add', '--', $rel)
    return ($LASTEXITCODE -eq 0)
}

function Ensure-CriticRoundDirSupport([string]$WorktreeDir) {
    $rel = 'tools/godot-spike/scripts/Run-CodexGodotCritic.ps1'
    $full = Join-Path $WorktreeDir ($rel -replace '/', '\')
    if (-not (Test-Path -LiteralPath $full)) { return }
    $rawTxt = [System.IO.File]::ReadAllText($full)
    if ($rawTxt -match '\[string\]\$RoundDir\b') { return }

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
    $null = Invoke-Git @('-C', $WorktreeDir, 'add', '--', $rel)
    $null = Invoke-Git @('-C', $WorktreeDir, 'commit', '-m', 'chore(godot-qa): support -RoundDir in Run-CodexGodotCritic.ps1 for integrated gate')
}

Write-Host "[GATE3_MERGE] Plan: $integratedBranch = $AgyRef ($agySha) + $ClaudeRef ($claudeSha) -> $outDir"
$switched = $false
try {
    $mergeSw = [System.Diagnostics.Stopwatch]::StartNew()
    $null = Invoke-Git @('-C', $wt, 'checkout', '-B', $integratedBranch, $AgyRef)
    if ($LASTEXITCODE -ne 0) { throw "git checkout -B $integratedBranch $AgyRef failed" }
    $switched = $true

    $mergeOut = Invoke-Git @('-C', $wt, 'merge', $ClaudeRef, '--no-edit')
    if ($LASTEXITCODE -ne 0) {
        $conflicts = @(Invoke-Git @('-C', $wt, 'diff', '--name-only', '--diff-filter=U') | ForEach-Object { ([string]$_).Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        $allowed = @('tools/godot-spike/scripts/ZomberaWorldLocator.cs', 'tools/godot-spike/shaders/terrain_splat.gdshader')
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
    }

    Ensure-CriticRoundDirSupport $wt
    $mergeSw.Stop()
    Write-Host "[GATE3_MERGE_TIME] mergeMs=$($mergeSw.ElapsedMilliseconds)"
    $global:LASTEXITCODE = 0
    $cycleScript = Join-Path $PSScriptRoot 'Run-GodotMarathonCycle.ps1'
    & $cycleScript @cycleParams
    if ($null -ne $LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "Run-GodotMarathonCycle.ps1 failed with exit code $LASTEXITCODE" }
} finally {
    if ($switched -and -not $KeepIntegratedBranch) {
        $null = Invoke-Git @('-C', $wt, 'checkout', $AgyRef)
    }
}

$readyScript = Join-Path $PSScriptRoot 'Check-GodotGateReadiness.ps1'
if (Test-Path -LiteralPath $readyScript) {
    & $readyScript -PrintShotTable
}
