<#
.SYNOPSIS
    Fixes texture import colour-space mistakes under Assets/02_Shared/Textures.

.DESCRIPTION
    A normal map and a roughness/metallic/AO/height map are LINEAR data. Importing either with
    sRGB on makes Unity gamma-decode the values before the shader reads them, which corrupts the
    data. Measured 2026-10-12: 94 of 165 normal maps and 340 linear-data maps under
    Textures/Generic had sRGB on, while Textures/CG_Downtown was already clean (fixed by
    CGDowntownBulkFixRunner).

    WHY THIS SCRIPT AND NOT AN EDITOR TOOL
    This edits the .meta files directly, which was verified to be EXACTLY equivalent to the API
    call: a line diff of a good vs a broken normal-map .meta shows the only meaningful
    differences are 'textureType: 0 -> 1' and 'sRGBTexture: 1 -> 0'. The per-platform blocks in
    those files all carry 'overridden: 0', so they are inert serialized defaults rather than
    active overrides. Every affected file already declares normalMapFilter and
    convertToNormalMap, so no field has to be added. Unity honours the edited .meta on its next
    import, so this works with the Editor closed.

    PRECONDITION, asserted before any write: each target .meta must contain EXACTLY ONE
    top-level 'textureType:' and EXACTLY ONE top-level 'sRGBTexture:'. Files that do not are
    reported and skipped, never guessed at.

    CATEGORIES
      Normals  Name-based sweep of Textures/Generic. Safe because every material reference to
               these textures in the whole project is from a _BumpMap slot (verified: 75 refs,
               0 from _BaseMap). Sets textureType=NormalMap and sRGB off.
      Linear   SLOT-DRIVEN, not name-driven. A texture is only treated as linear data if every
               slot that references it is a data slot. This matters: 5 textures with
               roughness/AO-ish names are actually used as _BaseMap (albedo), and a name-based
               sweep would have broken them. Anything referenced from both a colour slot and a
               data slot is reported as CONFLICT and skipped.
      All      Both, Normals first.

    Every run writes a rollback file recording the original values, so the change is reversible
    without git.

.EXAMPLE
    # Report only - writes nothing
    powershell -File scripts\Fix-TextureImportColorSpace.ps1 -Category Normals -DryRun

.EXAMPLE
    # Apply the normal-map fix and print a rollback path
    powershell -File scripts\Fix-TextureImportColorSpace.ps1 -Category Normals
#>
[CmdletBinding()]
param(
    [ValidateSet('Normals', 'Linear', 'All')]
    [string]$Category = 'Normals',

    # Report what would change without writing anything.
    [switch]$DryRun,

    [string]$ProjectRoot = 'A:\Zombera',

    # Where the rollback TSV lands. This matters more than usual here: the target textures are
    # GITIGNORED (.gitignore:116 'Assets/02_Shared/Textures/'), so there is no version-control
    # safety net and this file is the only record of the previous values. The caller also echoes
    # every rollback line to stdout, so a denial here degrades rather than fails.
    [string]$RollbackDir = ''
)

$ErrorActionPreference = 'Stop'

$TexturesRoot = Join-Path $ProjectRoot 'Assets\02_Shared\Textures\Generic'
$MaterialsRoot = Join-Path $ProjectRoot 'Assets'

if ([string]::IsNullOrWhiteSpace($RollbackDir)) {
    $RollbackDir = Join-Path $ProjectRoot 'artifacts\texture-import'
}

# A normal map is identified by filename. Kept identical to the audit that sized this fix.
$NormalNamePattern = '(?i)(_nor|_norm|_normal|_nrm|nor_gl|_n\.)'

# Slot classification. A slot appears in exactly one list. Anything unlisted makes the texture
# INELIGIBLE for the slot-driven pass rather than a guess - see Build-LinearPlan.
#
# _DetailMap is a COLOUR slot, not a data slot, and this was measured rather than assumed: all 7
# references come from the first-party 'Zombera/RoadSurface' shader and point at detail ALBEDO
# (cracked_asphalt_66_42_basecolor_*, asphalt_road_69_9x_basecolor_*, asphalt_pit_lane_diff_2k).
# One of them, asphalt_road_69_93_basecolor_diffuse.jpg, is ALSO in _BaseMap, so treating
# _DetailMap as data would have flipped a road albedo to linear.
$ColorSlots = @('_BaseMap', '_MainTex', '_EmissionMap', '_DetailAlbedoMap', '_ColorMap', '_DetailMap')
$NormalSlots = @('_BumpMap', '_DetailNormalMap', '_NormalMap')
$DataSlots = @('_MetallicGlossMap', '_OcclusionMap', '_ParallaxMap', '_MaskMap',
    '_SpecGlossMap', '_DetailMask', '_MetallicMap', '_RoughnessMap', '_HeightMap')

