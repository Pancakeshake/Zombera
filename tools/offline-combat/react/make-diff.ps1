#requires -Version 5.1
<#
    Regenerates artifacts\offline-combat\react.diff from the react copies.

    Every product file in tools\offline-combat\react\src is diffed against its live Assets counterpart. The
    staging trees put the files at their real repo-root paths so the finished patch applies with `git apply`
    from A:\Zombera. The diff stays BOM-free.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$reactRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$labRoot = Split-Path -Parent $reactRoot
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$srcDir = Join-Path $reactRoot 'src'
$stageRoot = Join-Path $reactRoot 'stage'
$baseTree = Join-Path $stageRoot 'base'
$newTree = Join-Path $stageRoot 'new'
$diffPath = Join-Path $repoRoot 'artifacts\offline-combat\react.diff'

. (Join-Path $reactRoot 'targets.ps1')
if (-not $TargetMap) { throw 'react\targets.ps1 did not define $TargetMap.' }

foreach ($sourceFile in Get-ChildItem $srcDir -File) {
    if (-not $TargetMap.ContainsKey($sourceFile.Name)) {
        throw "react\src has $($sourceFile.Name) but targets.ps1 has no repo-root target for it"
    }
}
foreach ($leaf in $TargetMap.Keys) {
    if (-not (Test-Path (Join-Path $srcDir $leaf))) { throw "react\src is missing $leaf" }
}

if (Test-Path $stageRoot) { Remove-Item -Recurse -Force $stageRoot }
New-Item -ItemType Directory -Force -Path $baseTree | Out-Null
New-Item -ItemType Directory -Force -Path $newTree | Out-Null

foreach ($leaf in $TargetMap.Keys) {
    $source = Join-Path $srcDir $leaf
    $target = Join-Path $newTree ($TargetMap[$leaf] -replace '/', '\')
    New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
    Copy-Item $source $target -Force

    $live = Join-Path $repoRoot ($TargetMap[$leaf] -replace '/', '\')
    if (-not (Test-Path $live)) { continue }

    $base = Join-Path $baseTree ($TargetMap[$leaf] -replace '/', '\')
    New-Item -ItemType Directory -Force -Path (Split-Path $base -Parent) | Out-Null
    Copy-Item $live $base -Force
}

Push-Location $reactRoot
try {
    $raw = & git diff --no-index --src-prefix=a/ --dst-prefix=b/ stage/base stage/new 2>$null
}
finally {
    Pop-Location
}

if (-not $raw) { throw 'git diff --no-index produced no output.' }

$text = ($raw -join "`n")
$text = $text -replace 'a/stage/base/', 'a/'
$text = $text -replace 'a/stage/new/', 'a/'
$text = $text -replace 'b/stage/new/', 'b/'
if (-not $text.EndsWith("`n")) { $text += "`n" }

$diffPaths = @([regex]::Matches($text, '(?m)^\+\+\+ b/(.+)$') | ForEach-Object { $_.Groups[1].Value.Trim() })
if ($diffPaths.Count -ne $TargetMap.Count) {
    throw "react.diff has $($diffPaths.Count) paths but react\src has $($TargetMap.Count) targets"
}

[System.IO.File]::WriteAllText($diffPath, $text, (New-Object System.Text.UTF8Encoding($false)))
Remove-Item -Recurse -Force $stageRoot

Write-Host ("wrote {0} ({1} lines, {2} paths)" -f $diffPath, (Get-Content $diffPath).Count, $diffPaths.Count)
