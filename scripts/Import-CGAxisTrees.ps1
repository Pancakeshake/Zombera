<#
.SYNOPSIS
    Imports the curated CGAxis tree selection from D:\Condran_Game_Assets into the Zombera project.

.DESCRIPTION
    Copies the FBX and ONLY the texture maps each FBX actually references, laid out so the model's
    existing relative texture paths resolve inside Unity.

    WHY THE LAYOUT MATTERS. Each FBX stores its textures as a relative path:

        ..\maps\cgaxis_models_109_04_01.jpg

    so an FBX at  <Dest>/<Tree>.fbx  finds its maps at  <Dest>/maps/  and nothing needs re-linking -
    provided the ORIGINAL map filenames are preserved. Do not rename the maps.

    The map set per tree is discovered by scanning the BINARY FBX for its own asset number
    (e.g. 109_04). The FBX is binary, so this is a byte-pattern scan, not a text parse.

.NOTES
    -DryRun lists what would be copied and copies nothing.
    Idempotent: re-running overwrites in place.
#>
[CmdletBinding()]
param(
    [string]$SourceRoot = 'D:\Condran_Game_Assets\Models\Trees',
    [string]$DestRoot   = 'A:\Zombera\Assets\03_ThirdParty\CGAxisTrees',
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

# Curated selection: 12 species, one mesh each. Keyed by the asset number that prefixes its map files.
$Trees = @(
    [pscustomobject]@{ Num = '109_04'; Slug = 'AmericanBeech';  Fbx = 'cgaxis_models_volume_109_fbx\cgaxis_models_109_04_american_beech_fbx.fbx' }
    [pscustomobject]@{ Num = '109_07'; Slug = 'AmericanHornbeam'; Fbx = 'cgaxis_models_volume_109_fbx\cgaxis_models_109_07_american_hornbeam_fbx.fbx' }
    [pscustomobject]@{ Num = '109_18'; Slug = 'ChampionOak';    Fbx = 'cgaxis_models_volume_109_fbx\cgaxis_models_109_18_champion_oak_fbx.fbx' }
    [pscustomobject]@{ Num = '109_29'; Slug = 'TulipTree';      Fbx = 'cgaxis_models_volume_109_fbx\cgaxis_models_109_29_tulip_tree_fbx.fbx' }
    [pscustomobject]@{ Num = '109_32'; Slug = 'SilverMaple';    Fbx = 'cgaxis_models_volume_109_fbx\cgaxis_models_109_32_silver_maple_fbx.fbx' }
    [pscustomobject]@{ Num = '115_05'; Slug = 'Alder';          Fbx = 'cgaxis_models_volume_115_autumn_trees\cgaxis_models_volume_115_fbx\cgaxis_models_115_05_fbx_alder.fbx' }
    [pscustomobject]@{ Num = '115_13'; Slug = 'SilverBirch';    Fbx = 'cgaxis_models_volume_115_autumn_trees\cgaxis_models_volume_115_fbx\cgaxis_models_115_13_fbx_silver_birch.fbx' }
    [pscustomobject]@{ Num = '115_26'; Slug = 'MountainAsh';    Fbx = 'cgaxis_models_volume_115_autumn_trees\cgaxis_models_volume_115_fbx\cgaxis_models_115_26_fbx_mountain_ash.fbx' }
    [pscustomobject]@{ Num = '120_27'; Slug = 'WhiteAsh';       Fbx = 'cgaxis_models_volume_120_north_american_trees\cgaxis_models_volume_120_fbx_part1\cgaxis_models_120_27_fbx_white_ash.fbx' }
    [pscustomobject]@{ Num = '120_36'; Slug = 'QuakingAspen';   Fbx = 'cgaxis_models_volume_120_north_american_trees\cgaxis_models_volume_120_fbx_part2\cgaxis_models_120_36_fbx_quaking_aspen.fbx' }
    [pscustomobject]@{ Num = '120_51'; Slug = 'BoxelderMaple';  Fbx = 'cgaxis_models_volume_120_north_american_trees\cgaxis_models_volume_120_fbx_part2\cgaxis_models_120_51_fbx_boxelder_maple.fbx' }
    [pscustomobject]@{ Num = '110_60'; Slug = 'Palm';           Fbx = 'CGAxis Models Volume 110 Palm Trees\cgaxis_models_volume_110_fbx\cgaxis_models_110_60_fbx.fbx' }
)

function Get-ReferencedMapNames {
    <#
        Scans the binary FBX for "<prefix><something>.<ext>" byte patterns and returns the distinct
        basenames. This is what makes the copy minimal: the 120 volume ships 480 maps and we take
        only the handful a chosen mesh actually names.
    #>
    param([string]$FbxPath, [string]$Prefix)

    $bytes = [System.IO.File]::ReadAllBytes($FbxPath)
    $text  = [System.Text.Encoding]::ASCII.GetString($bytes)
    $pattern = [regex]::Escape($Prefix) + '[A-Za-z0-9_\-]*\.(jpg|jpeg|png|tga|tif|tiff)'
    $names = [regex]::Matches($text, $pattern, 'IgnoreCase') |
             ForEach-Object { $_.Value } |
             Sort-Object -Unique
    return $names
}

function Get-MapFolder {
    <#
        The maps folder is a sibling of the folder holding the FBX, named by replacing the trailing
        "_fbx"/"_fbx_partN" with "_maps". Volume 110 is the exception: its maps sit one level up.
    #>
    param([string]$FbxPath)

    $dir = Split-Path -Parent $FbxPath
    $leaf = Split-Path -Leaf $dir

    $candidates = @(
        (Join-Path (Split-Path -Parent $dir) ($leaf -replace '_fbx.*$', '_maps')),
        (Join-Path (Split-Path -Parent (Split-Path -Parent $dir)) ($leaf -replace '_fbx.*$', '_maps'))
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return $null
}

$mapDir = Join-Path $DestRoot 'maps'
if (-not $DryRun) {
    New-Item -ItemType Directory -Force -Path $mapDir | Out-Null
}

$totalFbx = 0
$totalMap = 0
$missing = @()
$textureFailures = @()

"{0,-22} {1,-16} {2,10} {3,6} {4,10}" -f 'TREE','ASSET','FBX MB','MAPS','MAPS MB'
'-' * 72

foreach ($t in $Trees) {
    $srcFbx = Join-Path $SourceRoot $t.Fbx
    if (-not (Test-Path -LiteralPath $srcFbx)) { $missing += $t.Fbx; continue }

    $fbxMB = [math]::Round((Get-Item -LiteralPath $srcFbx).Length / 1MB, 1)

    $names  = @(Get-ReferencedMapNames -FbxPath $srcFbx -Prefix "cgaxis_models_$($t.Num)_")
    $mapsD  = Get-MapFolder -FbxPath $srcFbx

    $mapBytes = 0
    $copied   = 0
    $missingMaps = @()
    if ($names.Count -eq 0) {
        $textureFailures += "$($t.Slug) ($($t.Num)): FBX references no maps - the scan found none for prefix 'cgaxis_models_$($t.Num)_'"
    }
    elseif (-not $mapsD) {
        $missingMaps = @($names)
    }
    else {
        foreach ($n in $names) {
            $srcMap = Join-Path $mapsD $n
            if (-not (Test-Path -LiteralPath $srcMap)) { $missingMaps += $n; continue }
            $mapBytes += (Get-Item -LiteralPath $srcMap).Length
            $copied++
            if (-not $DryRun) { Copy-Item -LiteralPath $srcMap -Destination (Join-Path $mapDir $n) -Force }
        }
    }
    if ($missingMaps.Count -gt 0) {
        $textureFailures += ("{0} ({1}): {2} of {3} referenced maps missing: {4}" -f
            $t.Slug, $t.Num, $missingMaps.Count, $names.Count, ($missingMaps -join ', '))
    }

    $mapMB = [math]::Round($mapBytes / 1MB, 1)
    $totalFbx += $fbxMB
    $totalMap += $mapMB

    "{0,-22} {1,-16} {2,10} {3,6} {4,10}" -f $t.Slug, $t.Num, $fbxMB, $copied, $mapMB

    if ($copied -eq 0) {
        # Unity relinks by filename, so copying this FBX would land a textureless tree in
        # the project and still look like a successful import. Refuse the import instead.
        $textureFailures += "$($t.Slug) ($($t.Num)): no textures copied - FBX NOT imported"
        continue
    }

    if (-not $DryRun) {
        # Name the FBX after the species so the TerrainLod wrappers read clearly; maps keep their
        # original names because the FBX references them by exact filename.
        Copy-Item -LiteralPath $srcFbx -Destination (Join-Path $DestRoot "CGAxis_$($t.Num)_$($t.Slug).fbx") -Force
    }
}

'-' * 72
"TOTAL FBX  : $([math]::Round($totalFbx,1)) MB"
"TOTAL MAPS : $([math]::Round($totalMap,1)) MB"
"GRAND TOTAL: $([math]::Round($totalFbx + $totalMap,1)) MB"
if ($missing.Count -gt 0) { "MISSING SOURCES: " + ($missing -join ', ') }
if ($textureFailures.Count -gt 0) {
    "TEXTURE FAILURES ($($textureFailures.Count)):"
    $textureFailures | ForEach-Object { "  - $_" }
}
$failed = ($missing.Count -gt 0 -or $textureFailures.Count -gt 0)
if ($failed) {
    "RESULT: FAILED - $($missing.Count) source FBX missing, $($textureFailures.Count) texture problem(s)"
}
else {
    "RESULT: OK - every imported tree has all of its referenced maps."
}
if ($DryRun) { "`n(DRY RUN - nothing was copied)" }
if ($failed) { exit 1 }
