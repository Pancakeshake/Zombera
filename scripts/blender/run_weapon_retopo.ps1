<#
.SYNOPSIS
    Retopologise + UV + bake + pad + export every melee weapon from the master weapons blend.

.DESCRIPTION
    Runs the five-stage retopo pipeline once per weapon. Unlike run_retopo_pipeline.ps1 there is no rig
    stage - a weapon has no skeleton - and the SOURCE is the master .blend rather than a character .blend.

    Read docs/zombie-retopo-pipeline.md first. Three things here are deliberate and were each learned the
    hard way:

    1. `--symmetry none`. Stage 1 defaults to X symmetry, which is right for a character and wrong for every
       weapon in this set: an axe has a blade on one side, a katana has an edge on one side, and mirroring
       folds them onto themselves.

    2. **A padded-texture directory PER WEAPON.** `pad_baked_textures.py` defaults to
       `<output dir>/padded_textures`, and the export stage reads back from that same directory. Shared
       across weapons, the second weapon's export would find the FIRST weapon's PNGs sitting there - and
       because the names include the object (`Fire_Axe_basecolor_1024.png`) the failure is a missing-file
       skip rather than a wrong-texture load, but it still exports unpadded. Measured on the nurse pipeline
       the shared directory also defeated a `Test-Path` guard, because stale PNGs from a previous character
       kept it non-empty.

    3. Stage 1 needs a LIVE GUI host - Quad Remesher reports `ERR:FERRCNT3` and `progress.txt = -1` under
       `--background`. Hence Start-Process without `--background` for that stage only.

.PARAMETER Weapons
    Object names as they appear in the master blend (default: the five in its Melee collection).

.PARAMETER Master
    The master blend to extract from (default: the consolidated library at
    Blender_Game_Assets\Weapons\Weapons.blend).

.PARAMETER Quads
    Target quad count per weapon (default 500, used with --exact).

.EXAMPLE
    powershell -File scripts\blender\run_weapon_retopo.ps1
    powershell -File scripts\blender\run_weapon_retopo.ps1 -Weapons Katana -Quads 800
#>
[CmdletBinding()]
param(
    # The master's `Melee` collection holds SEVEN objects. `Hunting_Knife` and `Kitchen_Knife` are in it but
    # have no `Weapons/Melee/<name>/` folder under Assets, so they are easy to miss when the set is read
    # off the project tree instead of off the blend.
    [string[]]$Weapons = @("Fire_Axe", "Frying_Pan", "Katana", "Pool_Cue", "Sledge_Hammer",
                           "Hunting_Knife", "Kitchen_Knife"),
    [string]$Master = "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend",
    [int]$Quads = 500,
    [int]$Res = 1024,
    # REACH IS A CAP, NOT A BUDGET. `pad_baked_textures.py` measures the reach each atlas actually needs and
    # uses `max(requested, needed)`, so a generous value here can never under-fill - it only stops the stage
    # refusing. Measured: 512 is enough for a character-sized atlas (the Nurse needed 405) but NOT for a
    # weapon, whose unwrap is far sparser - the Pool_Cue covers 5.8% of its atlas and needs 924 texels, and
    # the stage refused with "--reach 512 but this atlas needs 924 texels (44% of the background would stay
    # black)". A refused run costs the whole batch, so the cap is set above any 1024 atlas can require.
    [int]$Reach = 1600,
    [string]$OutDir = "A:\Zombera\artifacts",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe",
    [switch]$SkipExisting
)

# NOT "Stop": Blender writes DeprecationWarnings to stderr on a healthy run and PowerShell turns a native
# command's stderr into a terminating error under Stop. Failures are detected explicitly instead.
$ErrorActionPreference = "Continue"
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scripts = Join-Path $repo "scripts\blender"
$pipeline = Join-Path $OutDir "pipeline"
$export = Join-Path $OutDir "export"
New-Item -ItemType Directory -Force -Path $pipeline, $export | Out-Null

