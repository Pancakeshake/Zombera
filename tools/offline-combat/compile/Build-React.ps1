#requires -Version 5.1
<#
    Offline compile proof for artifacts\offline-combat\react.diff (Windows PowerShell 5.1).

    The compile runs on the PATCHED tree, not on react\src: the diff's originals are staged in a temp folder,
    `git apply` is run on them, and the resulting files are handed to Build-Fixed.ps1. A diff that omits a
    changed product file therefore fails to compile here instead of passing on an overlay that never saw it.

    react.diff's HandleDamaged consumes the reaction hint's new damage/stun fields, which hits.diff adds, so the
    temp tree is staged as worktree + hits.diff, then react.diff is applied on top. Both are this brief's diffs;
    each is still gated separately by check-diff.ps1.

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
$hitsDiff = Join-Path $repoRoot 'artifacts\offline-combat\hits.diff'
$diffPath = Join-Path $repoRoot 'artifacts\offline-combat\react.diff'
$buildScript = Join-Path $PSScriptRoot 'Build-Fixed.ps1'

. (Join-Path $labRoot 'diff-common.ps1')

$tempRoot = Join-Path $labRoot ('.tmp\react-build-' + [guid]::NewGuid().ToString('N'))
$sourceRoot = Join-Path $tempRoot '_compile'
try {
    $entries = @(New-PatchedTree -RepoRoot $repoRoot -DiffPath $hitsDiff -Base 'worktree' -TempRoot $tempRoot)

    # Layer react.diff on top: copy each react target's live pre-image into the staged tree, then apply it.
    $reactEntries = @(Get-DiffEntries $diffPath)
    foreach ($entry in $reactEntries) {
        if ($entry.IsNew) { continue }
        $destination = Join-Path $tempRoot ($entry.Path -replace '/', '\')
        New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null
        Copy-Item (Join-Path $repoRoot ($entry.Path -replace '/', '\')) $destination -Force
    }
    $tempRelative = $tempRoot.Substring($repoRoot.Length).TrimStart('\') -replace '\\', '/'
    & git -C $repoRoot apply --unsafe-paths --directory=$tempRelative $diffPath
    if ($LASTEXITCODE -ne 0) { throw "git apply failed for $diffPath on top of the hits tree" }
    $entries = @($entries) + @($reactEntries)

    New-Item -ItemType Directory -Force -Path $sourceRoot | Out-Null

    $compileEntries = @($entries | Where-Object { $_.Path -match '\.cs$' })
    foreach ($entry in $compileEntries) {
        $patched = Join-Path $tempRoot ($entry.Path -replace '/', '\')
        Copy-Item $patched (Join-Path $sourceRoot (Split-Path $entry.Path -Leaf)) -Force
    }

    Write-Host ("Build-React: compiling the patched tree ({0} C# files from {1})" -f $compileEntries.Count,
        $tempRoot.Substring($repoRoot.Length).TrimStart('\'))

    $sourceRelative = '..\' + $sourceRoot.Substring($labRoot.Length).TrimStart('\')
    # Build-Fixed maps the files named by the diff it is given; hand it both diffs so the hits-side API the
    # react files consume is compiled too. The combined file lives only in this temp tree.
    $combinedDiff = Join-Path $tempRoot 'hits+react.diff'
    [System.IO.File]::WriteAllText($combinedDiff, ((Get-Content $hitsDiff -Raw) + (Get-Content $diffPath -Raw)),
        (New-Object System.Text.UTF8Encoding($false)))
    $combinedRelative = '..\' + $combinedDiff.Substring($labRoot.Length).TrimStart('\')
    $arguments = @(
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-File', $buildScript,
        '-DiffPath', $combinedRelative,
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
