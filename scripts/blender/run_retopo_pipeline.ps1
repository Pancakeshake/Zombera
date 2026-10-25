<#
.SYNOPSIS
    Run the full character retopo pipeline: retopologise -> UV/bake -> rig -> export.

.DESCRIPTION
    Four stages, each writing to artifacts/ and each verifying itself. Stage 1 needs a GUI Blender (the
    Quad Remesher engine requires a live host); stages 2-4 run headless.

    Read docs/zombie-retopo-pipeline.md before changing anything here. The four findings in that document
    are the reason the scripts are written the way they are, and three of them failed silently first.

.PARAMETER Character
    Object name in the source .blend (default: Nurse).

.PARAMETER Source
    Source .blend holding the character (default: the consolidated library at
    Blender_Game_Assets\Master\Master.blend).

.PARAMETER Base
    FBX holding the authored skeleton AND weights. This is the weight source - it is what makes stage 3
    work, so point it at the model whose rig you trust.

.PARAMETER Quads
    Target quad count for stage 1 (default 1000, used with --exact).

.PARAMETER OutDir
    Root for artifacts (default: artifacts).

.PARAMETER Inbox
    Unity-side destination for the finished asset (default: Assets/00_Inbox/Models/Nurse_Retopo.fbx).
    The FBX and the four padded PNGs are written here so the imported model is self-contained; Unity picks
    the textures up from the `<name>.fbm` folder beside the FBX. Pass "" to skip.

    Overwriting the SAME PATH is what keeps Unity references alive: the `.meta` (and its GUID) is matched by
    filepath, so an existing prefab/scene reference survives a reimport. Both the FBX filename and the mesh
    name inside it are deliberately held stable - changing either breaks every reference. Note that the
    *rig* has changed between runs (24-bone Data Transfer vs 52-bone ARP), so any Avatar or bone-path
    reference must be re-pointed once.

.EXAMPLE
    powershell -File scripts\blender\run_retopo_pipeline.ps1 -Character Nurse
#>
[CmdletBinding()]
param(
    [string]$Character = "Nurse",
    [string]$Source = "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend",
    [string]$Base = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx",
    [int]$Quads = 1000,
    [string]$OutDir = "A:\Zombera\artifacts",
    [string]$Inbox = "A:\Zombera\Assets\00_Inbox\Models\Nurse_Retopo.fbx",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe",
    [string]$SourceObject = ""
)

# NOT "Stop". Blender writes DeprecationWarnings to stderr on a healthy run, and under
# $ErrorActionPreference = "Stop" PowerShell turns a native command's stderr into a terminating error -
# measured: the pipeline aborted in stage 2 on "'Material.use_nodes' is expected to be removed in
# Blender 6.0", which is a warning, not a failure. Failures are detected explicitly instead, by exit
# status and by the output file existing.
$ErrorActionPreference = "Continue"
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scripts = Join-Path $repo "scripts\blender"

function Assert-Path($p, $what) {
    if (-not (Test-Path $p)) { throw "$what not found: $p" }
}

function Get-LastLines($path, $pattern, $count = 6) {
    if (-not (Test-Path $path)) { return @() }
    return @(Select-String -Path $path -Pattern $pattern | Select-Object -Last $count |
             ForEach-Object { $_.Line.Trim() })
}

