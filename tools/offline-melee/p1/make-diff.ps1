#requires -Version 5.1
<#
    Regenerates artifacts\melee\p1\p1.diff from the P1 source copies.

    Every file in p1\src is diffed against its LIVE (A:\Zombera) counterpart; a file with no LIVE
    counterpart becomes a new-file section. The base is always LIVE's working tree, never this
    worktree (WT's base commit is older and lacks the whole swing system).

    The diff is written without a UTF-8 BOM: a BOM in front of "diff --git" hid a file once in the
    offline-combat lab.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$p1Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$labRoot = Split-Path -Parent $p1Root
$wtRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$liveRoot = 'A:\Zombera'
if (-not (Test-Path (Join-Path $liveRoot 'Assets'))) { throw "LIVE root not found: $liveRoot" }

$srcDir = Join-Path $p1Root 'src'
$stageRoot = Join-Path $labRoot '.tmp\stage'
$baseTree = Join-Path $stageRoot 'base'
$newTree = Join-Path $stageRoot 'new'
$diffPath = Join-Path $wtRoot 'artifacts\melee\p1\p1.diff'

. (Join-Path $p1Root 'targets.ps1')
if (-not $Targets -or $Targets.Count -eq 0) { throw 'p1\targets.ps1 did not define $Targets.' }

# Every target needs a source, and every source needs a target.
foreach ($relative in $Targets) {
    $source = Join-Path $srcDir ($relative -replace '/', '\')
    if (-not (Test-Path $source)) { throw "p1\src is missing $relative" }
}
$sourceFiles = @(Get-ChildItem $srcDir -Recurse -File -Filter *.cs)
foreach ($file in $sourceFiles) {
    $relative = $file.FullName.Substring($srcDir.Length).TrimStart('\', '/') -replace '\\', '/'
    if ($Targets -notcontains $relative) { throw "p1\src has $relative but targets.ps1 does not list it" }
}

if (Test-Path $stageRoot) { Remove-Item -Recurse -Force $stageRoot }
New-Item -ItemType Directory -Force -Path $baseTree | Out-Null
New-Item -ItemType Directory -Force -Path $newTree | Out-Null

foreach ($relative in $Targets) {
    $leafPath = $relative -replace '/', '\'
    $source = Join-Path $srcDir $leafPath
    $newTarget = Join-Path $newTree $leafPath
    New-Item -ItemType Directory -Force -Path (Split-Path $newTarget -Parent) | Out-Null
    Copy-Item $source $newTarget -Force

    $live = Join-Path $liveRoot $leafPath
    if (-not (Test-Path $live)) { continue }

    $baseTarget = Join-Path $baseTree $leafPath
    New-Item -ItemType Directory -Force -Path (Split-Path $baseTarget -Parent) | Out-Null
    Copy-Item $live $baseTarget -Force
}

Push-Location $stageRoot
$ErrorActionPreference = 'Continue'
try {
    $raw = & git -c core.autocrlf=false diff --no-index --src-prefix=a/ --dst-prefix=b/ base new 2>$null
}
finally {
    Pop-Location
}
$ErrorActionPreference = 'Stop'

# `git diff --no-index` exits 1 when there are differences; only a missing patch is an error.
if (-not $raw) { throw 'git diff --no-index produced no output.' }

$text = ($raw -join "`n")
$text = $text -replace 'a/base/', 'a/'
$text = $text -replace 'a/new/', 'a/'
$text = $text -replace 'b/new/', 'b/'
$text = $text.TrimStart([char]0xFEFF)
if (-not $text.EndsWith("`n")) { $text += "`n" }

$diffPaths = @([regex]::Matches($text, '(?m)^\+\+\+ b/(.+)$') | ForEach-Object { $_.Groups[1].Value.Trim() })
$expected = @($Targets | Sort-Object)
$actual = @($diffPaths | Sort-Object)
$missing = @($expected | Where-Object { $actual -notcontains $_ })
$extra = @($actual | Where-Object { $expected -notcontains $_ })
if ($missing.Count -gt 0 -or $extra.Count -gt 0) {
    throw ("p1.diff path mismatch: missing [{0}] extra [{1}]" -f ($missing -join ', '), ($extra -join ', '))
}

$outDir = Split-Path $diffPath -Parent
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
[System.IO.File]::WriteAllText($diffPath, $text, (New-Object System.Text.UTF8Encoding($false)))
if (Test-Path $stageRoot) { Remove-Item -Recurse -Force $stageRoot }

Write-Host ("wrote {0} ({1} paths, {2} lines)" -f $diffPath, $diffPaths.Count, (Get-Content $diffPath).Count)
