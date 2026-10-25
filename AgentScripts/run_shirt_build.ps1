<#
.SYNOPSIS
    Assemble the padded retopo'd White_Shirt, fit it to both UMA bodies, repaint the female, and render the build.

.DESCRIPTION
    This is AgentScripts\run_swat_build.ps1 with ONLY what the shirt needs changed. The SWAT pipeline is kept as
    the control: same stages, same gates, same fit flags, same render framing.

      1 assemble   swap the PADDED retopo'd White_Shirt into a copy of the source blend. The source blend is
                   clothes-fit\swat-lowpoly.blend - the exact base the swat build used - because it holds BOTH
                   UMA bodies (male 3328 v, female 3488 v) and the ORIGINAL White_Shirt (481 v / 438 f, material
                   White_Shirt_baked with its four 2048^2 maps) and no previously fitted shirt. READ-ONLY.
      2 fit        run EquipClothesOnUmaBody.py with the -Recipe flags (default `best`, see below).
      3 skin       repaint the female's UMA slots so both bodies read the same in a render.
      4 render     Cycles/CPU orthographic sheet per body, framed on the BODY so builds and genders compare.

    -Control repeats the fit on the ORIGINAL (un-retopo'd, unpadded) White_Shirt already in the base blend, with
    identical flags and identical render framing, into <Root>\control\. The assemble stage is skipped for it.

.PARAMETER Stage
    assemble | fit | skin | render | all   (default: all)

.PARAMETER Build
    Build number. Input/output paths derive from it. 219 is fresh: clothes-fit\build*.blend stops at 218 and no
    build219.blend exists anywhere under clothes-fit.

.PARAMETER Control
    Fit the original shirt from the base blend into <Root>\control\ instead of the padded retopo.

.PARAMETER PaddedBlend
    Explicit padded retopo .blend to swap in. Empty (default) keeps <Root>\padded-shirt\White_Shirt_padded.blend.

.PARAMETER Label
    Free-text banner label only; empty keeps the original "padded retopo White_Shirt".

.PARAMETER Recipe
    best (default) | swat. `best` is the fit measured best on the 1500-quad retopo'd shirt across the
    shirt-fit-iter loop (lab: clothes-fit\shirt-iter\iter20\lab\w1): 20/20 checks on both bodies, score
    38.83 M / 46.27 F, folds 14 / 25, 0 face centres inside either body, hem 1.048 / 1.095 m, sleeve openings
    on the upper arm. Against the old default (`--conform-iterations 32 --hem-restore`: 18/20, 63.40 / 68.31)
    each flag earns its place:
      --seat-by shoulders            the placer lifted the whole shirt +0.19 m to seat its long hem, leaving the
                                     sleeves above the arms; conform then flattened them onto the shoulders
      --hem-below-hip 0.03           shorten straight to the waist instead of stretching 38 cm and cutting back
      --hem-restore                  the conform relax walks the hem up; this puts it back on the waist
      --collar-dip 0.04 --collar-radius 0.09   front scoop 12.6 -> 5.4 cm, male collar z 1.707 vs 1.706 ref
      --sleeve-trim 0                male folds 38 -> 14
      --sleeve-size (F only, 14 rings)  female sleeve sat 9 cm off the arm axis; opening 0.031 -> 0.061 m
      --face-clearance 0.008         bust tips poked through 6 face centres (whose corners were all outside)
    It runs WITHOUT --shell-clear, as measured. `swat` is the old swat-armour flag set (honours -ShellClear).

.PARAMETER ShellClear
    Only with -Recipe swat. $true keeps --shell-clear inside scoped to White_Shirt; $false drops BOTH
    --shell-clear and --shell-clear-garments, so the fit runs on the script's pure defaults.

.PARAMETER ExtraFitArgs
    Extra tokens appended to the fit command line AFTER --garments/--shell-clear/--output/--report.
    Empty (default) leaves the command line exactly as before.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File AgentScripts\run_shirt_build.ps1 -Build 219 -Stage fit
.EXAMPLE
    # Fit + render the measured best recipe on an already-assembled 1500-quad source.
    powershell -ExecutionPolicy Bypass -File AgentScripts\run_shirt_build.ps1 -Build 230 -Stage fit `
        -Root clothes-fit\shirt-iter\iter01\b230
#>
[CmdletBinding()]
param(
    [ValidateSet("assemble", "fit", "skin", "render", "all")]
    [string]$Stage = "all",
    [int]$Build = 219,
    [switch]$Control,
    [string]$Base = "A:\Zombera\clothes-fit\swat-lowpoly.blend",
    [string]$Root = "A:\Zombera\clothes-fit\shirt-retopo",
    # Explicit padded retopo blend to swap in. Empty keeps the original behaviour: <Root>\padded-shirt\White_Shirt_padded.blend.
    [string]$PaddedBlend = "",
    # Free-text label printed in the banner only. Empty keeps the original label.
    [string]$Label = "",
    # Fit flag set: the measured best shirt fit, or the old swat-armour flags.
    [ValidateSet("best", "swat")]
    [string]$Recipe = "best",
    # -Recipe swat only: $true keeps the swat shell-clear flags; $false drops them entirely (pure fit defaults).
    [bool]$ShellClear = $true,
    # Extra fit args appended after the existing ones. Empty keeps the old command line byte for byte.
    [string[]]$ExtraFitArgs = @(),
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
)

$ErrorActionPreference = "Continue"

$garments = @("White_Shirt")
$PaddedRoot = $Root
$work = if ($Control) { Join-Path $Root "control" } else { $Root }
if (-not (Test-Path $work)) { New-Item -ItemType Directory -Path $work | Out-Null }

$sources = if ($Control) { $Base } else { Join-Path $Root "shirt-padded-src.blend" }
$outBlend = Join-Path $work ("build{0}.blend" -f $Build)
$report = Join-Path $work ("build{0}.txt" -f $Build)

function Slug([string]$name) {
    # The padded input was copied to padded-shirt\White_Shirt_padded.blend, so the shirt's slug is shirt.
    if ($name -eq "White_Shirt") { return "shirt" }
    return (($name -replace '^\s*Swat\s+', '').ToLower() -replace '\s+', '-')
}

$script:stageSw = $null
function Begin-Stage([string]$n) {
    $script:stageSw = [Diagnostics.Stopwatch]::StartNew()
    Write-Host ("STAGE_BEGIN {0} {1:o}" -f $n, (Get-Date))
}
function End-Stage([string]$n) {
    Write-Host ("STAGE_END {0} elapsed={1:N1}s" -f $n, $script:stageSw.Elapsed.TotalSeconds)
}

$label = if ($Control) { "control (original White_Shirt)" } elseif ($Label) { $Label } else { "padded retopo White_Shirt" }
Write-Host ("=== build {0}  stage={1}  input={2} ===" -f $Build, $Stage, $label) -ForegroundColor Cyan
foreach ($p in @($Blender, $Base)) {
    if (-not (Test-Path $p)) { throw "missing: $p" }
}

# ---------------------------------------------------------------- 1 assemble the padded object

if ($Stage -in @("assemble", "all")) {
    Begin-Stage "assemble"
    if ($Control) {
        Write-Host "--- control: original White_Shirt comes from $Base - no assembly"
    } else {
        $p = if ($PaddedBlend) { $PaddedBlend } else { Join-Path (Join-Path $PaddedRoot ("padded-" + (Slug $garments[0]))) "$($garments[0])_padded.blend" }
        if (-not (Test-Path $p)) { throw "no padded blend for $($garments[0]) ($p)" }
        $replace = "{0}:{1}" -f $garments[0], $p

        Write-Host ""
        Write-Host "--- assemble padded source -> $sources" -ForegroundColor Cyan
        $log = Join-Path $work ("build{0}-assemble.log" -f $Build)
        & $Blender --background $Base --python "A:\Zombera\AgentScripts\AssembleGarmentSources.py" -- `
            --replace $replace --out $sources *> $log

        if ((Get-Content $log -Raw) -match "NOT IN|expected 1 appended") {
            Select-String -Path $log -Pattern "ASSEMBLE" | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
            throw "assembly reported a problem - see $log"
        }
        Select-String -Path $log -Pattern "ASSEMBLE" | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
        if (-not (Test-Path $sources)) { throw "assembly produced no file - see $log" }
    }
    End-Stage "assemble"
}

