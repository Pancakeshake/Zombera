#requires -Version 5.1
<#
    Builds artifacts\melee\p1\melee-catalog.json and catalog-check.md from the P1 source.

    The catalog is parsed out of p1\src (CombatSwingCatalog*.cs), then every row is checked against
    LIVE: the Animator state (player or zombie controller), the state motion GUID, the clip .meta GUID
    and the clip length. Rows flagged RequiresNewState are reported, not failed.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$p1Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$labRoot = Split-Path -Parent $p1Root
$wtRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$liveRoot = 'A:\Zombera'
$srcDir = Join-Path $p1Root 'src'
$outDir = Join-Path $wtRoot 'artifacts\melee\p1'

$catalogPath = Join-Path $srcDir 'Assets\01_Game\05_Combat\Management\CombatSwingCatalog.cs'
$meleePath = Join-Path $srcDir 'Assets\01_Game\05_Combat\Management\CombatSwingCatalog.Melee.cs'
$registryPath = Join-Path $srcDir 'Assets\01_Game\05_Combat\Visuals\CombatAttackPresentationRegistry.cs'
$defaultsPath = Join-Path $srcDir 'Assets\01_Game\05_Combat\Core\Melee\MeleeWeaponDefaults.cs'

$playerController = Join-Path $liveRoot 'Assets\02_Shared\Animations\Players\Player_Default.controller'
$zombieController = Join-Path $liveRoot 'Assets\02_Shared\Animations\Zombies\Zombie_Default.controller'

$singleline = [System.Text.RegularExpressions.RegexOptions]::Singleline

function Parse-Float([string]$Value) {
    return [double]::Parse($Value, [System.Globalization.CultureInfo]::InvariantCulture)
}

function Get-StyleValues {
    $text = Get-Content $registryPath -Raw
    $start = $text.IndexOf('enum CombatAttackStyle')
    $open = $text.IndexOf('{', $start)
    $close = $text.IndexOf('}', $open)
    $body = $text.Substring($open + 1, $close - $open - 1)
    $map = @{}
    foreach ($match in [regex]::Matches($body, '(?m)^\s*([A-Za-z_]\w*)\s*=\s*(\d+)\s*,?\s*$')) {
        $map[$match.Groups[1].Value] = [int]$match.Groups[2].Value
    }
    return $map
}

function Get-ClipGuid([string]$ClipPath) {
    $meta = Join-Path $liveRoot ($ClipPath + '.meta')
    if (-not (Test-Path $meta)) { return $null }
    $match = [regex]::Match((Get-Content $meta -Raw), 'guid:\s*([0-9a-f]{32})')
    if ($match.Success) { return $match.Groups[1].Value }
    return $null
}

function Get-ClipLength([string]$ClipPath) {
    $anim = Join-Path $liveRoot $ClipPath
    if (-not (Test-Path $anim)) { return $null }
    $text = Get-Content $anim -Raw
    $start = [regex]::Match($text, 'm_StartTime:\s*(-?[0-9]+(?:\.[0-9]+)?)')
    $stop = [regex]::Match($text, 'm_StopTime:\s*(-?[0-9]+(?:\.[0-9]+)?)')
    if (-not $start.Success -or -not $stop.Success) { return $null }
    return (Parse-Float $stop.Groups[1].Value) - (Parse-Float $start.Groups[1].Value)
}

function Get-StateMotionGuid([string]$ControllerText, [string]$StateName) {
    $pattern = 'm_Name: ' + [regex]::Escape($StateName) + '\r?\n(?:(?!m_Name:).)*?m_Motion: \{fileID: -?\d+, guid: ([0-9a-f]{32}), type: \d+\}'
    $match = [regex]::Match($ControllerText, $pattern, $singleline)
    if ($match.Success) { return $match.Groups[1].Value }
    return $null
}

function Get-ClipConstants {
    $text = (Get-Content $catalogPath -Raw) + "`n" + (Get-Content $meleePath -Raw)
    $map = @{}
    foreach ($match in [regex]::Matches($text, 'public const float (\w+) = ([0-9.]+)f;')) {
        $map[$match.Groups[1].Value] = Parse-Float $match.Groups[2].Value
    }
    return $map
}

function Resolve-SecondsToken([string]$Token, [hashtable]$Constants) {
    if ($Token -match '^[0-9]') { return Parse-Float ($Token.TrimEnd('f')) }
    if ($Constants.ContainsKey($Token)) { return [double]$Constants[$Token] }
    throw "Unresolved clip-seconds token: $Token"
}

# --- catalog rows -----------------------------------------------------------

$styles = Get-StyleValues
$constants = Get-ClipConstants
$rowsByStyle = [ordered]@{}

