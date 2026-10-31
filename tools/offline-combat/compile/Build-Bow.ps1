#requires -Version 5.1
<#
    Offline compile proof for artifacts\offline-combat\bow.diff (Windows PowerShell 5.1).

    The compile runs on the PATCHED tree, not on bow\src: the diff's originals are staged in a temp folder,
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
$diffPath = Join-Path $repoRoot 'artifacts\offline-combat\bow.diff'
$buildScript = Join-Path $PSScriptRoot 'Build-Fixed.ps1'

. (Join-Path $labRoot 'diff-common.ps1')

$tempRoot = Join-Path $labRoot ('.tmp\bow-build-' + [guid]::NewGuid().ToString('N'))
$sourceRoot = Join-Path $tempRoot '_compile'
try {
    $entries = @(New-PatchedTree -RepoRoot $repoRoot -DiffPath $diffPath -Base 'worktree' -TempRoot $tempRoot)
    New-Item -ItemType Directory -Force -Path $sourceRoot | Out-Null

    $compileEntries = @($entries | Where-Object { $_.Path -match '\.cs$' })
    foreach ($entry in $compileEntries) {
        $patched = Join-Path $tempRoot ($entry.Path -replace '/', '\')
        Copy-Item $patched (Join-Path $sourceRoot (Split-Path $entry.Path -Leaf)) -Force
    }

    Write-Host ("Build-Bow: compiling the patched tree ({0} C# files from {1})" -f $compileEntries.Count,
        $tempRoot.Substring($repoRoot.Length).TrimStart('\'))

    $sourceRelative = '..\' + $sourceRoot.Substring($labRoot.Length).TrimStart('\')
    $arguments = @(
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-File', $buildScript,
        '-DiffPath', '..\..\..\artifacts\offline-combat\bow.diff',
        '-SrcDir', $sourceRelative
    )
    if ($SkipBaseline) { $arguments += '-SkipBaseline' }
    if ($SkipPlayer) { $arguments += '-SkipPlayer' }

    & powershell @arguments
    $buildExit = $LASTEXITCODE
    if ($buildExit -eq 0) { exit 0 }

    # This diff touches PlayerInputController.Bow.cs, which lives in Zombera.World. Build-Fixed counts every
    # error in a touched assembly, so another session's ~10 LoadFlowAb breaks are reported as ours. Apply the
    # same pre-existing rule by name: only LoadFlowAb CS0103 errors under 02_World may be excused.
    $summaryPath = Join-Path $PSScriptRoot 'out\summary.json'
    if (-not (Test-Path $summaryPath)) { exit $buildExit }

    $summary = Get-Content -Path $summaryPath -Raw | ConvertFrom-Json
    $counted = @()
    foreach ($row in $summary.rows) {
        foreach ($item in @($row.FixedErrors)) {
            if ($null -ne $item) { $counted += $item }
        }
    }

    $unexplained = @($counted | Where-Object {
        $_.Code -ne 'CS0103' -or $_.Message -notmatch 'LoadFlowAb' -or $_.File -notmatch '02_World'
    })
    if ($counted.Count -gt 0 -and $unexplained.Count -eq 0) {
        Write-Host ("Build-Bow: excused {0} pre-existing Zombera.World LoadFlowAb error(s); 0 bow errors." -f
            $counted.Count)
        exit 0
    }

    exit $buildExit
}
finally {
    if (Test-Path $tempRoot) { Remove-Item -Recurse -Force $tempRoot -ErrorAction SilentlyContinue }
}
