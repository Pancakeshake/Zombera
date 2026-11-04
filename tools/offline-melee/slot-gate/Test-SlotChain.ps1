# Offline gate for the melee P3+P4 slot patches. Writes only under tools/offline-melee/slot-gate.
# 1) LIVE apply --check for p0-new (the only write-free check allowed against LIVE).
# 2) A temp tree of the touched LIVE files: p0 -> p1 -> p2, byte-compare every result with WT/WH.
# 3) p1 --check on LIVE+p0, p2 --check on LIVE+p0+p1 (same temp tree, separate stages).
param(
    [string]$WtRoot = 'A:\Zombera\.claude\worktrees\melee-weapons-da2553',
    [string]$WhRoot = 'A:\Zombera\.claude\worktrees\peaceful-raman-1460ce',
    [string]$LiveRoot = 'A:\Zombera'
)
$ErrorActionPreference = 'Stop'
$gate = $PSScriptRoot
$slot = Join-Path $WtRoot 'artifacts\melee\slot'
$p0 = Join-Path $slot 'p0-new.diff'
$p1 = Join-Path $WtRoot 'artifacts\melee\p1\p1.diff'
$p2 = Join-Path $WtRoot 'artifacts\melee\p2\p2.diff'
$tree = Join-Path $gate 'chain'
$p1Src = Join-Path $WtRoot 'tools\offline-melee\p1\src'
$p2Src = Join-Path $WtRoot 'tools\offline-melee\p2\src'

function Get-Targets([string]$patch) {
    $list = @()
    foreach ($line in Get-Content $patch) {
        if ($line -match '^\+\+\+ b/(.+)$') { $rel = $Matches[1].Trim(); if ($list -notcontains $rel) { $list += $rel } }
    }
    return $list
}

function Apply([string]$root, [string]$patch, [switch]$Check) {
    $gitArgs = @('-C', $root, '-c', 'core.autocrlf=false', 'apply')
    if ($Check) { $gitArgs += '--check' }
    $gitArgs += $patch
    & git @gitArgs
    if ($LASTEXITCODE -ne 0) { throw ("git apply failed ({0}) for {1}" -f $(if ($Check) { 'check' } else { 'apply' }), $patch) }
}

function Compare-Expected([string]$root, [string[]]$rels, [string]$srcRoot, [string]$label) {
    $bad = @()
    foreach ($rel in $rels) {
        $expected = Join-Path $srcRoot ($rel -replace '/', '\')
        if (-not (Test-Path $expected)) {
            # p1/p2 source trees keep the same relative paths under src\.
            $expected = Join-Path (Join-Path $srcRoot 'src') ($rel -replace '/', '\')
        }
        if (-not (Test-Path $expected)) { $bad += "$rel (no expected source)"; continue }
        $actual = Join-Path $root ($rel -replace '/', '\')
        $a = [System.IO.File]::ReadAllBytes($actual)
        $e = [System.IO.File]::ReadAllBytes($expected)
        if ($a.Length -ne $e.Length) { $bad += "$rel (length $($a.Length) vs $($e.Length))"; continue }
        for ($i = 0; $i -lt $a.Length; $i++) { if ($a[$i] -ne $e[$i]) { $bad += "$rel (byte $i)"; break } }
    }
    if ($bad.Count -gt 0) { Write-Host ("MISMATCH {0}: {1}" -f $label, ($bad -join '; ')); return $false }
    Write-Host ("BYTE-IDENTICAL {0}: {1} files" -f $label, $rels.Count)
    return $true
}

$ok = $true
Write-Host '=== LIVE apply --check p0-new.diff'
Apply $LiveRoot $p0 -Check
Write-Host 'LIVE p0-new --check OK'

if (Test-Path $tree) { Remove-Item -Recurse -Force $tree }
New-Item -ItemType Directory -Force -Path $tree | Out-Null
# A nested repo root: git apply resolves patch paths against the enclosing repo, so without this it
# would skip new files because the WT worktree already owns them.
git -C $tree init -q
Copy-Item -LiteralPath (Join-Path $LiveRoot '.gitattributes') -Destination (Join-Path $tree '.gitattributes')

$baseRels = @()
foreach ($p in @($p0, $p1, $p2)) { foreach ($rel in Get-Targets $p) { if ($baseRels -notcontains $rel) { $baseRels += $rel } } }
foreach ($rel in $baseRels) {
    $src = Join-Path $LiveRoot ($rel -replace '/', '\')
    if (-not (Test-Path $src)) { continue } # new file: p0/p1/p2 creates it
    $dst = Join-Path $tree ($rel -replace '/', '\')
    New-Item -ItemType Directory -Force -Path (Split-Path $dst -Parent) | Out-Null
    Copy-Item -LiteralPath $src -Destination $dst
}

Write-Host '=== apply p0-new'
Apply $tree $p0
$p0Rels = Get-Targets $p0
$expectedP0 = @{}
foreach ($rel in $p0Rels) {
    if ($rel -like '*00_Framework/Core/Random/*' -or $rel -like '*SkillProgressionCurve.cs') { $expectedP0[$rel] = $WhRoot }
    elseif ($rel -like '*00_Framework/Core/Skills/*') { $expectedP0[$rel] = $WtRoot }
    else { $expectedP0[$rel] = $WtRoot }
}
foreach ($rel in $p0Rels) {
    $expected = Join-Path $expectedP0[$rel] ($rel -replace '/', '\')
    $actual = Join-Path $tree ($rel -replace '/', '\')
    $a = [System.IO.File]::ReadAllBytes($actual); $e = [System.IO.File]::ReadAllBytes($expected)
    $same = $a.Length -eq $e.Length
    if ($same) { for ($i = 0; $i -lt $a.Length; $i++) { if ($a[$i] -ne $e[$i]) { $same = $false; break } } }
    if (-not $same) { Write-Host "MISMATCH p0: $rel"; $ok = $false }
}
if ($ok) { Write-Host ("BYTE-IDENTICAL p0-new: {0} files" -f $p0Rels.Count) }

Write-Host '=== p1 --check on LIVE+p0 (temp tree)'
Apply $tree $p1 -Check
Write-Host 'p1 --check OK'
Write-Host '=== apply p1 and p2'
Apply $tree $p1
$p1Rels = Get-Targets $p1
if (-not (Compare-Expected $tree $p1Rels (Join-Path $p1Src '') 'p1')) { $ok = $false }
Apply $tree $p2 -Check
Write-Host 'p2 --check OK'
Apply $tree $p2
$p2Rels = Get-Targets $p2
if (-not (Compare-Expected $tree $p2Rels (Join-Path $p2Src '') 'p2')) { $ok = $false }

if (-not $ok) { Write-Host 'GATE FAILED'; exit 1 }
Write-Host 'GATE PASSED'
exit 0