function Get-ExtensionList {
    return @('*.png', '*.jpg', '*.jpeg', '*.tga', '*.exr', '*.psd', '*.tif', '*.tiff')
}

function Read-MetaFields {
    <#
      Returns the single top-level textureType / sRGBTexture of a .meta file, or $null values
      when the file does not contain exactly one of each (the caller must then skip it).
    #>
    param([string]$MetaPath)

    $text = [System.IO.File]::ReadAllText($MetaPath)

    $ttMatches = [regex]::Matches($text, '(?m)^  textureType:\s*(-?\d+)\s*$')
    $srgbMatches = [regex]::Matches($text, '(?m)^    sRGBTexture:\s*(-?\d+)\s*$')

    $result = [pscustomobject]@{
        TextureType   = -1
        Srgb          = -1
        UniqueTopKeys = $false
    }

    if ($ttMatches.Count -eq 1 -and $srgbMatches.Count -eq 1) {
        $result.TextureType = [int]$ttMatches[0].Groups[1].Value
        $result.Srgb = [int]$srgbMatches[0].Groups[1].Value
        $result.UniqueTopKeys = $true
    }

    return $result
}

function Set-MetaFields {
    <#
      Rewrites exactly the two top-level fields, preserving line endings and encoding.
      Uses captured CR so a CRLF file stays CRLF.
    #>
    param(
        [string]$MetaPath,
        [int]$TextureType,
        [int]$Srgb
    )

    $text = [System.IO.File]::ReadAllText($MetaPath)
    $updated = [regex]::Replace($text, '(?m)^(  textureType: )-?\d+(\r?)$', ('${1}' + $TextureType + '${2}'))
    $updated = [regex]::Replace($updated, '(?m)^(    sRGBTexture: )-?\d+(\r?)$', ('${1}' + $Srgb + '${2}'))

    if ($updated -eq $text) { return $false }

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($MetaPath, $updated, $utf8NoBom)
    return $true
}

function Get-MaterialSlotMap {
    <#
      guid -> sorted set of material property names that reference it.
      Parses '- _Prop:' followed by an 'm_Texture: {..., guid: X, ...}' line. The naive
      "scan every line for a guid" approach is off by one and silently mis-attributes slots,
      which is how an earlier audit produced a false 'no normal maps' reading.
    #>
    param([string]$SearchRoot)

    $map = @{}
    $materials = Get-ChildItem $SearchRoot -Recurse -File -Filter '*.mat'
    foreach ($mat in $materials) {
        $lines = [System.IO.File]::ReadAllLines($mat.FullName)
        $currentProp = $null
        foreach ($line in $lines) {
            $propMatch = [regex]::Match($line, '^\s+- (_\w+):\s*$')
            if ($propMatch.Success) {
                $currentProp = $propMatch.Groups[1].Value
                continue
            }

            if ($null -eq $currentProp) { continue }

            $texMatch = [regex]::Match($line, 'm_Texture:\s*\{fileID:\s*-?\d+,\s*guid:\s*([0-9a-f]{32})')
            if (-not $texMatch.Success) { continue }

            $guid = $texMatch.Groups[1].Value
            if ($guid -ne '00000000000000000000000000000000') {
                if (-not $map.ContainsKey($guid)) { $map[$guid] = New-Object System.Collections.Generic.HashSet[string] }
                [void]$map[$guid].Add($currentProp)
            }
            $currentProp = $null
        }
    }

    return $map
}

function Get-TextureRecords {
    param([string]$Root)

    $records = @()
    $patterns = Get-ExtensionList
    $files = Get-ChildItem $Root -Recurse -File -Include $patterns
    foreach ($file in $files) {
        $metaPath = $file.FullName + '.meta'
        if (-not (Test-Path $metaPath)) { continue }

        $metaText = [System.IO.File]::ReadAllText($metaPath)
        $guidMatch = [regex]::Match($metaText, '(?m)^guid:\s*([0-9a-f]{32})')
        if (-not $guidMatch.Success) { continue }

        $fields = Read-MetaFields -MetaPath $metaPath
        $records += [pscustomobject]@{
            Path        = $file.FullName
            MetaPath    = $metaPath
            Name        = $file.Name
            Guid        = $guidMatch.Groups[1].Value
            TextureType = $fields.TextureType
            Srgb        = $fields.Srgb
            UniqueKeys  = $fields.UniqueTopKeys
        }
    }

    return $records
}

# ---------------------------------------------------------------- plan building

