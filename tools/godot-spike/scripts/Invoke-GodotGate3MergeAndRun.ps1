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
    $rel = 'tools/godot-spike/scripts/ZomberaWorldLocator.cs'
    $null = Invoke-Git @('-C', $WorktreeDir, 'checkout', '--theirs', '--', $rel)
    if ($LASTEXITCODE -ne 0) { return $false }
    $full = Join-Path $WorktreeDir ($rel -replace '/', '\')
    $txt = [System.IO.File]::ReadAllText($full)
    $target = 'Directory.Exists(Path.Combine(dir.FullName, "artifacts", "offline-world"))'
    if ($txt -notlike "*$target*") { return $false }
    $dual = '(Directory.Exists(Path.Combine(dir.FullName, "artifacts", "orch", "gamesim-assets")) && Directory.Exists(Path.Combine(dir.FullName, "artifacts", "offline-world")))'
    $txt = $txt.Replace($target, $dual)
    [System.IO.File]::WriteAllText($full, $txt, (New-Object System.Text.UTF8Encoding($false)))
    $null = Invoke-Git @('-C', $WorktreeDir, 'add', '--', $rel)
    if ($LASTEXITCODE -ne 0) { return $false }
    $null = Invoke-Git @('-C', $WorktreeDir, 'commit', '--no-edit')
    return ($LASTEXITCODE -eq 0)
}

function Ensure-CriticRoundDirSupport([string]$WorktreeDir) {
    $rel = 'tools/godot-spike/scripts/Run-CodexGodotCritic.ps1'
    $full = Join-Path $WorktreeDir ($rel -replace '/', '\')
    if (-not (Test-Path -LiteralPath $full)) { return }
    if ((Get-Command -Name $full).Parameters.ContainsKey('RoundDir')) { return }

    $norm = [System.IO.File]::ReadAllText($full).Replace("`r`n", "`n")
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
    $null = Invoke-Git @('-C', $wt, 'checkout', '-B', $integratedBranch, $AgyRef)
    if ($LASTEXITCODE -ne 0) { throw "git checkout -B $integratedBranch $AgyRef failed" }
    $switched = $true

    $mergeOut = Invoke-Git @('-C', $wt, 'merge', $ClaudeRef, '--no-edit')
    if ($LASTEXITCODE -ne 0) {
        $conflicts = @(Invoke-Git @('-C', $wt, 'diff', '--name-only', '--diff-filter=U') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        if ($conflicts.Count -eq 1 -and ([string]$conflicts[0]).Trim() -eq 'tools/godot-spike/scripts/ZomberaWorldLocator.cs') {
            Write-Host "[GATE3_MERGE] Auto-resolving sole ZomberaWorldLocator.cs conflict (preserving both artifact paths)..."
            if (-not (Resolve-WorldLocatorConflict $wt)) {
                $null = Invoke-Git @('-C', $wt, 'merge', '--abort')
                throw "Failed to auto-resolve ZomberaWorldLocator.cs conflict; merge aborted."
            }
        } else {
            $null = Invoke-Git @('-C', $wt, 'merge', '--abort')
            throw "Unexpected merge conflict(s): $($conflicts -join ', '); merge aborted."
        }
    }

    Ensure-CriticRoundDirSupport $wt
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
$bottleneckScript = Join-Path $PSScriptRoot 'Get-GodotWorkflowBottlenecks.ps1'
if (Test-Path -LiteralPath $bottleneckScript) {
    & $bottleneckScript | Out-Null
}