# ---------------------------------------------------------------- 2 fit both bodies

if ($Stage -in @("fit", "all")) {
    Begin-Stage "fit"
    Write-Host ""
    Write-Host "--- fit -> $outBlend" -ForegroundColor Cyan
    $fitLog = Join-Path $work ("build{0}-fit.log" -f $Build)

    # `best`: the measured shirt fit (see .PARAMETER Recipe for what each flag fixed). `swat`: the swat build's
    # flags with only the garment list changed - shell clearance on the cloth shells and no --rotate-z-garments
    # because there is no helmet; -ShellClear:$false drops both shell-clear flags.
    $fitArgs = @("--garments", ($garments -join ","))
    if ($Recipe -eq "best") {
        $fitArgs += @("--conform-iterations", "24", "--hem-restore", "--seat-by", "shoulders",
                      "--hem-below-hip", "0.03", "--collar-dip", "0.04", "--collar-radius", "0.09",
                      "--face-clearance", "--face-clearance-standoff", "0.008", "--sleeve-trim", "0",
                      "--sleeve-size", "--sleeve-size-bodies", "F", "--sleeve-size-rings", "14")
    } elseif ($ShellClear) {
        $fitArgs += @("--shell-clear", "inside", "--shell-clear-garments", "White_Shirt")
    }
    $fitArgs += @("--output", $outBlend, "--report", $report)
    if ($ExtraFitArgs.Count -gt 0) { $fitArgs += $ExtraFitArgs }
    Write-Host ("    fit args: {0}" -f ($fitArgs -join " "))
    & $Blender --background $sources --python "A:\Zombera\scripts\blender\EquipClothesOnUmaBody.py" -- @fitArgs 2>&1 |
        Tee-Object -FilePath $fitLog |
        Where-Object { $_ -match "checks passed|verdict|SAVED|unresolved" } |
        ForEach-Object { Write-Host "    $($_.ToString().Trim())" }

    if (-not (Test-Path $outBlend)) { throw "fit produced no build - see $fitLog" }
    $txt = Get-Content $report -Raw
    if ($txt -match "verdict=FAIL") { throw "the fit's own verdict is FAIL - see $report" }
    # Exactly 10 checks are recorded per garment per body for a shirt (the swat build recorded 8; the shirt's
    # report says "1 garments x 2 bodies x 10, plus 0 sleeve check(s)").
    $m = [regex]::Match($txt, "(\d+)\s*/\s*(\d+)\s+checks passed")
    if (-not $m.Success) { throw "no 'N / N checks passed' line in ${report} - verification did not run" }
    $got = [int]$m.Groups[1].Value
    $total = [int]$m.Groups[2].Value
    $expected = 10 * $garments.Count * 2
    Write-Host ("    {0} / {1} checks passed (expected {2} = 10 x {3} garments x 2 bodies)" -f $got, $total, $expected, $garments.Count)
    if ($got -ne $total) { throw ("{0} of {1} checks FAILED - see {2}" -f ($total - $got), $total, $report) }
    if ($total -ne $expected) { throw ("{0} checks recorded but {1} expected - a check label collided, see {2}" -f $total, $expected, $report) }
    End-Stage "fit"
}

