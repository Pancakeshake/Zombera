<#
.SYNOPSIS
    Stage 2b (measure albedo gain + pad baked atlases) for the SWAT garment set.

.DESCRIPTION
    The retopo + bake for this set was run ad hoc, so stage 2b never ran on it. That is the ONE stage in
    docs/zombie-retopo-pipeline.md that is not optional: a coarse retopo covers only part of its atlas, the
    bake leaves the rest black, and every mip level then averages that black into the islands. The model
    renders dark and blotchy while the padding log says it succeeded.

    Two Blender passes per garment, exactly as scripts/blender/run_retopo_pipeline.ps1 does it:

      2b0  measure_albedo_gain.py   compares the bake's island texels against the source texture the
                                    material actually samples, and reports the gain to undo the bake's
                                    brightness loss. Measured per asset, never hard-coded.
      2b   pad_baked_textures.py    applies that gain, then floods each island's colour outward to cover
                                    the whole atlas. It MEASURES the reach the atlas needs and refuses a
                                    --reach that is too small rather than silently under-filling.

    Each garment's atlas is 1024 (the bake ran at 1024, not the pipeline's default 2048), so every path
    here carries "_1024" rather than the pipeline's "_2048".

    Nothing is overwritten: the padded .blend and the padded PNGs land in their own directories beside the
    baked ones, so the before/after can be measured against each other.

.PARAMETER Garments
    Object names to process. Default: the five SWAT garments.

.PARAMETER Reach
    Padding reach cap, in texels. The script uses max(requested, needed), so a generous value can only stop
    it refusing - it cannot over-fill. A 1024 atlas cannot need more than its own diagonal.

.EXAMPLE
    powershell -File AgentScripts\run_swat_stage2b.ps1
#>
[CmdletBinding()]
param(
    [string[]]$Garments = @("Swat Helmet", "Swat Armour", "Swat Pants", "Swat Boots", "Swat Gloves"),
    [string]$Root = "A:\Zombera\clothes-fit\swat-retopo",
    [int]$Atlas = 1024,
    [int]$Reach = 1600,
    [string]$PaddedTextures = "A:\Zombera\clothes-fit\swat-retopo\padded-textures",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
)

# Blender writes DeprecationWarnings to stderr on a healthy run. Under "Stop" PowerShell turns a native
# command's stderr into a terminating error and the driver aborts on a warning - measured elsewhere in this
# repo. Failures are detected explicitly instead, by the output file and by the log's own DONE marker.
$ErrorActionPreference = "Continue"

$scripts = "A:\Zombera\scripts\blender"
if (-not (Test-Path $Blender)) { throw "Blender not found: $Blender" }
if (-not (Test-Path $scripts)) { throw "Blender scripts folder not found: $scripts" }
New-Item -ItemType Directory -Force -Path $PaddedTextures | Out-Null

# The retopo/bake directories for this set are named after the GARMENT NOUN, not the object name: the object
# is "Swat Helmet" but its artifacts live in baked-helmet/. Stripping the shared prefix is what maps one to the
# other, and it is stated here rather than guessed at each call site - measured, the first run of this script
# looked for baked-swat-helmet\ and stopped on a missing input.
function Slug([string]$name) {
    $bare = $name -replace '^\s*Swat\s+', ''
    return ($bare.ToLower() -replace '\s+', '-')
}

function Log-Lines($path, $pattern, $count = 8) {
    if (-not (Test-Path $path)) { return @() }
    return @(Select-String -Path $path -Pattern $pattern -ErrorAction SilentlyContinue |
             Select-Object -Last $count | ForEach-Object { $_.Line.Trim() -replace '^\[(gain|pad)\]\s*', '' })
}

$rows = New-Object System.Collections.Generic.List[object]

