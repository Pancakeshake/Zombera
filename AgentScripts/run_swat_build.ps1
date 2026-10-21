<#
.SYNOPSIS
    Assemble the padded SWAT sources, fit them to both UMA bodies, repaint the female, and render the build.

.DESCRIPTION
    The build numbering is the deliverable's identity (build23 -> build24 -> build25 ...), so it is the one
    parameter: -Build 25 next time, no other edit needed. -Stage runs one step on its own, which matters
    because the fit is minutes and the skin pass is seconds - a wrong flag in the last step should not cost
    the fit.

      1 assemble   swap the PADDED retopo'd objects into a copy of the source blend. Padded, not baked,
                   because stage 2b's whole point is that the shipped textures are the padded ones - and
                   finding 5 in docs/zombie-retopo-pipeline.md is that a blend can keep the unpadded atlas
                   in memory while the padded PNG sits on disk looking correct. The assembler appends the
                   object whole, so its material and images come with it.
      2 fit        run EquipClothesOnUmaBody.py. The flags are held in one place so build N and build N+1
                   differ only where intended; the last SWAT build (swat-lowpoly-fit) used exactly these,
                   which is what makes a padded-vs-unpadded comparison a controlled one.
      3 skin       repaint the female's UMA slots so both bodies read the same in a render. All seven slots
                   are repainted, eyes included - leaving the eyes alone was what made an earlier "fully
                   pink" claim false.
      4 render     Cycles/CPU orthographic sheet for each body, framed on the BODY (not on the garments) so
                   two builds and two genders are framed identically.

.PARAMETER Stage
    assemble | fit | skin | render | all   (default: all)

.PARAMETER Build
    Build number. Input/output paths derive from it.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File AgentScripts\run_swat_build.ps1 -Build 24
#>
[CmdletBinding()]
param(
    [ValidateSet("assemble", "fit", "skin", "render", "all")]
    [string]$Stage = "all",
    [int]$Build = 24,
    [string]$Base = "A:\Zombera\clothes-fit\swat-lowpoly.blend",
    [string]$PaddedRoot = "A:\Zombera\clothes-fit\swat-retopo",
    [string]$ClothesFit = "A:\Zombera\clothes-fit",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
)

$ErrorActionPreference = "Continue"

$garments = @("Swat Helmet", "Swat Armour", "Swat Pants", "Swat Boots", "Swat Gloves")
$sources = Join-Path $ClothesFit "swat-padded-src.blend"
$outBlend = Join-Path $ClothesFit ("build{0}.blend" -f $Build)
$report = Join-Path $ClothesFit ("build{0}.txt" -f $Build)

function Slug([string]$name) { return (($name -replace '^\s*Swat\s+', '').ToLower() -replace '\s+', '-') }

Write-Host "=== build $Build  stage=$Stage ===" -ForegroundColor Cyan
foreach ($p in @($Blender, $Base)) {
    if (-not (Test-Path $p)) { throw "missing: $p" }
}

# ---------------------------------------------------------------- 1 assemble the padded objects

