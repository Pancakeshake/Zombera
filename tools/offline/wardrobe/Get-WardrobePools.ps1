<#
.SYNOPSIS
    Offline pre-flight for UmaCivilianBaker.BuildWardrobePools (no Unity).

.DESCRIPTION
    Re-implements the bake-time filter over the shipped clothing recipes:
        AssetDatabase.FindAssets("t:UMAWardrobeRecipe", ClothingRoot)
        + skip recipe.disabled
        + IsCompatibleRace(recipe.compatibleRaces, raceName)   (empty list == all races)
        + skip control/test recipes (*_Control* name, or a control/test FOLDER)
        + skip empty / "None" / "Hair" / "Beard" wardrobeSlot
        + one recipe per ASSET (relative path) per slot, pools sorted Ordinal
    Then reports slot -> recipe names per race and flags the pre-flight questions
    in the checks2 wardrobe brief.

    BuildCrowdProfile also refuses a pick whose UMA body slot is already worn, so
    the report lists cross-slot body-slot collisions and that they are single-pick.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\offline\wardrobe\Get-WardrobePools.ps1
#>
[CmdletBinding()]
param(
    [string] $ProjectPath  = 'A:\Zombera',
    [string] $ClothingRoot = 'Assets/01_Game/03_Characters/Clothing',
    [string] $CatalogPath  = 'Assets/Resources/CharacterAppearanceCatalog.asset',
    [string] $RegistryPath = 'A:\Zombera-grandplan\Assets\Editor\UmaContent\UmaContentPipelineRegistry.cs',
    [string[]] $Races      = @('HumanMale', 'HumanFemale')
)

$ErrorActionPreference = 'Stop'
$assetsRoot = Join-Path $ProjectPath 'Assets'
$clothingAbs = Join-Path $ProjectPath ($ClothingRoot -replace '/', '\')
if (-not (Test-Path $clothingAbs)) { throw "ClothingRoot not found: $clothingAbs" }

# ---------------------------------------------------------------- YAML helpers
function Get-Field([string] $Text, [string] $Name) {
    $m = [regex]::Match($Text, "(?m)^  " + [regex]::Escape($Name) + ":[ \t]*(.*?)\r?$")
    if (-not $m.Success) { return $null }
    return $m.Groups[1].Value.Trim()
}

function Get-ListField([string] $Text, [string] $Name) {
    $lines = $Text -split "\r?\n"
    $idx = -1
    $inline = ''
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match ("^  " + [regex]::Escape($Name) + ":(.*)$")) {
            $idx = $i
            $inline = $Matches[1].Trim()
            break
        }
    }
    if ($idx -lt 0) { return @() }
    if ($inline -and $inline -ne '[]') {
        if ($inline.StartsWith('[')) {
            $inner = $inline.Trim('[', ']').Trim()
            if (-not $inner) { return @() }
            return @($inner -split ',' | ForEach-Object { $_.Trim().Trim("'", '"') } | Where-Object { $_ })
        }
        return @($inline.Trim("'", '"'))
    }
    $out = @()
    for ($j = $idx + 1; $j -lt $lines.Count; $j++) {
        $line = $lines[$j]
        if ($line -match '^  - (.*)$') {
            $value = $Matches[1].Trim().Trim("'", '"')
            if ($value) { $out += $value }
            continue
        }
        if ($line -match '^\s*$') { continue }
        break
    }
    return $out
}

# Mirror of UmaCivilianBaker.IsControlOrTestRecipe: a *_Control* NAME or a control/test FOLDER.
function Test-ControlOrTestRecipe($Recipe) {
    if ($Recipe.Name -and ($Recipe.Name -like '*_Control*')) { return $true }
    $segments = @($Recipe.RelPath -split '\\')
    for ($i = 0; $i -lt ($segments.Count - 1); $i++) {
        if ($segments[$i] -match '(?i)control|test') { return $true }
    }
    return $false
}