$catalogText = Get-Content $catalogPath -Raw
foreach ($match in [regex]::Matches($catalogText,
        '(?<![A-Za-z_])Row\(\s*CombatAttackStyle\.(\w+),\s*"([^"]*)",\s*(?:"([^"]*)"|string\.Empty),\s*"([^"]*)",\s*([0-9.]+)f,')) {
    $style = $match.Groups[1].Value
    $rowsByStyle[$style] = [ordered]@{
        style = $style
        styleInt = $styles[$style]
        stateName = $match.Groups[2].Value
        clipPath = $match.Groups[4].Value
        clipSeconds = Parse-Float $match.Groups[5].Value
        requiresNewState = $false
    }
}

$meleeText = Get-Content $meleePath -Raw
foreach ($match in [regex]::Matches($meleeText,
        'MeleeRow\(CombatAttackStyle\.(\w+),\s*MeleeClass\.(\w+),\s*"([^"]*)",\s*"([^"]*)",\s*([0-9.]+f|[A-Za-z_]\w*),\s*(true|false)\)',
        $singleline)) {
    $style = $match.Groups[1].Value
    $rowsByStyle[$style] = [ordered]@{
        style = $style
        styleInt = $styles[$style]
        meleeClass = $match.Groups[2].Value
        stateName = $match.Groups[3].Value
        clipPath = $match.Groups[4].Value
        clipSeconds = Resolve-SecondsToken $match.Groups[5].Value $constants
        requiresNewState = $match.Groups[6].Value -eq 'true'
    }
}

foreach ($match in [regex]::Matches($meleeText,
        'case CombatAttackStyle\.(\w+):\s*RowData\(row,\s*MeleeClass\.(\w+),\s*([0-9.]+)f,\s*([0-9.f,\s]+)\);\s*break;',
        $singleline)) {
    $style = $match.Groups[1].Value
    if (-not $rowsByStyle.Contains($style)) { continue }
    $row = $rowsByStyle[$style]
    $row.meleeClass = $match.Groups[2].Value
    $row.staminaCost = Parse-Float $match.Groups[3].Value
    $fractions = @()
    foreach ($fraction in [regex]::Matches($match.Groups[4].Value, '([0-9]+\.[0-9]+)f')) {
        $fractions += Parse-Float $fraction.Groups[1].Value
    }
    $row.hitFractions = $fractions
}

$playerText = Get-Content $playerController -Raw
$zombieText = Get-Content $zombieController -Raw
$catalogRows = @()
$order = $styles.GetEnumerator() | Sort-Object Value
foreach ($pair in $order) {
    if (-not $rowsByStyle.Contains($pair.Key)) { continue }
    $row = $rowsByStyle[$pair.Key]
    if (-not $row.Contains('meleeClass')) { $row.meleeClass = 'Unarmed' }
    if (-not $row.Contains('staminaCost')) { $row.staminaCost = 0 }
    if (-not $row.Contains('hitFractions')) { $row.hitFractions = @(0.45) }
    $row.playbackSpeed = 1

    $isZombie = $pair.Key.StartsWith('Zombie')
    $controllerText = if ($isZombie) { $zombieText } else { $playerText }
    $row.controller = if ($isZombie) { 'Zombie_Default.controller' } else { 'Player_Default.controller' }
    $row.stateExists = $null -ne (Get-StateMotionGuid $controllerText $row.stateName)
    $row.motionGuid = Get-StateMotionGuid $controllerText $row.stateName
    $row.clipExists = Test-Path (Join-Path $liveRoot $row.clipPath)
    $row.clipGuid = Get-ClipGuid $row.clipPath
    $row.motionGuidMatches = ($null -ne $row.motionGuid -and $row.motionGuid -eq $row.clipGuid)
    $row.clipLengthSeconds = Get-ClipLength $row.clipPath
    $row.deltaMs = if ($null -ne $row.clipLengthSeconds) {
        [math]::Round(($row.clipLengthSeconds - $row.clipSeconds) * 1000.0, 3)
    } else { $null }

    $fractionOk = $true
    $previous = 0.0
    foreach ($fraction in $row.hitFractions) {
        if ($fraction -le 0.0 -or $fraction -ge 1.0 -or $fraction -le $previous) { $fractionOk = $false }
        $previous = $fraction
    }
    $row.fractionsOk = $fractionOk

    if (-not $row.clipExists) { $row.status = 'FAIL clip missing' }
    elseif (-not $fractionOk) { $row.status = 'FAIL fractions' }
    elseif ($null -eq $row.clipLengthSeconds -or [math]::Abs($row.deltaMs) -gt 1.0) { $row.status = 'FAIL length' }
    elseif (-not $row.stateExists -and $row.requiresNewState) { $row.status = 'FLAG RequiresNewState' }
    elseif (-not $row.stateExists) { $row.status = 'FAIL state missing' }
    elseif (-not $row.motionGuidMatches) { $row.status = 'FAIL guid mismatch' }
    else { $row.status = 'OK' }

    $catalogRows += [pscustomobject]$row
}

