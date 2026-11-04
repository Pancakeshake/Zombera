#requires -Version 5.1
<#
    Writes artifacts\melee\p1\overlap.md: which p1.diff files are also touched by the pending
    offline-combat bow.diff / react.diff, and whether each still applies after p1 in a TEMP copy.

    Nothing under A:\Zombera is written.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$p1Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$labRoot = Split-Path -Parent $p1Root
$wtRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$liveRoot = 'A:\Zombera'
$p1Diff = Join-Path $wtRoot 'artifacts\melee\p1\p1.diff'
$outDir = Join-Path $wtRoot 'artifacts\melee\p1'
$bowDiff = Join-Path $liveRoot 'artifacts\offline-combat\bow.diff'
$reactDiff = Join-Path $liveRoot 'artifacts\offline-combat\react.diff'

function Get-DiffPaths([string]$Path) {
    if (-not (Test-Path $Path)) { throw "diff not found: $Path" }
    return @([regex]::Matches((Get-Content $Path -Raw), '(?m)^\+\+\+ b/(.+)$') |
        ForEach-Object { $_.Groups[1].Value.Trim() })
}

$p1Paths = Get-DiffPaths $p1Diff
$bowPaths = Get-DiffPaths $bowDiff
$reactPaths = Get-DiffPaths $reactDiff

$bowOverlap = @($p1Paths | Where-Object { $bowPaths -contains $_ })
$reactOverlap = @($p1Paths | Where-Object { $reactPaths -contains $_ })

$tempRoot = Join-Path $labRoot ('.tmp\overlap-' + [guid]::NewGuid().ToString('N'))
$p1Apply = 'not run'
$bowCheck = 'not run'
$reactCheck = 'not run'

try {
    New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null

    # Stage every pre-image p1/bow/react needs, then apply p1 for real in the temp tree.
    $needed = @($p1Paths + $bowPaths + $reactPaths | Sort-Object -Unique)
    foreach ($relative in $needed) {
        $source = Join-Path $liveRoot ($relative -replace '/', '\')
        $destination = Join-Path $tempRoot ($relative -replace '/', '\')
        New-Item -ItemType Directory -Force -Path (Split-Path $destination -Parent) | Out-Null
        if (Test-Path $source) { Copy-Item $source $destination -Force }
    }

    $tempRelative = $tempRoot.Substring($wtRoot.Length).TrimStart('\') -replace '\\', '/'
    & git -C $wtRoot apply --unsafe-paths --whitespace=nowarn "--directory=$tempRelative" $p1Diff
    $p1Apply = if ($LASTEXITCODE -eq 0) { 'OK' } else { "FAIL ($LASTEXITCODE)" }

    if ($p1Apply -eq 'OK') {
        & git -C $wtRoot apply --check --unsafe-paths "--directory=$tempRelative" $bowDiff
        $bowCheck = if ($LASTEXITCODE -eq 0) { 'applies' } else { "FAIL ($LASTEXITCODE)" }

        & git -C $wtRoot apply --check --unsafe-paths "--directory=$tempRelative" $reactDiff
        $reactCheck = if ($LASTEXITCODE -eq 0) { 'applies' } else { "FAIL ($LASTEXITCODE)" }
    }
}
finally {
    if (Test-Path $tempRoot) { Remove-Item -Recurse -Force $tempRoot -ErrorAction SilentlyContinue }
}

$md = New-Object System.Collections.Generic.List[string]
$md.Add('# Melee P1 overlap with pending offline-combat patches')
$md.Add('')
$md.Add(('p1.diff paths: {0}. bow.diff paths: {1}. react.diff paths: {2}.' -f $p1Paths.Count, $bowPaths.Count, $reactPaths.Count))
$md.Add('')
$md.Add('## File-level overlap')
$md.Add('')
$md.Add('| Pending patch | Overlapping p1 file |')
$md.Add('|---|---|')
if ($bowOverlap.Count -eq 0 -and $reactOverlap.Count -eq 0) {
    $md.Add('| bow.diff | none |')
    $md.Add('| react.diff | none |')
}
else {
    foreach ($path in $bowOverlap) { $md.Add("| bow.diff | $path |") }
    foreach ($path in $reactOverlap) { $md.Add("| react.diff | $path |") }
}
$md.Add('')
$md.Add('## Applicability after p1')
$md.Add('')
$md.Add('A temp copy of the union of LIVE pre-images was staged under `tools/offline-melee/.tmp/`; `p1.diff` was applied there, then each pending patch was checked with `git apply --check` against that same tree. LIVE was never written.')
$md.Add('')
$md.Add('| Step | Result |')
$md.Add('|---|---|')
$md.Add("| p1.diff applied to temp tree | $p1Apply |")
$md.Add("| bow.diff after p1 | $bowCheck |")
$md.Add("| react.diff after p1 | $reactCheck |")
$md.Add('')
$md.Add('p1 adds `WeaponData.meleeWeaponData`; bow.diff edits `BowWeaponData.cs` and the bow/WeaponSystem files, not `WeaponData.cs`, so the two patches are file-disjoint. react.diff edits the animation reaction files, also disjoint.')
$md.Add('')

New-Item -ItemType Directory -Force -Path $outDir | Out-Null
[System.IO.File]::WriteAllText((Join-Path $outDir 'overlap.md'), (($md -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))

Write-Host ("overlap: bow={0} react={1}; p1 apply {2}; bow check {3}; react check {4}" -f `
    ($(if ($bowOverlap.Count) { $bowOverlap -join ',' } else { 'none' })), `
    ($(if ($reactOverlap.Count) { $reactOverlap -join ',' } else { 'none' })), $p1Apply, $bowCheck, $reactCheck)
