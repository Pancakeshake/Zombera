<#
  Slice one sheet with the project's own slicer, fully offline.

  What runs
  ---------
  1. tools/icon-sheet/harness compiles the UNMODIFIED
     Assets/Editor/CharacterCreatorUI/CharacterCreatorAtlasSlicer.cs (linked, not copied)
     against Unity's managed reference DLLs from the install in ProjectSettings/ProjectVersion.txt,
     decodes the sheet PNG, calls one of the slicer's existing public entry points and writes
     <OutDir>/rects.json.
  2. crop_tiles.py crops every rect from the original PNG (straight RGBA) to <OutDir>/tiles/tile_###.png.
  3. contact_sheet.py draws the numbered cyan rects on the full 1x sheet to
     <OutDir>/contact_numbered.png.

  NO UNITY. The harness never loads an editor, scene, AssetDatabase or native Unity runtime; it
  only links Unity's managed assemblies as reference/type metadata.

  Usage (from the project root):
      # original behaviour - Icon_Sheet.png into artifacts/icon-sheet
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\icon-sheet\Run-Slicer.ps1

      # another sheet, into its own folder
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\icon-sheet\Run-Slicer.ps1 `
          -Sheet Assets\Art\Icon_sheet_Top_Buttons.png `
          -OutDir artifacts\icon-sheet\sheets\Icon_sheet_Top_Buttons

  -Entry selects an EXISTING public entry point of the slicer:
      measure   CharacterCreatorAtlasSlicer.Measure(px, w, h)                  (default)
      colourkey CharacterCreatorAtlasSlicer.Measure(px, w, h, true)
      backdrop  CharacterCreatorAtlasSlicer.MeasureByBackdrop(px, w, h,
                    -MinLuminance, -MaxSaturation)
  Run-AllSheets.ps1 uses measure for all six sheets; colourkey/backdrop are for sheets whose
  backdrop really is the border colour or a bright colourless checker, not for bar_sheet.png
  (its semi-transparent grey haze is below the alpha cutoff, so measure already removes it).

  STAGING. In some sandboxes a spawned .NET/Python process may write under tools/icon-sheet but not
  under artifacts/. Everything is therefore produced in a temporary stage under tools/icon-sheet and
  copied into -OutDir by this shell, which keeps the output bytes identical.
