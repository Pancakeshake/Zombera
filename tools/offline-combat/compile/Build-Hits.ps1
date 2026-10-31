#requires -Version 5.1
<#
    Offline compile proof for artifacts\offline-combat\hits.diff (Windows PowerShell 5.1).

    The compile runs on the PATCHED tree, not on hits\src: the diff's originals are staged in a temp folder,
    `git apply` is run on them, and the resulting files are handed to Build-Fixed.ps1. A diff that omits a
    changed product file therefore fails to compile here instead of passing on an overlay that never saw it.

    Exit codes: 0 = patched build has zero errors (pre-existing errors in untouched assemblies are printed
    separately and not counted), 1 = errors, 2 = harness failure.
#>
[CmdletBinding()]
param(
    [switch]$SkipBaseline,
    [switch]$SkipPlayer
)

$ErrorActionPreference = 'Stop'
$labRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$diffPath = Join-Path $repoRoot 'artifacts\offline-combat\hits.diff'
$buildScript = Join-Path $PSScriptRoot 'Build-Fixed.ps1'

. (Join-Path $labRoot 'diff-common.ps1')

$tempRoot = Join-Path $labRoot ('.tmp\hits-build-' + [guid]::NewGuid().ToString('N'))
$sourceRoot = Join-Path $tempRoot '_compile'
try {
    $entries = @(New-PatchedTree -RepoRoot $repoRoot -DiffPath $diffPath -Base 'worktree' -TempRoot $tempRoot)
    New-Item -ItemType Directory -Force -Path $sourceRoot | Out-Null

    $compileEntries = @($entries | Where-Object { $_.Path -match '\.cs$' })
    foreach ($entry in $compileEntries) {
        $patched = Join-Path $tempRoot ($entry.Path -replace '/', '\')
        Copy-Item $patched (Join-Path $sourceRoot (Split-Path $entry.Path -Leaf)) -Force
    }

    Write-Host ("Build-Hits: compiling the patched tree ({0} C# files from {1})" -f $compileEntries.Count,
        $tempRoot.Substring($repoRoot.Length).TrimStart('\'))

    $sourceRelative = '..\' + $sourceRoot.Substring($labRoot.Length).TrimStart('\')
    $arguments = @(
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-File', $buildScript,
        '-DiffPath', '..\..\..\artifacts\offline-combat\hits.diff',
        '-SrcDir', $sourceRelative
    )
    if ($SkipBaseline) { $arguments += '-SkipBaseline' }
    if ($SkipPlayer) { $arguments += '-SkipPlayer' }

    & powershell @arguments
    exit $LASTEXITCODE
}
finally {
    if (Test-Path $tempRoot) { Remove-Item -Recurse -Force $tempRoot -ErrorAction SilentlyContinue }
}