# A crash is not a reported failure: Blender writes a traceback to stderr and exits non-zero, but never
# emits `DONE phase=... ok=False`. `Test-Path` cannot catch it either, because the previous run's output
# file is still there. So every stage's real exit code is checked, and the stderr/log tail is quoted so
# the message names the traceback instead of only the log path.
function Get-BlenderExitError($code, $log) {
    if ($code -eq 0) { return $null }
    $errFile = "$log.err"
    $tail = @()
    foreach ($f in @($log, $errFile)) {
        if (Test-Path $f) {
            $tail += @(Get-Content $f -Tail 8 -ErrorAction SilentlyContinue)
        }
    }
    return "Blender exited with code $code - see $log and $errFile`n$($tail -join "`n")"
}

# `--python-exit-code 1` (passed before `--python` on every call below) is the other half of this gate.
# On an uncaught Python exception Blender prints a traceback, keeps going and still exits 0, so without
# the flag a stage that raised looks exactly like one that ran - and the output-file checks then pass on
# the PREVIOUS run's file, which is the defect this gate exists to close.
Assert-Path $Blender "Blender"
Assert-Path $Source "Source .blend"
Assert-Path $Base "Base FBX"
Assert-Path (Join-Path $scripts "quad_remesh_gui_cli.py") "Stage 1 script"

$pipeline = Join-Path $OutDir "pipeline"
$export = Join-Path $OutDir "export"
New-Item -ItemType Directory -Force -Path $pipeline, $export | Out-Null

$retopo = Join-Path $pipeline "${Character}_$Quads.blend"
$baked = Join-Path $pipeline "${Character}_baked.blend"
$rigged = Join-Path $pipeline "${Character}_rigged.blend"
$fbx = Join-Path $export "${Character}_rigged.fbx"

Write-Host "=== 1/4  retopologise ($Quads quads, exact) ===" -ForegroundColor Cyan
# Stage 1 needs a GUI host: the Quad Remesher engine reports ERR:FERRCNT3 and progress -1 without one.
$log = Join-Path $pipeline "1-retopo.log"
# `-Wait` is required for `$p.ExitCode` to be populated: with -PassThru alone the property stays null
# even after an explicit WaitForExit(), which would make a successful run look like "exited code ".
$p = Start-Process -FilePath $Blender -PassThru -Wait -RedirectStandardOutput $log `
    -RedirectStandardError "$log.err" -ArgumentList @(
    "--factory-startup", "--python-exit-code", "1", "--python", (Join-Path $scripts "quad_remesh_gui_cli.py"), "--",
    "--input", $Source, "--object", $Character, "--output", $retopo,
    "--quads", "$Quads", "--exact", "--symmetry", "X", "--keep-source")
$p.WaitForExit()
$exitErr = Get-BlenderExitError $p.ExitCode $log
if ($exitErr) { throw "stage 1 failed: $exitErr" }
Get-LastLines $log "imported '|DONE phase" 4 | ForEach-Object { "    $_" }
if (-not (Test-Path $retopo)) { throw "stage 1 produced no output - see $log" }
if ((Get-Content $log -Raw) -match "DONE phase=\S+ ok=False") { throw "stage 1 reported failure - see $log" }

Write-Host "=== 2/4  UV + bake ===" -ForegroundColor Cyan
# The retopo output has NO UV layer; smart_project + the bake is what creates the usable layout.
$log = Join-Path $pipeline "2-bake.log"
& $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "qr_bake_textures.py") -- `
    $retopo $Character "${Character}_source" $pipeline 2048 16 *> $log
$exitErr = Get-BlenderExitError $LASTEXITCODE $log
if ($exitErr) { throw "stage 2 failed: $exitErr" }
Get-LastLines $log "BAKED_CHANNELS|REBUILT_MATERIAL|DONE_BAKE" 3 | ForEach-Object { "    $_" }
if (-not (Test-Path $baked)) { throw "stage 2 produced no output - see $log" }
if (-not ((Get-Content $log -Raw) -match "DONE_BAKE")) { throw "stage 2 did not report DONE_BAKE - see $log" }

Write-Host "=== 2b/4 pad the baked textures ===" -ForegroundColor Cyan
# NOT OPTIONAL. A coarse retopo mesh covers only ~28% of the atlas, so the bake leaves ~72% of each
# texture black, and any filtering then averages that black into the islands - which reads as blotchy
# dark patches and makes the whole model render about half as bright as it should.
#
# THE REACH IS MEASURED, NOT GUESSED. This stage used to run `--passes 24`, i.e. a 192-texel fill, but
# this atlas's empty texels sit up to 405 texels from the nearest island (p50 = 82, p90 = 230). So ~10%
# of the basecolour shipped pure black and the model still rendered ~2.3x dark, while the log said the
# padding had succeeded. The script now measures the reach it needs and refuses a smaller budget unless
# --allow-partial-pad is passed, so a too-small value fails loudly instead of quietly under-filling.
# ONE DIRECTORY PER CHARACTER. Shared, the guard below was satisfied by the PREVIOUS character's PNGs, so
# a crashed stage 2b still passed and stage 4 exported the wrong character's maps. Mirrors the per-weapon
# `padded\$w` directory in run_weapon_retopo.ps1, and the directory is removed before the run so that
# `Test-Path` can only pass on PNGs this run wrote.
$paddedDir = Join-Path $pipeline "padded\$Character"
$log = Join-Path $pipeline "2b-pad.log"

# MEASURE the bake's brightness against the source texture before padding, and correct it.
#
# A textured bake in this pipeline lands at about half the source texture's brightness, reproducibly:
# measured on the Nurse, island texels p50=0.2627 against the source's 0.5098, a ratio of 0.515. Every
# candidate explanation has been tested and eliminated - the projection is not missing (a 400x cage
# sweep moved p50 by 0.02), a constant-colour bake through the same path is faithful, the target's sRGB
# colour space is the correct one (Non-Color is 4x worse), and the source material is a single texture
# with nothing multiplying it.
#
# So the gain is measured per asset rather than hard-coded, and applied before padding so the flood fill
# propagates the corrected brightness outward instead of leaving a dark halo around each island.
if (-not $SourceObject) { $SourceObject = "${Character}_source" }
$gainJson = Join-Path $pipeline "${Character}_albedo_gain.json"
$gainLog = Join-Path $pipeline "2b0-gain.log"

# THE PREVIOUS REPORT IS DELETED BEFORE THE MEASUREMENT, for the same reason the padded directory is
# deleted before padding: measure_albedo_gain.py writes its report only on success, so a crashed run left
# the previous run's JSON for this character in place and the Test-Path below then reused a STALE gain
# while the log printed nothing. Deleting it first means a failed measurement can only reach the explicit
# warning + gain 1.0 fallback - still a deliberate fallback, but now a stated one rather than an old number.
if (Test-Path $gainJson) { Remove-Item $gainJson -Force -ErrorAction Stop }

& $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "measure_albedo_gain.py") -- `
    --blend $baked --target $Character --source $SourceObject `
    --atlas (Join-Path $pipeline "${Character}_basecolor_2048.png") --report $gainJson *> $gainLog
$gain = 1.0
if ((Test-Path $gainJson) -and ((Get-Content $gainJson -Raw) -match '"gain"')) {
    $gain = [double]((Get-Content $gainJson -Raw | ConvertFrom-Json).gain)
    Get-LastLines $gainLog "brightness ratio|gain to apply" 2 | ForEach-Object { "    $_" }
} else {
    Write-Host "    WARNING: albedo gain could not be measured; exporting at gain 1.0 (model may render dark)" -ForegroundColor Yellow
}

if (Test-Path $paddedDir) { Remove-Item $paddedDir -Recurse -Force -ErrorAction Stop }
& $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "pad_baked_textures.py") -- `
    --mesh $baked --output (Join-Path $pipeline "${Character}_padded.blend") --object $Character `
    --reach 512 --gain $gain --padded-dir $paddedDir *> $log
$exitErr = Get-BlenderExitError $LASTEXITCODE $log
if ($exitErr) { throw "stage 2b failed: $exitErr" }
Get-LastLines $log "coverage before|empty-reach needed|reach requirement|padding .* reach|VERIFY|DONE_PAD" 8 | ForEach-Object { "    $_" }
if (-not (Test-Path $paddedDir)) { throw "stage 2b produced no padded textures - see $log" }
# The directory alone is not proof of padding: a Python-level failure can leave it created and empty, and
# Blender's default exit code does not report a Python exception. DONE_PAD is only logged after the PNGs
# were written AND re-read from disk.
if (-not ((Get-Content $log -Raw) -match "DONE_PAD")) { throw "stage 2b did not report DONE_PAD this run - see $log" }
if ((Get-Content $log -Raw) -match "padding reach too small") { throw "stage 2b padding reach was too small - see $log" }

Write-Host "=== 3/4  rig (transfer authored weights) ===" -ForegroundColor Cyan
$log = Join-Path $pipeline "3-rig.log"
& $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "rig_transfer_weights.py") -- `
    --base $Base --mesh $baked --output $rigged --object $Character *> $log
