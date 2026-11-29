<#
.SYNOPSIS
    Generates data\archetype-storeys.json from the live HousePlanAsset YAML (read-only, no Unity).

.DESCRIPTION
    The live host derives HouseRecord.Storeys from HouseInstance.StoreyCount, which is
    HousePlanAsset._plan.storeyCount (HouseInstance.cs:35 -> HouseRegistryPopulationSource.cs:207-211).
    Each baked plan asset under Assets\02_Shared\Proxies\HouseChunks is a plain ScriptableObject YAML, so the
    value can be read without opening the Editor. This script parses those files and writes the archetype ->
    storeys table the sandbox loads behind `--storeys data`.

    It also reads the recorded seed-1 city layout (read-only) and lists any archetype that has no plan, so
    "no data" is reported per archetype instead of being guessed.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-world\sandbox\data\Generate-ArchetypeStoreys.ps1
#>
[CmdletBinding()]
param(
    [string] $RepoRoot = '',
    [string] $Out = ''
)

$ErrorActionPreference = 'Stop'
$invariant = [System.Globalization.CultureInfo]::InvariantCulture

if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
}
if ([string]::IsNullOrWhiteSpace($Out)) {
    $Out = Join-Path $PSScriptRoot 'archetype-storeys.json'
}

$planRoot = Join-Path $RepoRoot 'Assets\02_Shared\Proxies\HouseChunks'
if (-not (Test-Path -LiteralPath $planRoot)) { throw "plan assets missing: $planRoot" }

function ConvertTo-RelativePath {
    param([string] $FullPath)
    $root = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd('\') + '\'
    $full = [System.IO.Path]::GetFullPath($FullPath)
    if ($full.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $full.Substring($root.Length).Replace('\', '/')
    }
    return $full
}

# One plan asset = one archetype. Keys are unique in HousePlanAsset._archetypeKey (the field HouseIdentity
# resolves its plan by), so a duplicate is a data error, not something to silently overwrite.
$archetypes = [ordered]@{}
$duplicates = New-Object System.Collections.Generic.List[string]
foreach ($file in Get-ChildItem -LiteralPath $planRoot -Recurse -Filter '*_Plan.asset' | Sort-Object FullName) {
    $text = Get-Content -LiteralPath $file.FullName -Raw
    $key = [regex]::Match($text, '(?m)^  _archetypeKey: (.+?)\s*$').Groups[1].Value
    $storeys = [regex]::Match($text, '(?m)^    storeyCount: (-?\d+)\s*$').Groups[1].Value
    $width = [regex]::Match($text, '(?m)^    width: (\d+)\s*$').Groups[1].Value
    $depth = [regex]::Match($text, '(?m)^    depth: (\d+)\s*$').Groups[1].Value
    $cell = [regex]::Match($text, '(?m)^    cellSize: ([\d.]+)\s*$').Groups[1].Value
    if ([string]::IsNullOrEmpty($key) -or [string]::IsNullOrEmpty($storeys)) {
        throw "could not read _archetypeKey/storeyCount from $($file.FullName)"
    }

    if ($archetypes.Contains($key)) { $duplicates.Add($key) }
    $archetypes[$key] = [ordered]@{
        storeys   = [int] $storeys
        planAsset = [System.IO.Path]::GetFileNameWithoutExtension($file.Name)
        width     = [int] $width
        depth     = [int] $depth
        cellSize  = [double]::Parse($cell, $invariant)
        source    = (ConvertTo-RelativePath $file.FullName)
    }
}

# Seed-1 coverage: which archetypes the recorded layout actually uses, and which of those have no plan.
$coverage = [ordered]@{
    layout = 'artifacts/offline-world/city-layout/seed-1/buildings.json'
    buildings = 0
    distinctArchetypes = 0
    missingFromPlanData = @()
    residentialDistinct = 0
    residentialStoreys = [ordered]@{}
}
$layoutPath = Join-Path $RepoRoot 'artifacts\offline-world\city-layout\seed-1\buildings.json'
if (Test-Path -LiteralPath $layoutPath) {
    $layout = Get-Content -LiteralPath $layoutPath -Raw | ConvertFrom-Json
    $counts = @{}
    foreach ($building in $layout.buildings) {
        $id = [string] $building.entryId
        if (-not $counts.ContainsKey($id)) { $counts[$id] = 0 }
        $counts[$id]++
    }

    $coverage.buildings = $layout.buildings.Count
    $coverage.distinctArchetypes = $counts.Count
    $missing = @()
    foreach ($id in ($counts.Keys | Sort-Object)) {
        if (-not $archetypes.Contains($id)) { $missing += [ordered]@{ archetype = $id; buildings = $counts[$id] } }
    }
    $coverage.missingFromPlanData = $missing
    $residential = @($counts.Keys | Where-Object { $_ -like 'Residential*' } | Sort-Object)
    $coverage.residentialDistinct = $residential.Count
    foreach ($id in $residential) {
        if (-not $archetypes.Contains($id)) { continue }
        $storeys = [string] $archetypes[$id].storeys
        if (-not $coverage.residentialStoreys.Contains($storeys)) {
            $coverage.residentialStoreys[$storeys] = 0
        }
        $coverage.residentialStoreys[$storeys]++
    }
}

$document = [ordered]@{
    source = 'Assets/02_Shared/Proxies/HouseChunks/**/*_Plan.asset (HousePlanAsset ScriptableObject YAML, read-only)'
    resolution = 'HousePlanAsset._archetypeKey -> HousePlanAsset._plan.storeyCount (same value HouseInstance.StoreyCount reads)'
    generatedBy = 'tools/offline-world/sandbox/data/Generate-ArchetypeStoreys.ps1'
    generatedAtUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', $invariant)
    archetypeCount = $archetypes.Count
    duplicateArchetypeKeys = @($duplicates | Sort-Object -Unique)
    archetypes = $archetypes
    seed1Coverage = $coverage
}

$directory = Split-Path -Parent $Out
if (-not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Path $directory -Force | Out-Null }
$json = ($document | ConvertTo-Json -Depth 8) + "`n"
[System.IO.File]::WriteAllText($Out, $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ('wrote {0}: {1} archetypes, {2} seed-1 archetypes, missing plan data: {3}' -f
    $Out, $archetypes.Count, $coverage.distinctArchetypes, $coverage.missingFromPlanData.Count)