foreach ($g in $Garments) {
    $slug = Slug $g
    $bakedDir = Join-Path $Root "baked-$slug"
    $bakedBlend = Join-Path $bakedDir "${g}_baked.blend"
    $atlasPng = Join-Path $bakedDir ("{0}_basecolor_{1}.png" -f $g, $Atlas)
    $outDir = Join-Path $Root "padded-$slug"
    $paddedBlend = Join-Path $outDir "${g}_padded.blend"
    $gainJson = Join-Path $outDir "${g}_albedo_gain.json"

    Write-Host ""
    Write-Host "--- $g" -ForegroundColor Cyan
    foreach ($need in @($bakedBlend, $atlasPng)) {
        if (-not (Test-Path $need)) { throw "missing input: $need" }
    }
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    # ---- 2b0: measure the bake's brightness against the source texture it was baked from.
    $gainLog = Join-Path $outDir "2b0-gain.log"
    & $Blender --background --factory-startup --python (Join-Path $scripts "measure_albedo_gain.py") -- `
        --blend $bakedBlend --target $g --source "${g}_source" --atlas $atlasPng --report $gainJson *> $gainLog

    # A measured gain is the only acceptable outcome. The pipeline falls back to 1.0 with a warning, which
    # ships a dark model - so here an unmeasurable gain is a failure, not a footnote.
    if (-not ((Test-Path $gainJson) -and ((Get-Content $gainJson -Raw) -match '"gain"'))) {
        Write-Host "    GAIN NOT MEASURED - stopping rather than padding at an unknown brightness" -ForegroundColor Red
        Log-Lines $gainLog "Error|Traceback|not found|not linked" 6 | ForEach-Object { Write-Host "      $_" }
        throw "gain measurement failed for $g"
    }
    $gainInfo = Get-Content $gainJson -Raw | ConvertFrom-Json
    Log-Lines $gainLog "island texels|source image|brightness ratio|gain to apply" 4 |
        ForEach-Object { Write-Host "    $_" }

    # ---- 2b: apply the gain, then pad to the measured reach.
    $padLog = Join-Path $outDir "2b-pad.log"
    & $Blender --background --factory-startup --python (Join-Path $scripts "pad_baked_textures.py") -- `
        --mesh $bakedBlend --output $paddedBlend --object $g --reach $Reach --gain $gainInfo.gain `
        --padded-dir $PaddedTextures *> $padLog

    $padOk = (Test-Path $paddedBlend) -and ((Get-Content $padLog -Raw) -match "DONE_PAD")
    if ((Get-Content $padLog -Raw) -match "padding reach too small") {
        Write-Host "    PADDING REFUSED - the reach cap is too small for this atlas" -ForegroundColor Red
        Log-Lines $padLog "reach" 4 | ForEach-Object { Write-Host "      $_" }
    }
    Log-Lines $padLog "coverage before|padding targets|source object|islands .* empty-reach|reach requirement|applying brightness|texels  ->|VERIFY|NO ISLANDS|DONE_PAD" 12 |
        ForEach-Object { Write-Host "    $_" }
    if (-not $padOk) {
        Write-Host "    STAGE 2b FAILED for $g" -ForegroundColor Red
        Log-Lines $padLog "Error|Traceback|could not|nothing" 6 | ForEach-Object { Write-Host "      $_" }
    }

    $padReport = [System.IO.Path]::ChangeExtension($paddedBlend, ".pad.json")
    $needed = $null
    if (Test-Path $padReport) { $needed = (Get-Content $padReport -Raw | ConvertFrom-Json).reach_needed }

    $rows.Add([pscustomobject]@{
        Garment = $g
        Gain    = $gainInfo.gain
        AtlasP50 = $gainInfo.atlas_p50
        SrcP50  = $gainInfo.source_p50
        ReachNeeded = $needed
        Padded  = $padOk
    })
}

Write-Host ""
Write-Host "=== stage 2b summary ===" -ForegroundColor Green
$rows | Format-Table Garment, Gain, AtlasP50, SrcP50, ReachNeeded, Padded -AutoSize | Out-String -Width 120 |
    Write-Host

$failed = @($rows | Where-Object { -not $_.Padded })
Write-Host ("  padded {0} / {1}   textures -> {2} ({3} PNG)" -f ($rows.Count - $failed.Count), $rows.Count,
    $PaddedTextures, (Get-ChildItem $PaddedTextures -Filter *.png -ErrorAction SilentlyContinue |
        Measure-Object).Count)
if ($failed.Count) {
    Write-Host ("  FAILED: {0}" -f (($failed | ForEach-Object { $_.Garment }) -join ", ")) -ForegroundColor Red
    exit 1
}
Write-Host "DONE_STAGE2B"