function Add-PlanEntry {
    param(
        [System.Collections.ArrayList]$Plan,
        [object]$Record,
        [int]$TextureType,
        [int]$Srgb,
        [string]$Reason
    )

    $needsType = ($Record.TextureType -ne $TextureType)
    $needsSrgb = ($Record.Srgb -ne $Srgb)
    if (-not ($needsType -or $needsSrgb)) { return }

    [void]$Plan.Add([pscustomobject]@{
        Record      = $Record
        TextureType = $TextureType
        Srgb        = $Srgb
        Reason      = $Reason
    })
}

function Build-NormalPlan {
    param([object[]]$Records)

    $plan = New-Object System.Collections.ArrayList
    foreach ($record in $Records) {
        if ($record.Name -notmatch $NormalNamePattern) { continue }
        if (-not $record.UniqueKeys) { continue }
        Add-PlanEntry -Plan $plan -Record $record -TextureType 1 -Srgb 0 -Reason 'normal map must be linear'
    }
    return $plan
}

function Build-LinearPlan {
    param(
        [object[]]$Records,
        [hashtable]$SlotMap
    )

    $plan = New-Object System.Collections.ArrayList
    $conflicts = New-Object System.Collections.ArrayList

    foreach ($record in $Records) {
        if (-not $record.UniqueKeys) { continue }
        if (-not $SlotMap.ContainsKey($record.Guid)) { continue }

        $slots = @($SlotMap[$record.Guid])
        $inColor = @($slots | Where-Object { $ColorSlots -contains $_ })
        $inNormal = @($slots | Where-Object { $NormalSlots -contains $_ })
        $inData = @($slots | Where-Object { $DataSlots -contains $_ })
        $inUnknown = @($slots | Where-Object {
                ($ColorSlots -notcontains $_) -and ($NormalSlots -notcontains $_) -and ($DataSlots -notcontains $_)
            })

        # A slot we do not recognise means the intended colour space is unknown. Refuse to act
        # rather than guess: an unrecognised slot holding colour would be corrupted by a linear
        # flip, and that failure would be silent.
        if ($inUnknown.Count -gt 0) {
            if ($inNormal.Count -gt 0 -or $inData.Count -gt 0) {
                [void]$conflicts.Add([pscustomobject]@{
                    Name  = $record.Name
                    Slots = ($slots -join ',')
                })
            }
            continue
        }

        # Used as albedo somewhere: its colour space is a colour-space question we must not
        # flip, even if the filename suggests roughness/AO.
        if ($inColor.Count -gt 0) {
            if ($inNormal.Count -gt 0 -or $inData.Count -gt 0) {
                [void]$conflicts.Add([pscustomobject]@{
                    Name  = $record.Name
                    Slots = ($slots -join ',')
                })
            }
            continue
        }

        if ($inNormal.Count -gt 0) {
            Add-PlanEntry -Plan $plan -Record $record -TextureType 1 -Srgb 0 -Reason ("normal slot: " + ($inNormal -join ','))
            continue
        }

        if ($inData.Count -gt 0) {
            Add-PlanEntry -Plan $plan -Record $record -TextureType $record.TextureType -Srgb 0 -Reason ("data slot: " + ($inData -join ','))
        }
    }

    return [pscustomobject]@{ Plan = $plan; Conflicts = $conflicts }
}

# ---------------------------------------------------------------- reporting

function New-RollbackLines {
    param([System.Collections.ArrayList]$Plan)

    $lines = New-Object System.Collections.ArrayList
    [void]$lines.Add("# texture import rollback - restore these values to undo")
    [void]$lines.Add("# generated " + (Get-Date).ToString('o'))
    [void]$lines.Add("metaPath`ttextureType`tsRGBTexture")
    foreach ($entry in $Plan) {
        [void]$lines.Add(("{0}`t{1}`t{2}" -f $entry.Record.MetaPath, $entry.Record.TextureType, $entry.Record.Srgb))
    }

    return $lines
}

function Write-RollbackFile {
    <#
      Deliberately never throws. Failing to place the rollback file must not block the fix,
      because the caller echoes every line to stdout as well.
    #>
    param(
        [System.Collections.ArrayList]$Lines,
        [string]$Label
    )

    try {
        if (-not (Test-Path $RollbackDir)) {
            New-Item -ItemType Directory -Path $RollbackDir -Force | Out-Null
        }

        $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
        $path = Join-Path $RollbackDir ("rollback-{0}-{1}.tsv" -f $Label, $stamp)

        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllLines($path, $Lines, $utf8NoBom)
        return $path
    }
    catch {
        Write-Warning ("could not write rollback file under '" + $RollbackDir + "': " + $_.Exception.Message)
        return $null
    }
}

