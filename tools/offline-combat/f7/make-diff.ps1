#requires -Version 5.1
<#
    Regenerates artifacts\offline-combat\f7.diff from the F7 copies.

    Every product file in tools\offline-combat\f7\src is diffed against its live Assets counterpart (a new file
    has no counterpart). The staging trees put the files at their real repo-root paths so the finished patch
    applies with `git apply` from A:\Zombera.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$f7Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$labRoot = Split-Path -Parent $f7Root
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$srcDir = Join-Path $f7Root 'src'
$stageRoot = Join-Path $f7Root 'stage'
$baseTree = Join-Path $stageRoot 'base'
$newTree = Join-Path $stageRoot 'new'
$diffPath = Join-Path $repoRoot 'artifacts\offline-combat\f7.diff'

# Repo-root path for every F7 copy, keyed by leaf name. Shared with check-diff.ps1.
. (Join-Path $f7Root 'targets.ps1')
if (-not $TargetMap) { throw 'f7\targets.ps1 did not define $TargetMap.' }

# Every f7\src file must have a target, and every target must have a source. This is the half of the
# diff-completeness gate that can run before the diff exists.
foreach ($sourceFile in Get-ChildItem $srcDir -File -Filter *.cs) {
    if (-not $TargetMap.ContainsKey($sourceFile.Name)) {
        throw "f7\src has $($sourceFile.Name) but targets.ps1 has no repo-root target for it"
    }
}
foreach ($leaf in $TargetMap.Keys) {
    if (-not (Test-Path (Join-Path $srcDir $leaf))) { throw "f7\src is missing $leaf" }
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

Push-Location $f7Root
try {
    $raw = & git diff --no-index --src-prefix=a/ --dst-prefix=b/ stage/base stage/new 2>&1
}
finally {
    Pop-Location
}

# `git diff --no-index` exits 1 when there are differences; only a missing patch is an error.
if (-not $raw) { throw 'git diff --no-index produced no output.' }

$text = ($raw -join "`n")
$text = $text -replace 'a/stage/base/', 'a/'
$text = $text -replace 'a/stage/new/', 'a/'
$text = $text -replace 'b/stage/new/', 'b/'
if (-not $text.EndsWith("`n")) { $text += "`n" }

$diffPaths = @([regex]::Matches($text, '(?m)^\+\+\+ b/(.+)$') | ForEach-Object { $_.Groups[1].Value.Trim() })
if ($diffPaths.Count -ne $TargetMap.Count) {
    throw "f7.diff has $($diffPaths.Count) paths but f7\src has $($TargetMap.Count) targets"
}

Set-Content -Path $diffPath -Value $text -NoNewline -Encoding UTF8
Remove-Item -Recurse -Force $stageRoot

Write-Host ("wrote {0} ({1} lines, {2} paths)" -f $diffPath, (Get-Content $diffPath).Count, $diffPaths.Count)