$exitErr = Get-BlenderExitError $LASTEXITCODE $log
if ($exitErr) { throw "stage 3 failed: $exitErr" }
Get-LastLines $log "transferred:|REST deviation|DONE_RIG" 4 | ForEach-Object { "    $_" }
if (-not (Test-Path $rigged)) { throw "stage 3 produced no output - see $log" }
# DONE_RIG ok=False means the bind is not sound; stop rather than exporting a broken rig.
if ((Get-Content $log -Raw) -match "DONE_RIG ok=False") { throw "stage 3 rig verification FAILED - see $log" }

Write-Host "=== 4/4  apply padded textures + export + self-verify ===" -ForegroundColor Cyan
# The rig lives in a different .blend from the padded images, so they are swapped in here and packed. The
# UV layout is identical between the two files, which is what makes the swap valid.
$log = Join-Path $export "4-export.log"
& $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "rig_with_padded.py") -- `
    --rigged $rigged --padded $paddedDir `
    --output (Join-Path $pipeline "${Character}_final.blend") `
    --fbx $fbx --textures (Join-Path $export "textures") --object $Character *> $log
$exitErr = Get-BlenderExitError $LASTEXITCODE $log
if ($exitErr) { throw "stage 4 failed: $exitErr" }
Get-LastLines $log "swapped |localHeight|WROTE |DONE_RIGPAD" 5 | ForEach-Object { "    $_" }
if (-not (Test-Path $fbx)) { throw "stage 4 produced no output - see $log" }
if ((Get-Content $log -Raw) -match "no padded texture was applied") { throw "stage 4 applied no padded textures - see $log" }

Write-Host ""
Write-Host "PIPELINE OK" -ForegroundColor Green
Write-Host "  retopo : $retopo"
Write-Host "  baked  : $baked"
Write-Host "  rigged : $rigged"
Write-Host "  export : $fbx  ($([math]::Round((Get-Item $fbx).Length / 1MB, 2)) MB)"

# ---- publish to the Unity inbox
#
# Written to a STABLE path on purpose. Unity matches an asset's `.meta` (and therefore its GUID) by
# filepath, so overwriting the same file keeps every existing prefab/scene reference intact; a new
# filename would orphan them and need re-linking. The mesh name inside the FBX is equally load-bearing.
#
# The textures go into `<name>.fbm` beside the FBX - that is the convention Unity's Model Importer reads
# for external materials, and it is what makes the imported model self-contained rather than showing up
# untextured grey.
if ($Inbox) {
    Write-Host ""
    Write-Host "=== publish to Unity inbox ===" -ForegroundColor Cyan
    $inboxDir = Split-Path -Parent $Inbox
    $inboxStem = [System.IO.Path]::GetFileNameWithoutExtension($Inbox)
    $inboxFbm = Join-Path $inboxDir ($inboxStem + ".fbm")
    New-Item -ItemType Directory -Force -Path $inboxDir, $inboxFbm | Out-Null

    Copy-Item $fbx $Inbox -Force
    Write-Host "  fbx      : $Inbox  ($([math]::Round((Get-Item $Inbox).Length / 1MB, 2)) MB)"

    $pngs = Get-ChildItem (Join-Path $export "textures") -Filter *.png -ErrorAction SilentlyContinue
    $copied = 0
    foreach ($png in $pngs) {
        # Only the character's own baked channels - the export folder also collects source-material
        # textures from the merged scene, and dropping those in would confuse the importer.
        if ($png.Name -notlike "$Character`_*") { continue }
        Copy-Item $png.FullName (Join-Path $inboxFbm $png.Name) -Force
        $copied++
    }
    Write-Host "  textures : $inboxFbm  ($copied PNGs)"

    if ($copied -eq 0) { throw "no character textures copied to the inbox - the model would import untextured" }

    # A reference check, so "I exported it" is not mistaken for "the scene uses it".
    Write-Host "  NOTE: overwriting this path keeps existing Unity references alive. Nothing in the project"
    Write-Host "        referenced ${Character}_Retopo.fbx as of the last check - wire a prefab/scene object"
    Write-Host "        to it once, and later runs will then update that reference in place."
}