# --- weapon defaults --------------------------------------------------------

$defaultsText = Get-Content $defaultsPath -Raw
$defaultConstants = @{}
foreach ($match in [regex]::Matches($defaultsText, 'public const int (\w+) = (\d+);')) {
    $defaultConstants[$match.Groups[1].Value] = [int]$match.Groups[2].Value
}

$styleNameByValue = @{}
foreach ($pair in $styles.GetEnumerator()) { $styleNameByValue[$pair.Value] = $pair.Key }

function Resolve-Style([string]$Token) {
    if ($Token -match '^\d+$') { return [int]$Token }
    if ($defaultConstants.ContainsKey($Token)) { return $defaultConstants[$Token] }
    throw "Unresolved style token: $Token"
}

$defaults = @()
foreach ($match in [regex]::Matches($defaultsText,
        'new\("([^"]+)",\s*MeleeDataRoot \+ "([^"]+)",\s*MeleeDataRoot \+ "([^"]+)",\s*MeleeClass\.(\w+),\s*(true|false),\s*(\d+),\s*([0-9.]+)f,\s*([0-9.]+)f,\s*(\w+),\s*(\w+),\s*TakedownKind\.(\w+),\s*MeleeHoldStyle\.(\w+),\s*(\d+)\)',
        $singleline)) {
    $itemId = $match.Groups[1].Value
    $itemPath = 'Assets/01_Game/05_Combat/Weapons/Melee/' + $match.Groups[2].Value
    $weaponDataPath = 'Assets/01_Game/05_Combat/Weapons/Melee/' + $match.Groups[3].Value
    $lightStyle = Resolve-Style $match.Groups[9].Value
    $heavyStyle = Resolve-Style $match.Groups[10].Value
    $itemText = if (Test-Path (Join-Path $liveRoot $itemPath)) { Get-Content (Join-Path $liveRoot $itemPath) -Raw } else { '' }
    $weaponText = if (Test-Path (Join-Path $liveRoot $weaponDataPath)) { Get-Content (Join-Path $liveRoot $weaponDataPath) -Raw } else { '' }
    $defaults += [pscustomobject][ordered]@{
        itemId = $itemId
        itemPath = $itemPath
        weaponDataPath = $weaponDataPath
        meleeClass = $match.Groups[4].Value
        twoHanded = $match.Groups[5].Value -eq 'true'
        requiredStrength = [int]$match.Groups[6].Value
        weightKg = Parse-Float $match.Groups[7].Value
        weightInferred = $true
        reachMeters = Parse-Float $match.Groups[8].Value
        lightStyle = $lightStyle
        lightStyleName = $styleNameByValue[$lightStyle]
        heavyStyle = $heavyStyle
        heavyStyleName = $styleNameByValue[$heavyStyle]
        takedown = $match.Groups[11].Value
        holdStyle = $match.Groups[12].Value
        sheathSlot = [int]$match.Groups[13].Value
        itemAssetExists = Test-Path (Join-Path $liveRoot $itemPath)
        itemIdMatches = $itemText.Contains('itemId: ' + $itemId)
        weaponDataAssetExists = Test-Path (Join-Path $liveRoot $weaponDataPath)
        weaponIdMatches = $weaponText.Contains('weaponId: ' + $itemId + '_default')
    }
}

# --- write outputs ----------------------------------------------------------

$payload = [ordered]@{
    generatedUtc = (Get-Date).ToUniversalTime().ToString('o')
    source = 'tools/offline-melee/p1/src'
    live = $liveRoot
    styles = [ordered]@{}
    rows = $catalogRows
    weaponDefaults = $defaults
}
foreach ($pair in ($styles.GetEnumerator() | Sort-Object Value)) { $payload.styles[$pair.Key] = $pair.Value }

New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$json = $payload | ConvertTo-Json -Depth 12
[System.IO.File]::WriteAllText((Join-Path $outDir 'melee-catalog.json'), $json + "`r`n", (New-Object System.Text.UTF8Encoding($false)))