function Invoke-Plan {
    param(
        [System.Collections.ArrayList]$Plan,
        [string]$Label,
        [switch]$IsDryRun
    )

    Write-Output ("--- {0}: {1} file(s) need changes" -f $Label, $Plan.Count)

    if ($Plan.Count -eq 0) { return }

    $byReason = @{}
    foreach ($entry in $Plan) {
        $key = $entry.Reason
        if (-not $byReason.ContainsKey($key)) { $byReason[$key] = 0 }
        $byReason[$key] = $byReason[$key] + 1
    }
    foreach ($key in ($byReason.Keys | Sort-Object)) {
        Write-Output ("      {0,-46} {1}" -f $key, $byReason[$key])
    }

    $rollbackLines = New-RollbackLines -Plan $Plan

    # Written BEFORE any change is applied, so it always describes the pre-fix state.
    if (-not $IsDryRun) {
        $rollback = Write-RollbackFile -Lines $rollbackLines -Label $Label
        if ($rollback) { Write-Output ("      rollback: " + $rollback) }
    }

    # Always echo the rollback. The target textures are gitignored, so if the file could not be
    # placed this stdout block IS the audit trail.
    Write-Output "      --- rollback begin (metaPath <TAB> textureType <TAB> sRGB) ---"
    foreach ($line in $rollbackLines) { Write-Output ("      " + $line) }
    Write-Output "      --- rollback end ---"

    if ($IsDryRun) {
        Write-Output "      DRY RUN - nothing written"
        return
    }

    $written = 0
    $failed = 0
    foreach ($entry in $Plan) {
        try {
            $changed = Set-MetaFields -MetaPath $entry.Record.MetaPath -TextureType $entry.TextureType -Srgb $entry.Srgb
            if ($changed) { $written++ }
        }
        catch {
            $failed++
            Write-Warning ("failed: " + $entry.Record.MetaPath + " - " + $_.Exception.Message)
        }
    }

    Write-Output ("      written={0} failed={1}" -f $written, $failed)
}

# ---------------------------------------------------------------- main

Write-Output "Fix-TextureImportColorSpace"
Write-Output ("  project : " + $ProjectRoot)
Write-Output ("  textures: " + $TexturesRoot)
Write-Output ("  category: " + $Category)
Write-Output ("  dryRun  : " + [bool]$DryRun)
Write-Output ""

if (-not (Test-Path $TexturesRoot)) {
    throw "Textures root not found: $TexturesRoot"
}

$records = Get-TextureRecords -Root $TexturesRoot
Write-Output ("scanned {0} texture(s) with a .meta" -f $records.Count)

$unreadable = @($records | Where-Object { -not $_.UniqueKeys })
if ($unreadable.Count -gt 0) {
    Write-Warning ("{0} file(s) do not have exactly one top-level textureType/sRGBTexture and will be SKIPPED:" -f $unreadable.Count)
    foreach ($record in $unreadable) { Write-Warning ("  skipped: " + $record.MetaPath) }
}

$allPlans = New-Object System.Collections.ArrayList

if ($Category -eq 'Normals' -or $Category -eq 'All') {
    $normalPlan = Build-NormalPlan -Records $records
    Invoke-Plan -Plan $normalPlan -Label 'normals' -IsDryRun:$DryRun
    foreach ($entry in $normalPlan) { [void]$allPlans.Add($entry) }
    Write-Output ""
}

if ($Category -eq 'Linear' -or $Category -eq 'All') {
    Write-Output "building material slot map (this reads every .mat in the project)..."
    $slotMap = Get-MaterialSlotMap -SearchRoot $MaterialsRoot
    Write-Output ("  {0} distinct texture guid(s) referenced by materials" -f $slotMap.Keys.Count)

    $linearResult = Build-LinearPlan -Records $records -SlotMap $slotMap
    Invoke-Plan -Plan $linearResult.Plan -Label 'linear-data (slot-driven)' -IsDryRun:$DryRun
    foreach ($entry in $linearResult.Plan) { [void]$allPlans.Add($entry) }

    if ($linearResult.Conflicts.Count -gt 0) {
        Write-Output ("      CONFLICTS (used as BOTH colour and data - skipped, decide by hand): " + $linearResult.Conflicts.Count)
        foreach ($conflict in $linearResult.Conflicts) {
            Write-Output ("        {0,-44} {1}" -f $conflict.Name, $conflict.Slots)
        }
    }
    Write-Output ""
}

Write-Output ("total change(s) planned: " + $allPlans.Count)
if ($DryRun) { Write-Output "DRY RUN - no files were modified." }
else { Write-Output "Done. Unity applies the edited .meta files on its next import." }