if ($Stage -in @("assemble", "all")) {
    $replace = @()
    foreach ($g in $garments) {
        $p = Join-Path (Join-Path $PaddedRoot ("padded-" + (Slug $g))) "${g}_padded.blend"
        if (-not (Test-Path $p)) { throw "no padded blend for $g - run AgentScripts\run_swat_stage2b.ps1 first ($p)" }
        $replace += "{0}:{1}" -f $g, $p
    }

    Write-Host ""
    Write-Host "--- assemble padded sources -> $sources" -ForegroundColor Cyan
    $log = Join-Path $ClothesFit ("build{0}-assemble.log" -f $Build)
    & $Blender --background $Base --python "A:\Zombera\AgentScripts\AssembleGarmentSources.py" -- `
        --replace ($replace -join ",") --out $sources *> $log

    if ((Get-Content $log -Raw) -match "NOT IN|expected 1 appended") {
        Select-String -Path $log -Pattern "ASSEMBLE" | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
        throw "assembly reported a problem - see $log"
    }
    Select-String -Path $log -Pattern "ASSEMBLE" | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
    if (-not (Test-Path $sources)) { throw "assembly produced no file - see $log" }
}

# ---------------------------------------------------------------- 2 fit both bodies

if ($Stage -in @("fit", "all")) {
    Write-Host ""
    Write-Host "--- fit -> $outBlend" -ForegroundColor Cyan
    $fitLog = Join-Path $ClothesFit ("build{0}-fit.log" -f $Build)

    # These are the flags swat-lowpoly-fit ran with, so a diff between that build and this one is the texture
    # change and nothing else: shell clearance on the three cloth shells that need it and NOT on the boots or
    # the helmet (raising a closed shell's inner wall onto the body destroyed the cap), and the helmet's own
    # 180-degree spin about its centre line.
    $fitArgs = @(
        "--garments", ($garments -join ","),
        "--shell-clear", "inside",
        "--shell-clear-garments", "Swat Armour,Swat Pants,Swat Gloves",
        "--rotate-z-garments", "Swat Helmet",
        "--output", $outBlend,
        "--report", $report
    )
    & $Blender --background $sources --python "A:\Zombera\scripts\blender\EquipClothesOnUmaBody.py" -- @fitArgs 2>&1 |
        Tee-Object -FilePath $fitLog |
        Where-Object { $_ -match "checks passed|verdict|SAVED|unresolved" } |
        ForEach-Object { Write-Host "    $($_.ToString().Trim())" }

    if (-not (Test-Path $outBlend)) { throw "fit produced no build - see $fitLog" }
    $txt = Get-Content $report -Raw
    if ($txt -match "verdict=FAIL") { throw "the fit's own verdict is FAIL - see $report" }
    # The gate is the COUNT, not the absence of the word FAIL: 80/80 passed once while the armour was invisible.
    # This block used to PRINT the fraction and never compare it - so the comment above it asserted a gate that
    # did not exist. Exactly 8 checks are recorded per garment per body (6 unconditional, then one of the
    # cloth/shell pair, then the pose test), which makes the expected total exact rather than approximate.
    $m = [regex]::Match($txt, "(\d+)\s*/\s*(\d+)\s+checks passed")
    if (-not $m.Success) { throw "no 'N / N checks passed' line in ${report} - verification did not run" }
    $got = [int]$m.Groups[1].Value
    $total = [int]$m.Groups[2].Value
    $expected = 8 * $garments.Count * 2
    Write-Host ("    {0} / {1} checks passed (expected {2} = 8 x {3} garments x 2 bodies)" -f $got, $total, $expected, $garments.Count)
    if ($got -ne $total) { throw ("{0} of {1} checks FAILED - see {2}" -f ($total - $got), $total, $report) }
    if ($total -ne $expected) { throw ("{0} checks recorded but {1} expected - a check label collided, see {2}" -f $total, $expected, $report) }
}

# ---------------------------------------------------------------- 3 female skin

if ($Stage -in @("skin", "all")) {
    Write-Host ""
    Write-Host "--- female skin: all seven slots -> Skin_Pink" -ForegroundColor Cyan
    $log = Join-Path $ClothesFit ("build{0}-skin.log" -f $Build)
    # "--keep-slots none": argparse reads a value starting with '-' as an option, so an empty string cannot be
    # used to mean "keep nothing" - measured, "--keep-slots ---" failed with "expected one argument". "none" is
    # simply a name no slot has.
    & $Blender --background $outBlend --python "A:\Zombera\AgentScripts\SetBodySkinMaterial.py" -- `
        --body UMA_Human_Female --material Skin_Pink --keep-slots "none" --out $outBlend *> $log
    Select-String -Path $log -Pattern "SKIN " | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
    if (-not (Select-String -Path $log -Pattern "SKIN saved")) {
        Select-String -Path $log -Pattern "Error|Traceback" | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
        throw "skin step did not save - see $log"
    }
}

# ---------------------------------------------------------------- 4 render

if ($Stage -in @("render", "all")) {
    Write-Host ""
    foreach ($g in @("Male", "Female")) {
        $outDir = Join-Path $ClothesFit ("build{0}-{1}" -f $Build, $g.Substring(0, 1))
        $body = "UMA_Human_$g"
        $keep = @($body) + ($garments | ForEach-Object { "{0}_{1}" -f $_, $g.Substring(0, 1) })
        Write-Host "--- render $g -> $outDir" -ForegroundColor Cyan
        $log = Join-Path $ClothesFit ("build{0}-render-{1}.log" -f $Build, $g)
        & $Blender --background $outBlend --python "A:\Zombera\AgentScripts\render_object_sheet.py" -- `
            --body $body --keep ($keep -join ",") --frame $body --views front,three_quarter,back `
            --out $outDir --pad 1.06 --res 900 *> $log
        Select-String -Path $log -Pattern "RENDERED|kept=|frame centre" | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
        if (-not (Select-String -Path $log -Pattern "DONE_SHEET")) {
            Select-String -Path $log -Pattern "Error|Traceback" | Select-Object -Last 4 |
                ForEach-Object { Write-Host "    $($_.Line.Trim())" }
            throw "render failed for $g - see $log"
        }
    }
}

if ($Stage -in @("assemble", "fit", "skin", "all")) {
    Write-Host ""
    Write-Host ("build{0}.blend  ({1} MB)" -f $Build, [math]::Round((Get-Item $outBlend).Length / 1MB, 1))
    Write-Host ("report         {0}" -f $report)
}
Write-Host "DONE_BUILD_$Build" -ForegroundColor Green