$md = New-Object System.Collections.Generic.List[string]
$md.Add('# Melee P1 catalog check')
$md.Add('')
$md.Add(('Generated {0}. Source `{1}`; LIVE `{2}`.' -f $payload.generatedUtc, $payload.source, $liveRoot))
$md.Add('')
$md.Add('## Catalog rows')
$md.Add('')
$md.Add('| # | Style | Class | State | Controller | Clip | Clip s | Row s | Delta ms | State | GUID | Fractions | Status |')
$md.Add('|---:|---|---|---|---|---|---:|---:|---:|---|---|---|---|')
foreach ($row in $catalogRows) {
    $stateText = if ($row.stateExists) { 'yes' } else { 'no' }
    $guidText = if ($row.motionGuidMatches) { 'match' } elseif ($row.requiresNewState -and -not $row.stateExists) { 'n/a' } else { 'MISMATCH' }
    $fractionText = ($row.hitFractions | ForEach-Object { $_.ToString('0.####', [System.Globalization.CultureInfo]::InvariantCulture) }) -join ' / '
    $md.Add(('| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} | {8} | {9} | {10} | {11} | {12} |' -f `
        $row.styleInt, $row.style, $row.meleeClass, $row.stateName, $row.controller, (Split-Path $row.clipPath -Leaf), `
        $row.clipLengthSeconds, $row.clipSeconds, $row.deltaMs, $stateText, $guidText, $fractionText, $row.status))
}

$flagged = @($catalogRows | Where-Object { $_.requiresNewState })
$md.Add('')
$md.Add(('Rows flagged RequiresNewState: {0}.' -f $(if ($flagged.Count -eq 0) { 'none' } else { ($flagged | ForEach-Object { $_.style + ' -> ' + $_.stateName }) -join ', ' })))
$md.Add('')
$md.Add('The player controller still carries a stale `Attack` state whose motion is `Armature_Punch_Jab`; the zombie rows are checked against `Zombie_Default.controller`, where `Attack`/`AttackAlt` resolve to `Zombie_Bite`/`Zombie_Scratch`.')
$md.Add('')
$md.Add('## Weapon defaults')
$md.Add('')
$md.Add('| Item id | Class | 2H | Req Str | Weight kg | Reach m | Light | Heavy | Takedown | Hold | Sheath slot | Item asset | WeaponData |')
$md.Add('|---|---|---|---:|---:|---:|---|---|---|---|---:|---|---|')
foreach ($weapon in $defaults) {
    $md.Add(('| {0} | {1} | {2} | {3} | {4} (INFERRED) | {5} | {6} | {7} | {8} | {9} | {10} | {11} | {12} |' -f `
        $weapon.itemId, $weapon.meleeClass, $weapon.twoHanded, $weapon.requiredStrength, $weapon.weightKg, $weapon.reachMeters, `
        $weapon.lightStyleName, $weapon.heavyStyleName, $weapon.takedown, $weapon.holdStyle, $weapon.sheathSlot, `
        $(if ($weapon.itemAssetExists -and $weapon.itemIdMatches) { 'OK' } else { 'FAIL' }), `
        $(if ($weapon.weaponDataAssetExists -and $weapon.weaponIdMatches) { 'OK' } else { 'FAIL' })))
}
$md.Add('')
$md.Add('All five weights are INFERRED (no authored swing weight exists in LIVE). Sheath slots are `WeaponSlot` ints: Hand_R=0, Hand_L=1, Back=2, Hip_R=3, Hip_L=4. Katana''s 4 is the one authored LIVE value (`Katana.asset: sheathedSlot: 4`).')
$md.Add('')
$md.Add('PLAN §2 lists improvised light/heavy as `Sword_Light_B`/`Sword_Heavy_A`; this P1 follows the explicit P1 instruction (`Attack_SwordSlash` / `Attack_Sword_LightB`), so the rows are 0.367 s / 0.433 s rather than PLAN §1''s 0.433 s / 0.733 s. Flagged here, not silently changed.')
$md.Add('')
$md.Add('The LIVE `Assets/01_Game/05_Combat/Resources/CombatSwingCatalog.asset` still holds the 13 pre-P1 rows, so at runtime `CombatSwingCatalog.Rows` serves the asset and not the six new code rows. P1 deliberately does not edit that YAML; PLAN §8 P4 refreshes it from `CreateDefaultRows()`.')
$md.Add('')

[System.IO.File]::WriteAllText((Join-Path $outDir 'catalog-check.md'), (($md -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))

$failCount = @($catalogRows | Where-Object { $_.status -like 'FAIL*' }).Count
Write-Host ("wrote melee-catalog.json ({0} rows, {1} weapon defaults) and catalog-check.md; failures: {2}" -f $catalogRows.Count, $defaults.Count, $failCount)
if ($failCount -gt 0) { exit 1 }
exit 0