# ---------------------------------------------------------------- load recipes
$recipeFiles = @()
foreach ($file in Get-ChildItem $clothingAbs -Recurse -Filter *.asset -File) {
    $text = [System.IO.File]::ReadAllText($file.FullName)
    if ($text -notmatch 'm_EditorClassIdentifier: UMA_Core::UMA\.CharacterSystem\.UMAWardrobeRecipe') { continue }
    $guid = ''
    $metaPath = $file.FullName + '.meta'
    if (Test-Path $metaPath) {
        $guid = [regex]::Match([System.IO.File]::ReadAllText($metaPath), 'guid: ([0-9a-f]+)').Groups[1].Value
    }
    $recipeFiles += [pscustomobject]@{
        Name       = Get-Field $text 'm_Name'
        Slot       = Get-Field $text 'wardrobeSlot'
        UmaSlotId  = [regex]::Match($text, '"slotsV3":\[\{"id":"([^"]+)"').Groups[1].Value
        Disabled   = (Get-Field $text 'disabled') -eq '1'
        Races      = @(Get-ListField $text 'compatibleRaces')
        Hides      = @(Get-ListField $text 'Hides')
        HideTags   = @(Get-ListField $text 'HideTags')
        Suppress   = @(Get-ListField $text 'suppressWardrobeSlots')
        Appended   = (Get-Field $text 'Appended')
        NoAutoAdd  = (Get-Field $text 'noAutoAdd')
        Guid       = $guid
        Path       = $file.FullName
        RelPath    = $file.FullName.Substring($clothingAbs.Length + 1)
    }
}

# ---------------------------------------------------------------- the filter (mirror of BuildWardrobePools)
$skipSlots = @('None', 'Hair', 'Beard')
$pools = @{}
foreach ($race in $Races) { $pools[$race] = @{} }

$eligible = @()
$excludedControl = @()
$seenAssets = @{}   # per race, keyed by ASSET (rel path) -- NOT by name
foreach ($recipe in $recipeFiles) {
    if ($recipe.Disabled) { continue }
    if (Test-ControlOrTestRecipe $recipe) { $excludedControl += $recipe; continue }
    $compat = @($recipe.Races)
    $slot = $recipe.Slot
    if ([string]::IsNullOrEmpty($slot) -or ($skipSlots -contains $slot)) { continue }
    $eligible += $recipe
    foreach ($race in $Races) {
        $isRace = ($compat.Count -eq 0)
        if (-not $isRace) {
            foreach ($c in $compat) { if ([string]::Equals($c, $race, [System.StringComparison]::OrdinalIgnoreCase)) { $isRace = $true; break } }
        }
        if (-not $isRace) { continue }
        if (-not $pools[$race].ContainsKey($slot)) { $pools[$race][$slot] = New-Object System.Collections.ArrayList }
        $assetKey = $race + '|' + $recipe.RelPath
        if (-not $seenAssets.ContainsKey($assetKey)) {
            $seenAssets[$assetKey] = $true
            [void]$pools[$race][$slot].Add($recipe)
        }
    }
}

# Ordinal sort, matching pool.Sort(string.CompareOrdinal)
foreach ($race in $Races) {
    foreach ($slot in @($pools[$race].Keys)) {
        $pools[$race][$slot] = @($pools[$race][$slot] | Sort-Object -Property @{ Expression = { $_.Name } } -CaseSensitive)
    }
}

# ---------------------------------------------------------------- registry + catalog
$torsoItems = @()
if (Test-Path $RegistryPath) {
    $reg = [System.IO.File]::ReadAllText($RegistryPath)
    $block = [regex]::Match($reg, '(?s)ItemsHidingTorso\s*=\s*new\(\)\s*\{(.*?)\};')
    if ($block.Success) { $torsoItems = @([regex]::Matches($block.Groups[1].Value, '"([^"]+)"') | ForEach-Object { $_.Groups[1].Value }) }
}

