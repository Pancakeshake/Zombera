# Compare two git-status snapshots and classify the after-minus-before delta. READ-ONLY.
# OURS = paths listed in -Expected; FOREIGN = every other delta path (NEW since the before snapshot).
# An expected path is PRESENT when it is in the AFTER set; if it was already in BEFORE it is PRE-DIRTY
# (shared with an earlier unstaged edit) - reported separately, never a failure.
# PASS (exit 0) when every expected path is present AND no foreign path is under a melee-touched prefix.
param(
    [Parameter(Mandatory = $true)][string]$Before,
    [Parameter(Mandatory = $true)][string]$After,
    [Parameter(Mandatory = $true)][string]$Expected
)
$ErrorActionPreference = 'Stop'

function Get-StatusPath([string]$line) {
    if ($line.Length -lt 4) { return $null }
    $p = $line.Substring(3).Trim()
    if ($p -match '^"(.*)"$') { $p = $Matches[1].Replace('\"', '"') }
    $arrow = $p.IndexOf(' -> ')
    if ($arrow -ge 0) { $p = $p.Substring($arrow + 4).Trim().Trim('"') }
    if ([string]::IsNullOrWhiteSpace($p)) { return $null }
    return ($p -replace '\\', '/')
}

function Get-PathSet([string]$file) {
    $set = @{}
    if (-not (Test-Path $file)) { throw "snapshot not found: $file" }
    foreach ($line in Get-Content $file) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $p = Get-StatusPath $line
        if ($p) { $set[$p.ToLowerInvariant()] = $p }
    }
    return $set
}

$prefixes = @(
    'Assets/01_Game/05_Combat/',
    'Assets/01_Game/00_Framework/Core/Skills/',
    'Assets/01_Game/00_Framework/Core/Random/',
    'Assets/01_Game/00_Framework/Data/Scripts/',
    'Assets/01_Game/03_Characters/Stats/',
    'AgentScripts/melee/'
)
$exact = @(
    'Assets/01_Game/03_Characters/DirectControl/DirectControlEvents.cs',
    'Assets/02_Shared/Animations/Players/Player_Default.controller'
)
function Test-MeleeTouched([string]$path) {
    foreach ($prefix in $prefixes) {
        if ($path.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    foreach ($file in $exact) {
        if ($path.Equals($file, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

$beforeSet = Get-PathSet $Before
$afterSet = Get-PathSet $After
$delta = @()
foreach ($key in $afterSet.Keys) {
    if (-not $beforeSet.ContainsKey($key)) { $delta += $afterSet[$key] }
}
$delta = @($delta | Sort-Object)

$expectedList = @(Get-Content $Expected | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
    ForEach-Object { ($_ -replace '\\', '/').Trim() })
$expectedByKey = @{}
foreach ($p in $expectedList) { $expectedByKey[$p.ToLowerInvariant()] = $p }

$oursPresent = @()
$oursMissing = @()
$oursPreDirty = @()
foreach ($p in $expectedList) {
    $key = $p.ToLowerInvariant()
    if (-not $afterSet.ContainsKey($key)) { $oursMissing += $p; continue }
    $oursPresent += $p
    if ($beforeSet.ContainsKey($key)) { $oursPreDirty += $p }
}
$foreign = @($delta | Where-Object { -not $expectedByKey.ContainsKey($_.ToLowerInvariant()) })
$foreignMelee = @($foreign | Where-Object { Test-MeleeTouched $_ })
$foreignIgnored = @($foreign | Where-Object { -not (Test-MeleeTouched $_) })

Write-Host ("before={0} after={1} delta={2} expected={3}" -f $beforeSet.Count, $afterSet.Count, $delta.Count, $expectedList.Count)
Write-Host ("ours present={0} ours missing={1} ours pre-dirty={2} foreign ignored={3} foreign under melee prefixes={4}" -f `
    $oursPresent.Count, $oursMissing.Count, $oursPreDirty.Count, $foreignIgnored.Count, $foreignMelee.Count)
if ($oursPreDirty.Count -gt 0) {
    Write-Host '--- OURS PRE-DIRTY (shared with an earlier unstaged edit; not a failure) ---'
    $oursPreDirty | ForEach-Object { Write-Host $_ }
}
if ($foreignIgnored.Count -gt 0) {
    Write-Host '--- FOREIGN (ignored) ---'
    $foreignIgnored | ForEach-Object { Write-Host $_ }
}
if ($oursMissing.Count -gt 0) {
    Write-Host '--- OURS MISSING (FAIL) ---'
    $oursMissing | ForEach-Object { Write-Host $_ }
}
if ($foreignMelee.Count -gt 0) {
    Write-Host '--- FOREIGN UNDER MELEE PREFIXES (FAIL) ---'
    $foreignMelee | ForEach-Object { Write-Host $_ }
}
if ($oursMissing.Count -eq 0 -and $foreignMelee.Count -eq 0) { Write-Host 'PASS'; exit 0 }
Write-Host 'FAIL'
exit 1