if (-not (Test-Path $Blender)) { throw "Blender not found: $Blender" }
if (-not (Test-Path $Master)) { throw "Master blend not found: $Master" }

# A crash is not a reported failure: Blender writes a traceback to stderr and exits non-zero, but never
# emits `DONE ... ok=False`, and the previous run's output still satisfies Test-Path. Check the real exit
# code at every stage and quote the stderr/log tail, so the message names the traceback.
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
$results = @()

foreach ($w in $Weapons) {
    Write-Host ""
    Write-Host "================ $w ================" -ForegroundColor Cyan

    $src = Join-Path $pipeline "${w}_source.blend"
    $retopo = Join-Path $pipeline "${w}_$Quads.blend"
    $baked = Join-Path $pipeline "${w}_baked.blend"
    $padded = Join-Path $pipeline "${w}_padded.blend"
    $final = Join-Path $pipeline "${w}_final.blend"
    $padDir = Join-Path $pipeline "padded\$w"
    $fbx = Join-Path $export "${w}_Retopo.fbx"
    $texDir = Join-Path $export "textures\$w"
    $status = [ordered]@{ weapon = $w; extract = ""; retopo = ""; bake = ""; pad = ""; export = ""; quads = $null }

    # ---- 0. extract from the master
    if ($SkipExisting -and (Test-Path $src)) {
        Write-Host "  0/5 extract  (skipped, exists)" -ForegroundColor DarkGray
        $status.extract = "skipped"
    } else {
        $log = Join-Path $pipeline "$w-0-extract.log"
        & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "extract-weapon-source.py") -- `
            --blend $Master --object $w --output $src *> $log
        $exitErr = Get-BlenderExitError $LASTEXITCODE $log
        if ($exitErr) { throw "$w : extract failed: $exitErr" }
        if (-not (Test-Path $src)) { throw "$w : extract produced no output - see $log" }
        $sizeMb = [math]::Round((Get-Item $src).Length / 1MB, 1)
        Write-Host "  0/5 extract  -> $sizeMb MB" -ForegroundColor Green
        $status.extract = "$sizeMb MB"
    }

    # ---- 1. retopo (GUI host required)
    if ($SkipExisting -and (Test-Path $retopo)) {
        Write-Host "  1/5 retopo   (skipped, exists)" -ForegroundColor DarkGray
        $status.retopo = "skipped"
    } else {
        $log = Join-Path $pipeline "$w-1-retopo.log"
        # `-Wait` is required for `$p.ExitCode` to be populated: with -PassThru alone it stays null even
        # after an explicit WaitForExit(), which would make a successful run look like a crash.
        $p = Start-Process -FilePath $Blender -PassThru -Wait -RedirectStandardOutput $log `
            -RedirectStandardError "$log.err" -ArgumentList @(
            "--factory-startup", "--python-exit-code", "1", "--python", (Join-Path $scripts "quad_remesh_gui_cli.py"), "--",
            "--input", $src, "--object", $w, "--output", $retopo,
            "--quads", "$Quads", "--exact", "--symmetry", "none", "--keep-source")
        $p.WaitForExit()
        $exitErr = Get-BlenderExitError $p.ExitCode $log
        if ($exitErr) { throw "$w : stage 1 failed: $exitErr" }
        if (-not (Test-Path $retopo)) { throw "$w : stage 1 produced no output - see $log" }
        $line = (Select-String -Path $log -Pattern "DONE phase=" | Select-Object -Last 1).Line
        if ($line -match "ok=False") { throw "$w : stage 1 reported failure - see $log" }
        $imported = (Select-String -Path $log -Pattern "imported '" | Select-Object -Last 1).Line
        Write-Host "  1/5 retopo   $($imported -replace '^\[qr-cli\]\s*','')" -ForegroundColor Green
        $status.retopo = ($imported -replace '^\[qr-cli\]\s*imported\s*','')
        # `polys=` on that same line is the retopo's measured face count. Parsed HERE, not after the
        # branches: $imported keeps the previous weapon's line when this stage is skipped.
        if ($imported -match 'polys=(\d+)') { $status.quads = [int]$Matches[1] }
    }

    # ---- 2. UV + bake
    $log = Join-Path $pipeline "$w-2-bake.log"
    & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "qr_bake_textures.py") -- `
        $retopo $w "${w}_source" $pipeline $Res 16 *> $log
    $exitErr = Get-BlenderExitError $LASTEXITCODE $log
    if ($exitErr) { throw "$w : stage 2 failed: $exitErr" }
    if (-not (Test-Path $baked)) { throw "$w : stage 2 produced no output - see $log" }
    if (-not ((Get-Content $log -Raw) -match "DONE_BAKE")) { throw "$w : stage 2 did not report DONE_BAKE - see $log" }
    $chans = (Select-String -Path $log -Pattern "BAKED_CHANNELS" | Select-Object -Last 1).Line
    $rebuilt = (Select-String -Path $log -Pattern "REBUILT_MATERIAL" | Select-Object -Last 1).Line
    Write-Host "  2/5 bake     $($chans -replace '^BAKED_CHANNELS\s*','')" -ForegroundColor Green
    $status.bake = ($chans -replace '^BAKED_CHANNELS\s*','')

    # ---- 3. pad (per-weapon directory)
    $log = Join-Path $pipeline "$w-3-pad.log"
    & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "pad_baked_textures.py") -- `
        --mesh $baked --output $padded --object $w --reach $Reach --padded-dir $padDir *> $log
    $exitErr = Get-BlenderExitError $LASTEXITCODE $log
    if ($exitErr) { throw "$w : stage 3 failed: $exitErr" }
    if (-not ((Get-Content $log -Raw) -match "DONE_PAD")) { throw "$w : stage 2b did not report DONE_PAD - see $log" }
    $cover = (Select-String -Path $log -Pattern "coverage before" | Select-Object -Last 1).Line
    $verify = (Select-String -Path $log -Pattern "VERIFY" | Select-Object -Last 1).Line
    Write-Host "  3/5 pad      $($cover -replace '^\[pad\]\s*','')" -ForegroundColor Green
    Write-Host "               $($verify -replace '^\[pad\]\s*','')" -ForegroundColor Green
    $status.pad = ($verify -replace '^\[pad\]\s*VERIFY\s*','')

    # ---- 4. export
    $log = Join-Path $export "$w-4-export.log"
    & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "rig_with_padded.py") -- `
        --rigged $padded --padded $padDir --output $final `
        --fbx $fbx --textures $texDir --object $w *> $log
    $exitErr = Get-BlenderExitError $LASTEXITCODE $log
    if ($exitErr) { throw "$w : stage 4 failed: $exitErr" }
    if (-not (Test-Path $fbx)) { throw "$w : stage 4 produced no output - see $log" }
    if ((Get-Content $log -Raw) -match "no padded texture was applied") { throw "$w : stage 4 applied no padded textures" }
    $wrote = (Select-String -Path $log -Pattern "WROTE" | Select-Object -Last 1).Line
    $swap = (Select-String -Path $log -Pattern "swapped " | Select-Object -Last 1).Line
    Write-Host "  4/5 export   $($swap -replace '^\[rigpad\]\s*','')" -ForegroundColor Green
    Write-Host "               $($wrote -replace '^\[rigpad\]\s*','')" -ForegroundColor Green
    $status.export = ($wrote -replace '^\[rigpad\]\s*WROTE\s*','')

    # The retopo's own counts come from the stage 1 log's `imported '<name>' verts=N polys=N` line, which
    # is read back above. Deliberately NOT re-opened here with a python-expr probe: the log line is the
    # same measurement the stage itself made, and a second read is another thing that can differ.
    $results += [pscustomobject]$status
    Write-Host "  DONE $w" -ForegroundColor Green
}

Write-Host ""
Write-Host "WEAPON PIPELINE COMPLETE" -ForegroundColor Green
$results | Format-Table -AutoSize