$knownSlots = @()
$slotMapPath = Join-Path 'A:\Zombera-grandplan' 'Assets\01_Game\06_Inventory\Equipment\UmaWardrobeSlotMap.cs'
if (Test-Path $slotMapPath) {
    $mapText = [System.IO.File]::ReadAllText($slotMapPath)
    $m = [regex]::Match($mapText, '(?s)KnownWardrobeSlots\s*=\s*new\[\]\s*\{(.*?)\};')
    if ($m.Success) { $knownSlots = @([regex]::Matches($m.Groups[1].Value, '"([^"]+)"') | ForEach-Object { $_.Groups[1].Value }) }
}

$catalogOptions = @()
$catalogAbs = Join-Path $ProjectPath ($CatalogPath -replace '/', '\')
if (Test-Path $catalogAbs) {
    $catText = [System.IO.File]::ReadAllText($catalogAbs)
    foreach ($line in ($catText -split "\r?\n")) {
        if ($line -match '^  - recipeName: (.*)$') { $catalogOptions += [pscustomobject]@{ Recipe = $Matches[1].Trim(); Slot = ''; Race = '' }; continue }
        if ($catalogOptions.Count -eq 0) { continue }
        $cur = $catalogOptions[-1]
        if ($line -match '^    slotName: (.*)$') { $cur.Slot = $Matches[1].Trim(); continue }
        if ($line -match '^    raceTag: (.*)$') { $cur.Race = $Matches[1].Trim() }
    }
}

# asset name index (recipe names resolve through the UMA library by asset NAME)
$assetNames = @{}
foreach ($file in Get-ChildItem $assetsRoot -Recurse -Filter *.asset -File) {
    if (-not $assetNames.ContainsKey($file.BaseName)) { $assetNames[$file.BaseName] = New-Object System.Collections.ArrayList }
    [void]$assetNames[$file.BaseName].Add($file.FullName)
}

# ---------------------------------------------------------------- report
$line = '=' * 78
Write-Output $line
Write-Output 'WARDROBE POOL PREFLIGHT (mirror of UmaCivilianBaker.BuildWardrobePools)'
Write-Output $line
Write-Output ("clothingRoot = {0}" -f $ClothingRoot)
Write-Output ("recipeAssets = {0}  (of {1} .asset files scanned)" -f $recipeFiles.Count, (Get-ChildItem $clothingAbs -Recurse -Filter *.asset -File).Count)
Write-Output ("disabled     = {0}" -f @($recipeFiles | Where-Object { $_.Disabled }).Count)
Write-Output ("control/test = {0}  ({1})" -f $excludedControl.Count, (($excludedControl | ForEach-Object { $_.Name }) -join ', '))
Write-Output ("recipes by slot (all races) = {0}" -f (($eligible | Group-Object Slot | Sort-Object Name | ForEach-Object { "$($_.Name):$($_.Count)" }) -join ', '))
Write-Output ''

foreach ($race in $Races) {
    $slots = @($pools[$race].Keys | Sort-Object)
    $total = 0
    foreach ($slot in $slots) { $total += @($pools[$race][$slot]).Count }
    Write-Output ("[{0}] slots={1} recipes={2}" -f $race, $slots.Count, $total)
    if ($slots.Count -eq 0) { Write-Output '  (NO POOLS AT ALL)'; }
    foreach ($slot in $slots) {
        $names = @($pools[$race][$slot] | ForEach-Object { $_.Name })
        Write-Output ("  {0} ({1}): {2}" -f $slot, $names.Count, ($names -join ', '))
    }
    Write-Output ''
}

$findings = New-Object System.Collections.ArrayList
function Add-Finding([string] $Severity, [string] $Where, [string] $Message) {
    [void]$findings.Add([pscustomobject]@{ Severity = $Severity; Where = $Where; Message = $Message })
}

# --- pool completeness / asymmetry
$allSlots = @()
foreach ($race in $Races) { $allSlots += @($pools[$race].Keys) }
$allSlots = @($allSlots | Sort-Object -Unique)

foreach ($race in $Races) {
    foreach ($core in @('Chest', 'Legs', 'Feet')) {
        if (-not $pools[$race].ContainsKey($core)) {
            Add-Finding 'BUG' $race ("no {0} recipe -> every baked {0} is BARE (half-dressed civilian)" -f $core)
        }
    }
}
foreach ($slot in $allSlots) {
    $have = @($Races | Where-Object { $pools[$_].ContainsKey($slot) })
    if ($have.Count -ne $Races.Count) {
        $missing = @($Races | Where-Object { -not $pools[$_].ContainsKey($slot) })
        Add-Finding 'RISK' $slot ("slot present only for {0}; {1} gets nothing in this slot" -f ($have -join ','), ($missing -join ','))
    }
}

# --- recipe-level flags (control/test recipes are fit references, not pooled clothing)
foreach ($recipe in $recipeFiles) {
    if ($recipe.Disabled) { continue }
    if (Test-ControlOrTestRecipe $recipe) { continue }
    $tag = "{0} ({1})" -f $recipe.Name, $recipe.RelPath
    $compat = @($recipe.Races)
    if ($compat.Count -eq 0) {
        Add-Finding 'RISK' $tag 'compatibleRaces is EMPTY -> IsCompatibleRace returns true, so the recipe is pooled for BOTH races'
    } else {
        $matched = @($compat | Where-Object { $Races -contains $_ })
        if ($matched.Count -eq 0) {
            Add-Finding 'BUG' $tag ("compatibleRaces = [{0}] matches NO playable race -> it can never be picked" -f ($compat -join ','))
        }
        foreach ($c in $compat) {
            if ($Races -notcontains $c) { Add-Finding 'NOTE' $tag ("compatibleRaces contains non-playable '{0}'" -f $c) }
        }
        if ($matched.Count -gt 1) { Add-Finding 'NOTE' $tag ("shared by {0} (one recipe in two pools)" -f ($matched -join ',')) }
    }

    $slot = $recipe.Slot
    if ($slot -and $knownSlots.Count -gt 0 -and ($knownSlots -notcontains $slot) -and ($skipSlots -notcontains $slot)) {
        Add-Finding 'BUG' $tag ("wardrobeSlot '{0}' is not in UmaWardrobeSlotMap.KnownWardrobeSlots -> recipe never equips" -f $slot)
    }
    if ($slot -and $knownSlots.Count -gt 0) {
        $canonical = @($knownSlots | Where-Object { [string]::Equals($_, $slot, [System.StringComparison]::OrdinalIgnoreCase) })
        if ($canonical.Count -eq 1 -and $canonical[0] -cne $slot) {
            Add-Finding 'RISK' $tag ("wardrobeSlot '{0}' casing differs from canonical '{1}' (UMA keys slots case-sensitively)" -f $slot, $canonical[0])
        }
    }
    if ($slot) {
        $folderSlot = ($recipe.RelPath -split '\\')[0]
        if ($folderSlot -and -not [string]::Equals($folderSlot, $slot, [System.StringComparison]::OrdinalIgnoreCase)) {
            Add-Finding 'RISK' $tag ("folder '{0}' disagrees with wardrobeSlot '{1}' (folder convention is Clothing/<slot>/<item>)" -f $folderSlot, $slot)
        }
    }

    if ($recipe.Hides.Count -gt 0) {
        # ResolveHides (UmaClothingAssetStages.cs:279) expands a fragment to the race's REAL base-slot
        # names via UmaRaceSkeleton.FindBodySlots, so "Feet" ships as "MaleFeet"/"FemaleFeet".
        $expected = @()
        if ($slot -in @('Legs', 'Feet', 'Hands')) { $expected = @($slot) }
        $unexpected = @()
        foreach ($h in $recipe.Hides) {
            $ok = $false
            foreach ($fragment in $expected) { if ($h.EndsWith($fragment)) { $ok = $true } }
            if (-not $ok) { $unexpected += $h }
        }
        if ($unexpected.Count -gt 0) {
            Add-Finding 'RISK' $tag ("Hides = [{0}] includes body slot(s) [{1}] that registry BodySlotFragmentsToHide('{2}') would never generate" -f ($recipe.Hides -join ','), ($unexpected -join ','), $slot)
        }
    }
    $itemName = $recipe.RelPath.Split('\')[1]
    if ($recipe.HideTags.Count -gt 0) {
        if ($torsoItems -notcontains $itemName) {
            Add-Finding 'RISK' $tag ("HideTags = [{0}] but item '{1}' is NOT in registry ItemsHidingTorso (by-name opt-in) -> this asset hides the Torso although the build rule would not" -f ($recipe.HideTags -join ','), $itemName)
        }
    }
    if ($recipe.Suppress.Count -gt 0) {
        Add-Finding 'RISK' $tag ("suppressWardrobeSlots = [{0}] -> equipping it suppresses other slot(s)" -f ($recipe.Suppress -join ','))
    }
    if ($recipe.Appended -eq '1') { Add-Finding 'NOTE' $tag 'Appended = 1 (appended recipe does not replace the slot)' }
    if ($recipe.NoAutoAdd -eq '1') { Add-Finding 'NOTE' $tag 'noAutoAdd = 1' }
}

# --- pool variety
foreach ($race in $Races) {
    $single = @()
    foreach ($slot in @($pools[$race].Keys)) {
        if (@($pools[$race][$slot]).Count -eq 1) { $single += $slot }
    }
    if ($single.Count -gt 0) {
        Add-Finding 'NOTE' $race ("pool of 1 in [{0}] -> the pick is deterministic, so only hair/DNA vary" -f (($single | Sort-Object) -join ','))
    }
}

# --- catalog hair/beard
Write-Output 'CATALOG (CharacterAppearanceCatalog) hair/beard options the baker uses'
foreach ($race in $Races) {
    foreach ($slotName in @('Hair', 'Beard')) {
        $opts = @($catalogOptions | Where-Object { $_.Slot -eq $slotName -and ($_.Race -eq '' -or $_.Race -eq $race) })
        $missing = @($opts | Where-Object { -not $assetNames.ContainsKey($_.Recipe) } | ForEach-Object { $_.Recipe })
        Write-Output ("  {0} {1} ({2}): {3}" -f $race, $slotName, $opts.Count, (($opts | ForEach-Object { $_.Recipe }) -join ', '))
        if ($opts.Count -eq 0 -and $slotName -ne 'Beard') {
            Add-Finding 'RISK' "$race/$slotName" 'no catalog option -> GenerateRandomProfile leaves the slot empty (bald)'
        }
        if ($opts.Count -eq 0 -and $slotName -eq 'Beard' -and $race -clike '*Male*') {
            Add-Finding 'RISK' "$race/$slotName" 'no catalog option -> GenerateRandomProfile leaves the slot empty (beardless male)'
        }
        foreach ($name in $missing) {
            Add-Finding 'BUG' "$race/$slotName" ("catalog recipe '{0}' has no .asset of that name anywhere under Assets -> name-based SetSlot cannot resolve it" -f $name)
        }
    }
}
Write-Output ''

# --- catalog/pool overlap: a hair/beard recipe picked into a garment pool
$catalogNames = @($catalogOptions | ForEach-Object { $_.Recipe })
foreach ($race in $Races) {
    foreach ($slot in @($pools[$race].Keys)) {
        foreach ($recipe in @($pools[$race][$slot])) {
            if ($catalogNames -contains $recipe.Name) {
                Add-Finding 'RISK' ("$race/$slot") ("catalog hair/beard recipe '{0}' also pools as a {1} garment" -f $recipe.Name, $slot)
            }
        }
    }
}

# --- duplicate recipe name inside one pool / across pools
foreach ($race in $Races) {
    foreach ($slot in @($pools[$race].Keys)) {
        $dupes = @($pools[$race][$slot] | Group-Object Name | Where-Object Count -gt 1)
        foreach ($d in $dupes) { Add-Finding 'NOTE' "$race/$slot" ("duplicate name '{0}' in pool -> both assets are kept (identity is the asset, not the name)" -f $d.Name) }
    }
}
$nameToSlots = @{}
$nameToAssets = @{}
foreach ($recipe in $eligible) {
    if (-not $nameToSlots.ContainsKey($recipe.Name)) { $nameToSlots[$recipe.Name] = New-Object System.Collections.ArrayList }
    [void]$nameToSlots[$recipe.Name].Add($recipe.Slot)
    if (-not $nameToAssets.ContainsKey($recipe.Name)) { $nameToAssets[$recipe.Name] = New-Object System.Collections.ArrayList }
    [void]$nameToAssets[$recipe.Name].Add($recipe.RelPath)
}
foreach ($pair in $nameToSlots.GetEnumerator()) {
    $slots = @($pair.Value | Sort-Object -Unique)
    if (@($nameToAssets[$pair.Key]).Count -gt 1 -and $slots.Count -gt 1) {
        Add-Finding 'NOTE' $pair.Key ("same recipe name in slots [{0}] but DIFFERENT assets -> the picker keys by UMA body slot, so only one can be worn" -f ($slots -join ','))
    } elseif ($slots.Count -gt 1) {
        Add-Finding 'RISK' $pair.Key ("same asset name in slots [{0}] -> name-based SetSlot is ambiguous" -f ($slots -join ','))
    }
    if (@($nameToAssets[$pair.Key]).Count -gt 1 -and $slots.Count -eq 1) {
        Add-Finding 'NOTE' $pair.Key 'duplicate asset names in the same slot -> name-based lookup is ambiguous'
    }
}

# --- registry torso-hiding items that are not in a pool
foreach ($item in $torsoItems) {
    $found = @($recipeFiles | Where-Object { $_.RelPath.Split('\')[1] -eq $item })
    if ($found.Count -eq 0) { Add-Finding 'NOTE' 'ItemsHidingTorso' ("registry item '{0}' has no recipe under ClothingRoot" -f $item) }
    elseif ($found[0].Slot -ne 'Chest') { Add-Finding 'RISK' $item ("in ItemsHidingTorso but its wardrobeSlot is '{0}', not Chest" -f $found[0].Slot) }
}

# --- same UMA body slot declared in TWO different wardrobe slots: single-pick now enforced
$idGroups = @($eligible | Where-Object { $_.UmaSlotId } | Group-Object UmaSlotId | Where-Object Count -gt 1)
foreach ($g in $idGroups) {
    $slots = @($g.Group | ForEach-Object { $_.Slot } | Sort-Object -Unique)
    if ($slots.Count -le 1) { continue }
    $names = @($g.Group | ForEach-Object { "{0} [{1}]" -f $_.Name, $_.RelPath })
    Add-Finding 'NOTE' ("UMA slot id '{0}'" -f $g.Name) ("declared in wardrobe slots [{1}] ({2}) -> BuildCrowdProfile skips a pick whose body slot is already worn, so the SAME body slot is picked once" -f $g.Name, ($slots -join ','), ($names -join ' | '))
}

Write-Output ("CHECKS ({0} findings)" -f $findings.Count)
$order = @{ 'BUG' = 0; 'RISK' = 1; 'NOTE' = 2 }
foreach ($f in ($findings | Sort-Object -Property @{ Expression = { $order[$_.Severity] } }, @{ Expression = { $_.Where } })) {
    Write-Output ("  [{0}] {1}: {2}" -f $f.Severity, $f.Where, $f.Message)
}
Write-Output $line
