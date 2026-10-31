#requires -Version 5.1
<#
    Offline compile proof for the F7 product (Windows PowerShell 5.1).

    f7.diff is ALREADY APPLIED to the working tree (verified by the reverse check in Run-All.ps1), so applying
    it again is not a valid build. This compiles the F7 copies in f7\src — the files the patch installed — and
    hands them to Build-Fixed.ps1. A copy that has drifted from the applied tree is caught by check-diff.ps1.

    Exit codes: 0 = build has zero counted errors and zero new warnings, 1 = errors, 2 = harness failure.
#>
[CmdletBinding()]
param(
    [switch]$SkipBaseline,
    [switch]$SkipPlayer
)

$ErrorActionPreference = 'Stop'
$labRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$diffPath = Join-Path $repoRoot 'artifacts\offline-combat\f7.diff'
$buildScript = Join-Path $PSScriptRoot 'Build-Fixed.ps1'

. (Join-Path $labRoot 'diff-common.ps1')

$tempRoot = Join-Path $labRoot ('.tmp\f7-build-' + [guid]::NewGuid().ToString('N'))
$sourceRoot = Join-Path $tempRoot '_compile'
try {
    New-Item -ItemType Directory -Force -Path $sourceRoot | Out-Null
    $sourceFiles = @(Get-ChildItem (Join-Path $labRoot 'f7\src') -Filter *.cs -File)
    foreach ($sourceFile in $sourceFiles) {
        Copy-Item $sourceFile.FullName (Join-Path $sourceRoot $sourceFile.Name) -Force
    }

    Write-Host ("Build-F7: compiling the applied F7 copies ({0} files from f7\src)" -f $sourceFiles.Count)

    $sourceRelative = '..\' + $sourceRoot.Substring($labRoot.Length).TrimStart('\')
    $arguments = @(
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-File', $buildScript,
        '-DiffPath', '..\..\..\artifacts\offline-combat\f7.diff',
        '-SrcDir', $sourceRelative,
        '-EditorScript', '..\f7\editor\ApplyF7Prefabs.cs'
    )
    if ($SkipBaseline) { $arguments += '-SkipBaseline' }
    if ($SkipPlayer) { $arguments += '-SkipPlayer' }

    & powershell @arguments
    exit $LASTEXITCODE
}
finally {
    if (Test-Path $tempRoot) { Remove-Item -Recurse -Force $tempRoot -ErrorAction SilentlyContinue }
}