# ---------------------------------------------------------------- 3 female skin

if ($Stage -in @("skin", "all")) {
    Begin-Stage "skin"
    Write-Host ""
    Write-Host "--- female skin: all seven slots -> Skin_Pink" -ForegroundColor Cyan
    $log = Join-Path $work ("build{0}-skin.log" -f $Build)
    & $Blender --background $outBlend --python "A:\Zombera\AgentScripts\SetBodySkinMaterial.py" -- `
        --body UMA_Human_Female --material Skin_Pink --keep-slots "none" --out $outBlend *> $log
    Select-String -Path $log -Pattern "SKIN " | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
    if (-not (Select-String -Path $log -Pattern "SKIN saved")) {
        Select-String -Path $log -Pattern "Error|Traceback" | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
        throw "skin step did not save - see $log"
    }
    End-Stage "skin"
}

# ---------------------------------------------------------------- 4 render

if ($Stage -in @("render", "all")) {
    Begin-Stage "render"
    Write-Host ""
    foreach ($g in @("Male", "Female")) {
        $outDir = Join-Path $work ("build{0}-{1}" -f $Build, $g.Substring(0, 1))
        $body = "UMA_Human_$g"
        $keep = @($body) + ($garments | ForEach-Object { "{0}_{1}" -f $_, $g.Substring(0, 1) })
        Write-Host "--- render $g -> $outDir" -ForegroundColor Cyan
        $log = Join-Path $work ("build{0}-render-{1}.log" -f $Build, $g)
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
    End-Stage "render"
}

if ($Stage -in @("assemble", "fit", "skin", "all") -and (Test-Path $outBlend)) {
    Write-Host ""
    Write-Host ("build{0}.blend  ({1} MB)" -f $Build, [math]::Round((Get-Item $outBlend).Length / 1MB, 1))
    Write-Host ("report         {0}" -f $report)
}
Write-Host "DONE_BUILD_$Build" -ForegroundColor Green
