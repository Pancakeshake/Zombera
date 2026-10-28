<#
  Slice ALL six icon sheets with the project's own slicer, one folder per sheet.

  Output layout (per sheet, stem = the PNG's file name without extension):
      artifacts/icon-sheet/sheets/<stem>/rects.json
      artifacts/icon-sheet/sheets/<stem>/tiles/tile_###.png
      artifacts/icon-sheet/sheets/<stem>/contact_numbered.png

  Every sheet uses the same Measure() entry point that produced
  artifacts/icon-sheet/rects.json for Icon_Sheet.png. bar_sheet.png ALSO uses the plain
  Measure(px, w, h): its background is a semi-transparent grey haze with alpha 6..59, which is
  below CharacterCreatorAtlasSlicer.AlphaCutoff (200), so BuildOccupied takes its ALPHA path and
  the haze is empty. The colour-key and MeasureByBackdrop entry points were tried and both
  collapse the sheet into 1..7 giant tiles (see the report), so the default is kept.

  The Icon_Sheet run is checked against the existing artifacts/icon-sheet/rects.json and the
  script fails loudly if they differ - the no-argument Run-Slicer.ps1 output must stay identical.

  Usage (from the project root):
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\icon-sheet\Run-AllSheets.ps1
#>
[CmdletBinding()]
param(
    [string]$ProjectRoot = '',
    [string]$UnityManagedDir = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

if (-not $ProjectRoot) {
    $ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
}
$ProjectRoot = (Resolve-Path $ProjectRoot).Path

$sheets = @(
    @{ Stem = 'Icon_Sheet';                  Path = 'Assets\Art\Icon_Sheet.png';                  Entry = 'measure' }
    @{ Stem = 'Icon_sheet_Top_Buttons';      Path = 'Assets\Art\Icon_sheet_Top_Buttons.png';      Entry = 'measure' }
    @{ Stem = 'icon_sheet_buttons';          Path = 'Assets\Art\icon_sheet_buttons.png';          Entry = 'measure' }
    @{ Stem = 'Character_Bottom_Bar_Sheet';  Path = 'Assets\Art\Character_Bottom_Bar_Sheet.png';  Entry = 'measure' }
    @{ Stem = 'Sliders_Sheet';               Path = 'Assets\Art\Sliders_Sheet.png';               Entry = 'measure' }
    @{ Stem = 'bar_sheet';                   Path = 'Assets\Art\bar_sheet.png';                   Entry = 'measure' }
    @{ Stem = 'Trade_Sheet';                 Path = 'Assets\Art\Trade_Sheet.png';                 Entry = 'measure' }
)

$runSlicer = Join-Path $PSScriptRoot 'Run-Slicer.ps1'
$summary = New-Object System.Collections.Generic.List[object]

foreach ($sheet in $sheets) {
    $outRelative = "artifacts\icon-sheet\sheets\$($sheet.Stem)"
    Write-Host ''
    Write-Host "=============== $($sheet.Stem) ($($sheet.Entry))"

    $arguments = @{
        ProjectRoot = $ProjectRoot
        Sheet       = $sheet.Path
        OutDir      = $outRelative
        Entry       = $sheet.Entry
    }
    if ($UnityManagedDir) { $arguments.UnityManagedDir = $UnityManagedDir }

    & $runSlicer @arguments

    $rectsPath = Join-Path (Join-Path $ProjectRoot $outRelative) 'rects.json'
    if (-not (Test-Path $rectsPath)) { throw "Missing rects.json for $($sheet.Stem): $rectsPath" }
    $tileCount = ([regex]::Matches((Get-Content $rectsPath -Raw), '"index"\s*:')).Count
    $summary.Add([pscustomobject]@{ Sheet = $sheet.Stem; Entry = $sheet.Entry; Tiles = $tileCount })
}

# --- Icon_Sheet identity check -------------------------------------------------
$existing = Join-Path $ProjectRoot 'artifacts\icon-sheet\rects.json'
$fresh = Join-Path (Join-Path $ProjectRoot 'artifacts\icon-sheet\sheets\Icon_Sheet') 'rects.json'
$identity = 'skipped (existing rects.json not found)'
if (Test-Path $existing) {
    $a = (Get-FileHash -LiteralPath $existing -Algorithm SHA256).Hash
    $b = (Get-FileHash -LiteralPath $fresh -Algorithm SHA256).Hash
    if ($a -ne $b) {
        throw "Icon_Sheet identity check FAILED: $existing ($a) != $fresh ($b)"
    }
    $identity = "identical ($a)"
}

Write-Host ''
Write-Host '================ summary'
$summary | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
Write-Host "[check] Icon_Sheet rects vs artifacts\icon-sheet\rects.json: $identity"
