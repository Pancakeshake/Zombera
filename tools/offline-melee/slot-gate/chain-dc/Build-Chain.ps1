# Review scratch: build the melee p0->p1->p2->melee-block chain from LIVE files.
# Writes only under tools/offline-melee/slot-gate/chain-dc.
param(
    [string]$WtRoot = 'A:\Zombera\.claude\worktrees\melee-weapons-da2553',
    [string]$LiveRoot = 'A:\Zombera',
    [string]$Patch4 = 'A:\Zombera\artifacts\direct-control\apply\melee-block.diff'
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$tree = Join-Path $here 'tree'
$p0 = Join-Path $WtRoot 'artifacts\melee\slot\p0-new.diff'
$p1 = Join-Path $WtRoot 'artifacts\melee\p1\p1.diff'
$p2 = Join-Path $WtRoot 'artifacts\melee\p2\p2.diff'

function Get-Targets([string]$patch) {
    $list = @()
    foreach ($line in Get-Content $patch) {
        if ($line -match '^\+\+\+ b/(.+)$') { $rel = $Matches[1].Trim(); if ($list -notcontains $rel) { $list += $rel } }
    }
    return $list
}

function Invoke-GitApply([string]$root, [string]$patch, [switch]$Check) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $a = @('-C', $root, '-c', 'core.autocrlf=false', 'apply')
        if ($Check) { $a += '--check' }
        $a += $patch
        $out = & git @a 2>&1
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $prev }
    return @{ Code = $code; Out = $out }
}

function Apply([string]$root, [string]$patch, [string]$label) {
    $c = Invoke-GitApply $root $patch -Check
    if ($c.Code -ne 0) { Write-Host ("STAGE {0}: CHECK FAILED (exit {1}) {2}" -f $label, $c.Code, ($c.Out -join ' | ')); return $false }
    Write-Host ("STAGE {0}: check OK" -f $label)
    $r = Invoke-GitApply $root $patch
    if ($r.Code -ne 0) { Write-Host ("STAGE {0}: APPLY FAILED (exit {1}) {2}" -f $label, $r.Code, ($r.Out -join ' | ')); return $false }
    foreach ($line in $r.Out) { Write-Host ("  note: " + $line) }
    Write-Host ("STAGE {0}: APPLIED" -f $label)
    return $true
}

if (Test-Path $tree) { Remove-Item -Recurse -Force $tree }
New-Item -ItemType Directory -Force -Path $tree | Out-Null
& git -C $tree init -q
Copy-Item -LiteralPath (Join-Path $LiveRoot '.gitattributes') -Destination (Join-Path $tree '.gitattributes')

$baseRels = @()
foreach ($p in @($p0, $p1, $p2, $Patch4)) {
    foreach ($rel in Get-Targets $p) { if ($baseRels -notcontains $rel) { $baseRels += $rel } }
}
$copied = 0
foreach ($rel in $baseRels) {
    $src = Join-Path $LiveRoot ($rel -replace '/', '\')
    if (-not (Test-Path $src)) { continue }
    $dst = Join-Path $tree ($rel -replace '/', '\')
    New-Item -ItemType Directory -Force -Path (Split-Path $dst -Parent) | Out-Null
    Copy-Item -LiteralPath $src -Destination $dst
    $copied++
}
Write-Host ("BASE: {0} of {1} target files copied from LIVE" -f $copied, $baseRels.Count)

$results = [ordered]@{}
$results['p0-new'] = Apply $tree $p0 'p0-new'
if ($results['p0-new']) { $results['p1'] = Apply $tree $p1 'p1' }
if ($results['p1']) { $results['p2'] = Apply $tree $p2 'p2' }
if ($results['p2']) { $results['melee-block'] = Apply $tree $Patch4 'melee-block' }

Write-Host '=== SUMMARY'
foreach ($k in $results.Keys) { Write-Host ("{0}: {1}" -f $k, $(if ($results[$k]) { 'APPLIED' } else { 'FAILED' })) }
