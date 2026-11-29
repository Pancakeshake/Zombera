<#
.SYNOPSIS
    Joins the live per-city population probe against the offline sandbox summary for seed 1 and writes compare.md.

.DESCRIPTION
    Reads artifacts\population\live-probe-per-city.json (written by AgentScripts\ProbePopulationPerCity.cs during
    the live slot) and artifacts\offline-world\sandbox\out\seed-1\summary.json, joins the two city lists by city
    id, and writes a Markdown report with per-city deltas, the live-only spatial clusters, and a verdict block.

    This script is read-only: it writes only the -OutputPath file (default
    artifacts\offline-world\sandbox\live\compare.md).

.EXAMPLE
    powershell -File tools\offline-world\sandbox\live\Compare-LivePopulation.ps1
#>
[CmdletBinding()]
param(
    [string] $LivePath = 'artifacts\population\live-probe-per-city.json',
    [string] $SandboxPath = 'artifacts\offline-world\sandbox\out\seed-1\summary.json',
    [string] $OutputPath = 'artifacts\offline-world\sandbox\live\compare.md'
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$invariant = [System.Globalization.CultureInfo]::InvariantCulture

function Resolve-RepoPath {
    param([string] $Path, [string] $Default)
    if ([string]::IsNullOrWhiteSpace($Path)) { $Path = $Default }
    if ([System.IO.Path]::IsPathRooted($Path)) { return $Path }
    return (Join-Path $repoRoot $Path)
}

function Format-Int {
    param([object] $Value)
    if ($null -eq $Value) { return '-' }
    return ([int] $Value).ToString($invariant)
}

function Format-Delta {
    param([int] $Live, [int] $Sandbox)
    $delta = $Live - $Sandbox
    if ($delta -gt 0) { return '+' + $delta.ToString($invariant) }
    return $delta.ToString($invariant)
}

function Format-Meters {
    param([object] $Value)
    if ($null -eq $Value) { return '-' }
    return ([double] $Value).ToString('0.0', $invariant)
}

function Format-Bounds {
    param([object] $Bounds)
    if ($null -eq $Bounds) { return '-' }
    return ('x {0}..{1}, z {2}..{3}' -f
        ([double] $Bounds.minX).ToString('0', $invariant),
        ([double] $Bounds.maxX).ToString('0', $invariant),
        ([double] $Bounds.minZ).ToString('0', $invariant),
        ([double] $Bounds.maxZ).ToString('0', $invariant))
}

function Format-Kinds {
    param([object] $Kinds)
    if ($null -eq $Kinds) { return '-' }
    $parts = @()
    foreach ($property in $Kinds.PSObject.Properties) { $parts += ('{0}={1}' -f $property.Name, $property.Value) }
    return ($parts -join ', ')
}

function Add-Row {
    param($Lines, [string[]] $Cells)
    $Lines.Add('| ' + ($Cells -join ' | ') + ' |')
}

$liveFile = Resolve-RepoPath $LivePath 'artifacts\population\live-probe-per-city.json'
$sandboxFile = Resolve-RepoPath $SandboxPath 'artifacts\offline-world\sandbox\out\seed-1\summary.json'
$outputFile = Resolve-RepoPath $OutputPath 'artifacts\offline-world\sandbox\live\compare.md'

foreach ($path in @($liveFile, $sandboxFile)) {
    if (-not (Test-Path -LiteralPath $path)) {
        Write-Host "missing input: $path"
        Write-Host 'Run the live slot first (see artifacts\offline-world\sandbox\live\RUNBOOK.md).'
        exit 1
    }
}

$live = Get-Content -LiteralPath $liveFile -Raw | ConvertFrom-Json
$sandbox = Get-Content -LiteralPath $sandboxFile -Raw | ConvertFrom-Json

if (-not $live.bootstrapped) {
    Write-Host "live probe did not bootstrap: $($live.line)"
    exit 1
}

$liveCities = @($live.cities)
$sandboxCities = @($sandbox.Cities)
$liveById = @{}
foreach ($city in $liveCities) { $liveById[[string] $city.id] = $city }
$sandboxById = @{}
foreach ($city in $sandboxCities) { $sandboxById[[string] $city.Id] = $city }

$matched = @($sandboxCities | Where-Object { $liveById.ContainsKey([string] $_.Id) })
$liveOnly = @($liveCities | Where-Object { -not $sandboxById.ContainsKey([string] $_.id) })
$sandboxOnly = @($sandboxCities | Where-Object { -not $liveById.ContainsKey([string] $_.Id) })
$spatial = @($liveCities | Where-Object { -not $_.named })
$spatialHouses = 0
foreach ($city in $spatial) { $spatialHouses += [int] $city.houses }
$liveOnlyHouses = 0
foreach ($city in $liveOnly) { $liveOnlyHouses += [int] $city.houses }

$liveTotal = $live.totals
$sandboxTotal = $sandbox.Totals
$seedMatches = ([int] $live.seed -eq [int] $sandbox.Seed)

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('# Live per-city population vs offline sandbox (seed 1)')
$lines.Add('')
$lines.Add(('- Generated: {0} UTC' -f (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss', $invariant)))
$lines.Add(('- Live probe: `{0}` (rect source `{1}`, collect {2} ms)' -f
    $liveFile, $live.rectSource, (Format-Meters $live.elapsedMs)))
$lines.Add(('- Sandbox summary: `{0}`' -f $sandboxFile))
$lines.Add('')
$lines.Add('## Verdict')
$lines.Add('')
$lines.Add('| Check | Live | Sandbox | Delta |')
$lines.Add('| --- | ---: | ---: | ---: |')
Add-Row $lines @('World seed', (Format-Int $live.seed), (Format-Int $sandbox.Seed),
    $(if ($seedMatches) { 'match' } else { 'MISMATCH' }))
Add-Row $lines @('Cities', (Format-Int $liveTotal.cities), (Format-Int $sandboxTotal.Cities),
    (Format-Delta ([int] $liveTotal.cities) ([int] $sandboxTotal.Cities)))
Add-Row $lines @('Houses', (Format-Int $liveTotal.houses), (Format-Int $sandboxTotal.Buildings),
    (Format-Delta ([int] $liveTotal.houses) ([int] $sandboxTotal.Buildings)))
Add-Row $lines @('Residential houses', (Format-Int $liveTotal.residentialHouses),
    (Format-Int $sandboxTotal.ResidentialBuildings),
    (Format-Delta ([int] $liveTotal.residentialHouses) ([int] $sandboxTotal.ResidentialBuildings)))
Add-Row $lines @('Persons / records', (Format-Int $liveTotal.persons), (Format-Int $sandboxTotal.Records),
    (Format-Delta ([int] $liveTotal.persons) ([int] $sandboxTotal.Records)))
Add-Row $lines @('Named site ids matched', (Format-Int $matched.Count), (Format-Int $sandboxCities.Count),
    (Format-Delta ([int] $matched.Count) ([int] $sandboxCities.Count)))
$lines.Add('')
$lines.Add('### What the delta is')
$lines.Add('')
$lines.Add(('- Live-only cities: **{0}** ({1}); their houses total **{2}**, of which **{3}** are in spatial clusters.' -f
    $liveOnly.Count, (($liveOnly | ForEach-Object { $_.id }) -join ', '), $liveOnlyHouses, $spatialHouses))
$lines.Add(('- Live houses outside every authored named site rect: **{0}**' -f
    (Format-Int $liveTotal.housesOutsideNamedRects)))
$lines.Add(('- Live named cities outside the authored rects: **{0}**' -f
    (@($liveCities | Where-Object { $_.named -and [int] $_.outsideNamedRects -gt 0 }).Count)))
$lines.Add(('- Live per-city persons sum equals `PopulationService.Persons`: **{0}**.' -f
    $(if ($liveTotal.personsMatchService) { 'yes' } else { 'NO' })))
$lines.Add(('- Sandbox cities with no live counterpart: **{0}**.' -f $sandboxOnly.Count))
$lines.Add('')
$lines.Add('## Named sites (joined by city id)')
$lines.Add('')
$lines.Add('| City | Id | Live houses | Sandbox | Delta | Live residential | Sandbox | Delta | Live persons | Sandbox | Delta | CitySeed |')
$lines.Add('| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |')
foreach ($sandboxCity in $sandboxCities) {
    $id = [string] $sandboxCity.Id
    $liveCity = $liveById[$id]
    if ($null -eq $liveCity) {
        Add-Row $lines @($sandboxCity.Name, ('`{0}`' -f $id), '-', (Format-Int $sandboxCity.Houses), '-',
            '-', (Format-Int $sandboxCity.ResidentialHouses), '-', '-', (Format-Int $sandboxCity.Persons), '-',
            'missing live')
        continue
    }

    $seedText = if ([int] $liveCity.citySeed -eq [int] $sandboxCity.CitySeed) { 'match' }
                else { ('live={0} sandbox={1}' -f $liveCity.citySeed, $sandboxCity.CitySeed) }
    Add-Row $lines @($sandboxCity.Name, ('`{0}`' -f $id),
        (Format-Int $liveCity.houses), (Format-Int $sandboxCity.Houses),
        (Format-Delta ([int] $liveCity.houses) ([int] $sandboxCity.Houses)),
        (Format-Int $liveCity.residentialHouses), (Format-Int $sandboxCity.ResidentialHouses),
        (Format-Delta ([int] $liveCity.residentialHouses) ([int] $sandboxCity.ResidentialHouses)),
        (Format-Int $liveCity.persons), (Format-Int $sandboxCity.Persons),
        (Format-Delta ([int] $liveCity.persons) ([int] $sandboxCity.Persons)), $seedText)
}

if ($spatial.Count -gt 0) {
    $lines.Add('')
    $lines.Add('## Live-only spatial clusters')
    $lines.Add('')
    $lines.Add('| Id | Houses | Residential | Persons | Residents | Outside named rects | Nearest named site | Distance (m) | Bounds | Kinds |')
    $lines.Add('| --- | ---: | ---: | ---: | ---: | ---: | --- | ---: | --- | --- |')
    foreach ($city in $spatial) {
        Add-Row $lines @(('`{0}`' -f $city.id), (Format-Int $city.houses),
            (Format-Int $city.residentialHouses), (Format-Int $city.persons),
            (Format-Int $city.residentRecords), (Format-Int $city.outsideNamedRects),
            ('`{0}`' -f $city.nearestNamedSite), (Format-Meters $city.nearestNamedRectMeters),
            (Format-Bounds $city.bounds), (Format-Kinds $city.houseKinds))
    }

    foreach ($city in $spatial) {
        $lines.Add('')
        $lines.Add(('**{0}** centre ({1}, {2}); houses:' -f
            $city.id, (Format-Meters $city.center.x), (Format-Meters $city.center.z)))
        $lines.Add('')
        $lines.Add('| House | X | Z | Kind | Archetype |')
        $lines.Add('| --- | ---: | ---: | --- | --- |')
        foreach ($house in @($city.sampleHouses)) {
            Add-Row $lines @(('`{0}`' -f $house.id), (Format-Meters $house.x), (Format-Meters $house.z),
                $house.kind, $house.archetype)
        }
    }
}

if ($liveOnly | Where-Object { $_.named }) {
    $lines.Add('')
    $lines.Add('## Live-only named cities')
    $lines.Add('')
    $lines.Add('| Id | Name | Houses | Persons | Outside named rects |')
    $lines.Add('| --- | --- | ---: | ---: | ---: |')
    foreach ($city in @($liveOnly | Where-Object { $_.named })) {
        Add-Row $lines @(('`{0}`' -f $city.id), $city.name, (Format-Int $city.houses),
            (Format-Int $city.persons), (Format-Int $city.outsideNamedRects))
    }
}

if ($sandboxOnly.Count -gt 0) {
    $lines.Add('')
    $lines.Add('## Sandbox cities missing from the live probe')
    $lines.Add('')
    $lines.Add('| Id | Name | Houses | Persons |')
    $lines.Add('| --- | --- | ---: | ---: |')
    foreach ($city in $sandboxOnly) {
        Add-Row $lines @(('`{0}`' -f $city.Id), $city.Name, (Format-Int $city.Houses),
            (Format-Int $city.Persons))
    }
}

$lines.Add('')
$lines.Add('## Method')
$lines.Add('')
$lines.Add('- The live probe is read-only. `PopulationService` publishes no per-city list, so the probe reads the private `_cities` list through reflection; it reads the authored named-site rectangles from the private `_source.Settlements` because `PopulationCityAssembler` has already replaced the city settlements'' bounds with house bounding boxes. No scene scan, no mutation, no spawning.')
$lines.Add('- A house is "inside a named rect" when `|x - cx| <= halfX && |z - cz| <= halfZ` for at least one authored site; the distance column is 0 inside a rect, otherwise the Euclidean gap to the nearest edge. `rectSource` in the live JSON says which rectangle set was used (`house-source-authored`, or `city-bounds-post-assembly` if the source was unavailable).')
$lines.Add('- Deltas are live minus sandbox, so a positive house delta is live houses the offline snapshot did not have. The sandbox `Totals.Buildings` / `ResidentialBuildings` / `Records` fields correspond to live `houses` / `residentialHouses` / `persons`.')
$lines.Add('- `citySeed` is the host''s FNV-1a `seed + (hash(cityId) & 0x7fffffff)` value, replicated in both the probe and this report. A match on a joined id means both sides generated that city from the same seed and id.')
$lines.Add('- The sandbox has no `spatial-N` cities because its recorded replica had all houses inside the 13 city-site rectangles; the live clusters are the extra houses the live session found outside those rectangles.')
$lines.Add('')
$lines.Add('## Files')
$lines.Add('')
$lines.Add(('- Live JSON: `{0}`' -f $liveFile))
$lines.Add(('- Sandbox JSON: `{0}`' -f $sandboxFile))
$lines.Add(('- This report: `{0}`' -f $outputFile))

$outputDirectory = Split-Path -Parent $outputFile
if (-not (Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}

[System.IO.File]::WriteAllText($outputFile, (($lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
Write-Host "wrote $outputFile"
Write-Host ('live seed={0} cities={1} houses={2} persons={3}; sandbox cities={4} houses={5} persons={6}' -f
    $live.seed, $liveTotal.cities, $liveTotal.houses, $liveTotal.persons,
    $sandboxTotal.Cities, $sandboxTotal.Buildings, $sandboxTotal.Records)
