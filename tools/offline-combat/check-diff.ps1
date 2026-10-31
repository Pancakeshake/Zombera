#requires -Version 5.1
<#
    Diff-completeness gate.

    Reproduces the patch on the true base in a temp tree, then requires:
      (a) the diff's +++ b/ path set equals the expected product set, and
      (b) every patched file is byte-identical (SHA-256) to its product-source copy.

    For f7.diff the expected set is every target in f7\targets.ps1 (all of f7\src).
    For fix.diff the expected set is the changed product files in fixed\src, whose base is git HEAD
    (Stage 1 is live and uncommitted, so the working tree is not its pre-image).

    Exit 0 only when the gate passes. -SelfTest additionally removes one file section from a temp
    copy of the diff and confirms the gate fails.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$DiffPath,

    [Parameter(Mandatory = $true)]
    [string]$SourceDir,

    [ValidateSet('worktree', 'head')]
    [string]$Base = 'worktree',

    [ValidateSet('all', 'changed')]
    [string]$SourceSet = 'all',

    [string]$TargetsFile = '',

    [string[]]$Exclude = @(),

    [switch]$SelfTest,

    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path

. (Join-Path $labRoot 'diff-common.ps1')

function Resolve-LabPath([string]$Path) {
    if ([System.IO.Path]::IsPathRooted($Path)) { return (Resolve-Path $Path).Path }
    return (Resolve-Path (Join-Path $labRoot $Path)).Path
}

