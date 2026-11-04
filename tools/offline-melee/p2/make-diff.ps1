#requires -Version 5.1
<#
    Regenerates artifacts\melee\p2\p2.diff from the P2 source copies.

    PRE-IMAGE = LIVE + p1.diff applied. p1 changes seven data/catalog files that P2 does not
    touch, so each P2 target resolves to its p1\src copy when p1 owns it, otherwise to LIVE.
    A file with no pre-image becomes a new-file section.

    The diff is written without a UTF-8 BOM.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$p2Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$labRoot = Split-Path -Parent $p2Root
$wtRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$liveRoot = 'A:\Zombera'
$p1Src = Join-Path $labRoot 'p1\src'
$srcDir = Join-Path $p2Root 'src'
$stageRoot = Join-Path $labRoot '.tmp\stage-p2'
$baseTree = Join-Path $stageRoot 'base'
$newTree = Join-Path $stageRoot 'new'
$diffPath = Join-Path $wtRoot 'artifacts\melee\p2\p2.diff'

. (Join-Path $p2Root 'targets.ps1')
if (-not $Targets -or $Targets.Count -eq 0) { throw 'p2\targets.ps1 did not define $Targets.' }

foreach ($relative in $Targets) {
    $source = Join-Path $srcDir ($relative -replace '/', '\')
    if (-not (Test-Path $source)) { throw "p2\src is missing $relative" }
}
$sourceFiles = @(Get-ChildItem $srcDir -Recurse -File -Filter *.cs)
foreach ($file in $sourceFiles) {
    $relative = $file.FullName.Substring($srcDir.Length).TrimStart('\', '/') -replace '\\', '/'
    if ($Targets -notcontains $relative) { throw "p2\src has $relative but targets.ps1 does not list it" }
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

    # Pre-image: the p1 copy wins where p1 owns the path (that IS LIVE + p1.diff for that file).
    $p1File = Join-Path $p1Src $leafPath
    $live = Join-Path $liveRoot $leafPath
    $preImage = $null
    if (Test-Path $p1File) { $preImage = $p1File }
    elseif (Test-Path $live) { $preImage = $live }
    if (-not $preImage) { continue }

    $baseTarget = Join-Path $baseTree $leafPath
    New-Item -ItemType Directory -Force -Path (Split-Path $baseTarget -Parent) | Out-Null
    Copy-Item $preImage $baseTarget -Force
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
    throw ("p2.diff path mismatch: missing [{0}] extra [{1}]" -f ($missing -join ', '), ($extra -join ', '))
}

$outDir = Split-Path $diffPath -Parent
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
[System.IO.File]::WriteAllText($diffPath, $text, (New-Object System.Text.UTF8Encoding($false)))
if (Test-Path $stageRoot) { Remove-Item -Recurse -Force $stageRoot }

Write-Host ("wrote {0} ({1} paths, {2} lines)" -f $diffPath, $diffPaths.Count, (Get-Content $diffPath).Count)