#>
[CmdletBinding()]
param(
    [string]$ProjectRoot = '',
    [string]$Sheet = '',
    [string]$OutDir = '',
    [ValidateSet('measure', 'colourkey', 'backdrop')]
    [string]$Entry = 'measure',
    [double]$MinLuminance = 200,
    [int]$MaxSaturation = 40,
    [string]$UnityManagedDir = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

if (-not $ProjectRoot) {
    $ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
}
$ProjectRoot = (Resolve-Path $ProjectRoot).Path
if (-not $Sheet) { $Sheet = Join-Path $ProjectRoot 'Assets\Art\Icon_Sheet.png' }
$Sheet = (Resolve-Path $Sheet).Path

if (-not $OutDir) { $OutDir = Join-Path $ProjectRoot 'artifacts\icon-sheet' }
elseif (-not [System.IO.Path]::IsPathRooted($OutDir)) { $OutDir = Join-Path $ProjectRoot $OutDir }
$OutDir = [System.IO.Path]::GetFullPath($OutDir)

$TilesDir = Join-Path $OutDir 'tiles'
$RectsPath = Join-Path $OutDir 'rects.json'
$ContactPath = Join-Path $OutDir 'contact_numbered.png'
$HarnessProject = Join-Path $PSScriptRoot 'harness\IconSheetHarness.csproj'

# Temporary stage - see STAGING above.
$StageDir = Join-Path $PSScriptRoot ('_stage\' + [guid]::NewGuid().ToString('N'))
$StageTiles = Join-Path $StageDir 'tiles'
$StageRects = Join-Path $StageDir 'rects.json'
$StageContact = Join-Path $StageDir 'contact_numbered.png'

function Test-UnityManagedDir {
    param([string]$Dir)
    if (-not $Dir -or -not (Test-Path $Dir)) { return $false }
    foreach ($dll in @(
            'UnityEngine\UnityEngine.dll',
            'UnityEngine\UnityEngine.CoreModule.dll',
            'UnityEngine\UnityEngine.SharedInternalsModule.dll',
            'UnityEngine\UnityEngine.ImageConversionModule.dll',
            'UnityEngine\UnityEditor.dll',
            'UnityEngine\UnityEditor.CoreModule.dll')) {
        if (-not (Test-Path (Join-Path $Dir $dll))) { return $false }
    }
    return $true
}

function Resolve-UnityManagedDir {
    param([string]$Version, [string]$Override)

    if ($Override) {
        if (-not (Test-UnityManagedDir $Override)) {
            throw "UnityManagedDir does not contain the required Unity assemblies: $Override"
        }
        return (Resolve-Path $Override).Path
    }

    $candidates = New-Object System.Collections.Generic.List[string]

    # The project's own generated csproj records the exact install Unity used.
    $csproj = Join-Path $ProjectRoot 'Zombera.Editor.csproj'
    if (Test-Path $csproj) {
        try {
            [xml]$doc = Get-Content $csproj
            $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
            $ns.AddNamespace('m', 'http://schemas.microsoft.com/developer/msbuild/2003')
            $node = $doc.SelectSingleNode("//m:Reference[@Include='UnityEngine.CoreModule']/m:HintPath", $ns)
            if ($node) {
                # ...\Editor\Data\Managed\UnityEngine\UnityEngine.CoreModule.dll -> ...\Managed
                $candidates.Add((Split-Path (Split-Path $node.InnerText -Parent) -Parent))
            }
        } catch {
            Write-Verbose "Could not read ${csproj}: $($_.Exception.Message)"
        }
    }

    $hub = Join-Path $env:ProgramFiles 'Unity\Hub\Editor'
    if (Test-Path $hub) {
        foreach ($name in @($Version, "$Version-x86_64")) {
            if ($name) { $candidates.Add((Join-Path $hub "$name\Editor\Data\Managed")) }
        }
        # Any install whose folder starts with this exact version.
        foreach ($dir in Get-ChildItem $hub -Directory -ErrorAction SilentlyContinue |
                 Where-Object { $_.Name -eq $Version -or $_.Name -like "$Version-*" }) {
            $candidates.Add((Join-Path $dir.FullName 'Editor\Data\Managed'))
        }
    }

    foreach ($candidate in $candidates) {
        if (Test-UnityManagedDir $candidate) { return (Resolve-Path $candidate).Path }
    }

    throw "Could not find Unity $Version managed assemblies. Pass -UnityManagedDir <...\Editor\Data\Managed>."
}

# ---------------------------------------------------------------------------
if (-not (Test-Path $Sheet)) { throw "Sheet not found: $Sheet" }
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found on PATH.' }
if (-not (Get-Command python -ErrorAction SilentlyContinue)) { throw 'python not found on PATH.' }
& python -c "import PIL" 2>$null
if ($LASTEXITCODE -ne 0) { throw 'Pillow is required: python -m pip install pillow' }

$versionFile = Join-Path $ProjectRoot 'ProjectSettings\ProjectVersion.txt'
$version = (Select-String -Path $versionFile -Pattern '^m_EditorVersion:\s*(.+)$').Matches[0].Groups[1].Value.Trim()
$managed = Resolve-UnityManagedDir -Version $version -Override $UnityManagedDir

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
New-Item -ItemType Directory -Force -Path $StageTiles | Out-Null

Write-Host "[run] sheet        : $Sheet"
Write-Host "[run] out          : $OutDir"
Write-Host "[run] entry        : $Entry"
if ($Entry -eq 'backdrop') {
    Write-Host "[run] backdrop     : minLuminance=$MinLuminance maxSaturation=$MaxSaturation"
}
Write-Host "[run] unity version: $version"
Write-Host "[run] unity managed: $managed"

# 1. The real slicer, offline.
#    The harness resolves Unity's DLLs at run time from the same directory (no copy-local).
$env:ICON_SHEET_UNITY_MANAGED = $managed
& dotnet run --project $HarnessProject -c Release "-p:UnityManagedDir=$managed" -- `
    $Sheet $RectsPath $StageRects `
    --entry $Entry --min-luminance $MinLuminance --max-saturation $MaxSaturation
if ($LASTEXITCODE -ne 0) { throw "IconSheetHarness failed with exit code $LASTEXITCODE." }

if (Test-Path $StageRects) {
    # A sandbox may deny writes under artifacts/ to the spawned .NET process; the shell can.
    Copy-Item -LiteralPath $StageRects -Destination $RectsPath -Force
    Write-Host "[run] staged rects copied to $RectsPath"
}
if (-not (Test-Path $RectsPath)) { throw "rects.json was not produced: $RectsPath" }

# 2. Crop every tile from the ORIGINAL sheet (into the stage - python may not write OutDir).
& python (Join-Path $PSScriptRoot 'crop_tiles.py') --png $Sheet --rects $RectsPath --out $StageTiles
if ($LASTEXITCODE -ne 0) { throw "crop_tiles.py failed with exit code $LASTEXITCODE." }

# 3. Numbered 1x contact sheet (also staged).
& python (Join-Path $PSScriptRoot 'contact_sheet.py') --png $Sheet --rects $RectsPath --out $StageContact
if ($LASTEXITCODE -ne 0) { throw "contact_sheet.py failed with exit code $LASTEXITCODE." }

# Place the staged files, replacing the previous run's tiles for this OutDir only.
if (Test-Path $TilesDir) { Remove-Item -LiteralPath $TilesDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $TilesDir | Out-Null
Get-ChildItem -LiteralPath $StageTiles -File -Filter '*.png' |
    Copy-Item -Destination $TilesDir -Force
Copy-Item -LiteralPath $StageContact -Destination $ContactPath -Force
Remove-Item -LiteralPath $StageDir -Recurse -Force

$tileCount = ([regex]::Matches((Get-Content $RectsPath -Raw), '"index"\s*:')).Count
Write-Host ''
Write-Host "[done] tiles: $tileCount"
Write-Host "[done] rects: $RectsPath"
Write-Host "[done] tiles dir: $TilesDir"
Write-Host "[done] contact: $ContactPath"