function Invoke-DiffGate {
    param(
        [string]$DiffPath,
        [string]$SourceDir,
        [string]$Base,
        [string]$SourceSet,
        [hashtable]$TargetMap,
        [string[]]$Exclude,
        [switch]$KeepTemp
    )

    $entries = @(Get-DiffEntries $DiffPath)
    $diffPaths = @($entries | ForEach-Object { $_.Path })
    $diffLeaves = @($entries | ForEach-Object { Split-Path $_.Path -Leaf })
    $result = [pscustomobject]@{
        Ok = $false
        Count = $entries.Count
        Cases = 0
        Messages = @()
    }

    if ($TargetMap) {
        $expectedPaths = @($TargetMap.Values | ForEach-Object { $_ -replace '\\', '/' } | Sort-Object)
        $actualPaths = @($diffPaths | Sort-Object)
        $missing = @($expectedPaths | Where-Object { $actualPaths -notcontains $_ })
        $extra = @($actualPaths | Where-Object { $expectedPaths -notcontains $_ })
        if ($missing.Count -gt 0 -or $extra.Count -gt 0) {
            foreach ($path in $missing) { $result.Messages += "diff-complete FAIL missing target: $path" }
            foreach ($path in $extra) { $result.Messages += "diff-complete FAIL unexpected target: $path" }
            return $result
        }
    }
    else {
        $sourceFiles = @(Get-ChildItem $SourceDir -File | Where-Object { $Exclude -notcontains $_.Name })
        if ($SourceSet -eq 'changed') {
            $headPaths = @(& git -C $repoRoot ls-tree -r --name-only HEAD)
            if ($LASTEXITCODE -ne 0) { throw 'git ls-tree failed while building the changed-file set.' }
            $headByLeaf = @{}
            foreach ($path in $headPaths) {
                $leaf = Split-Path $path -Leaf
                if (-not $headByLeaf.ContainsKey($leaf)) { $headByLeaf[$leaf] = $path }
            }
            $sourceFiles = @($sourceFiles | Where-Object {
                Test-HeadDiffers -RepoRoot $repoRoot -Path $_.FullName -HeadByLeaf $headByLeaf
            })
        }

        $expectedLeaves = @($sourceFiles | ForEach-Object { $_.Name } | Sort-Object)
        $actualLeaves = @($diffLeaves | Sort-Object)
        $missing = @($expectedLeaves | Where-Object { $actualLeaves -notcontains $_ })
        $extra = @($actualLeaves | Where-Object { $expectedLeaves -notcontains $_ })
        if ($missing.Count -gt 0 -or $extra.Count -gt 0) {
            foreach ($leaf in $missing) { $result.Messages += "diff-complete FAIL missing file: $leaf" }
            foreach ($leaf in $extra) { $result.Messages += "diff-complete FAIL unexpected file: $leaf" }
            return $result
        }
    }

    $tempRoot = Join-Path $repoRoot ('tools\offline-combat\.tmp\diff-gate-' + [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Force -Path (Split-Path $tempRoot -Parent) | Out-Null
        $staged = @(New-PatchedTree -RepoRoot $repoRoot -DiffPath $DiffPath -Base $Base -TempRoot $tempRoot)

        $matched = 0
        foreach ($entry in $staged) {
            $leaf = Split-Path $entry.Path -Leaf
            $source = Join-Path $SourceDir $leaf
            if (-not (Test-Path $source)) {
                $result.Messages += "diff-complete FAIL source copy missing: $leaf"
                continue
            }

            $patched = Join-Path $tempRoot ($entry.Path -replace '/', '\')
            $patchedHash = (Get-FileHash -Algorithm SHA256 -Path $patched).Hash.ToLowerInvariant()
            $sourceHash = (Get-FileHash -Algorithm SHA256 -Path $source).Hash.ToLowerInvariant()
            $result.Cases++
            if ($patchedHash -ne $sourceHash) {
                $result.Messages += "diff-complete FAIL byte mismatch: $($entry.Path) != $leaf"
                continue
            }

            $matched++
        }

        $result.Ok = $matched -eq $staged.Count -and $result.Messages.Count -eq 0
        if ($result.Ok) {
            $result.Messages += "diff-complete OK $matched/$($staged.Count) $([System.IO.Path]::GetFileName($DiffPath))"
        }
    }
    catch {
        $result.Messages += "diff-complete FAIL " + $_.Exception.Message
    }
    finally {
        if (-not $KeepTemp -and (Test-Path $tempRoot)) {
            Remove-Item -Recurse -Force $tempRoot -ErrorAction SilentlyContinue
        }
    }

    return $result
}

$resolvedDiff = Resolve-LabPath $DiffPath
$resolvedSource = Resolve-LabPath $SourceDir
$targetMap = $null
if ($TargetsFile) {
    . (Resolve-LabPath $TargetsFile)
    if (-not $TargetMap) { throw "targets file did not define `$TargetMap: $TargetsFile" }
    $targetMap = $TargetMap
}

$result = Invoke-DiffGate -DiffPath $resolvedDiff -SourceDir $resolvedSource -Base $Base `
    -SourceSet $SourceSet -TargetMap $targetMap -Exclude $Exclude

if (-not $Quiet) {
    foreach ($message in $result.Messages) { Write-Host $message }
}

if (-not $result.Ok) {
    exit 1
}

if ($SelfTest) {
    $text = Get-Content -Path $resolvedDiff -Raw
    $blocks = @([regex]::Split($text, '(?m)(?=^diff --git )') | Where-Object { $_ -match '^diff --git ' })
    if ($blocks.Count -lt 2) { throw 'self-test needs at least two file sections in the diff.' }

    $dropped = [regex]::Match($blocks[0], '(?m)^\+\+\+ b/(.+)$').Groups[1].Value.Trim()
    $without = ($blocks | Select-Object -Skip 1) -join ''
    $tmpRoot = Join-Path $repoRoot 'tools\offline-combat\.tmp'
    New-Item -ItemType Directory -Force -Path $tmpRoot | Out-Null
    $tmpDiff = Join-Path $tmpRoot ('diff-dropped-' + [guid]::NewGuid().ToString('N') + '.diff')
    [System.IO.File]::WriteAllText($tmpDiff, $without, (New-Object System.Text.UTF8Encoding($false)))

    try {
        $self = Invoke-DiffGate -DiffPath $tmpDiff -SourceDir $resolvedSource -Base $Base `
            -SourceSet $SourceSet -TargetMap $targetMap -Exclude $Exclude
        if ($self.Ok) {
            Write-Host "diff-complete self-test FAIL dropping $dropped did not fail the gate"
            exit 1
        }

        Write-Host "diff-complete self-test OK (dropped $dropped -> gate fails)"
    }
    finally {
        if (Test-Path $tmpDiff) { Remove-Item -Force $tmpDiff -ErrorAction SilentlyContinue }
    }
}

exit 0
