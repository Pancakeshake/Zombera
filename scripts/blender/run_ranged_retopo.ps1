<#
.SYNOPSIS
    Retopologise + UV + bake + pad + export every FIREARM, BOW and EXPLOSIVE from Weapons.blend.

.DESCRIPTION
    The ranged counterpart of run_weapon_retopo.ps1. Same five stages, different object set and a
    SEPARATE output tree.

    WHY A SEPARATE SCRIPT RATHER THAN ADDING -Weapons TO THE MELEE RUNNER. The melee seven are finished
    and their artifacts are live: `artifacts\pipeline\*_500.blend`, `artifacts\export\*_Retopo.fbx` and
    `artifacts\export\textures\<W>\`. This run must not be able to overwrite them. Interleaving the two
    sets through one script with a shared `-Quads` would also silently re-cut the melee if the budget
    were ever changed, which is exactly the kind of side effect that is invisible until it matters.
    Separate script, separate directories, no shared filenames.

    FOUR THINGS CARRIED OVER FROM THE MELEE PIPELINE, each learned the hard way:

    1. `--symmetry none`. Stage 1 defaults to X symmetry. Right for a character, wrong for a weapon: a
       pistol with a slide release on one side, or a bolt handle, folds onto itself.

    2. **A padded-texture directory PER WEAPON.** `pad_baked_textures.py` defaults to
       `<outdir>\padded_textures`; shared, the second weapon's export would read the FIRST weapon's
       PNGs. The names include the object so the failure is a missing-file skip rather than a wrong
       texture, but it still exports unpadded.

    3. **A generous `-Reach`.** It is a cap, not a budget - the stage uses `max(requested, needed)`.
       Measured on the melee set: a character-sized atlas needs ~405 texels but the Pool_Cue needed 924
       and the stage REFUSED at `--reach 512`, costing the whole batch. A rifle's unwrap is sparser
       still, so the cap is set above anything a 1024 atlas can require.

    4. **Stage 1 needs a LIVE GUI HOST.** Quad Remesher's engine reports `HostApp com failed`
       (`FERRCNT0/3`, `ErrNMW` = No Main Window) and writes `progress.txt = -1` under
       `--background`. Only stage 1 runs windowed; stages 2-4 are `--background`.

.PARAMETER Weapons
    Object names as they appear in Weapons.blend. Default: every object in its Guns, Bows and
    Explosives collections - read from the blend, not from the project tree, because the two disagree
    (`Pistol` in the blend is `Glock` under Assets, and `50_Cal_Sniper_Rifle` is `50_Cal`).

.EXAMPLE
    # one weapon end to end, then stop - the smoke test
    powershell -File scripts\blender\run_ranged_retopo.ps1 -Only Pistol -StopAfterFirst

.EXAMPLE
    # the full ranged set, unattended
    powershell -File scripts\blender\run_ranged_retopo.ps1 -KeepRunning
#>
[CmdletBinding()]
param(
    # SEMICOLON-SEPARATED, and a [string] rather than a [string[]]. Both details are load-bearing.
    #
    # MEASURED, two distinct failures with the obvious designs:
    #
    #   1. `[string[]]$Weapons` with `-Weapons Uzi LMG Revolver Shotgun ...` binds the space-separated
    #      tokens to successive POSITIONAL parameters. `Shotgun` landed on `-Quads` and the run died with
    #      "Cannot convert value "Shotgun" to type "System.Int32"".
    #   2. `[string]$Weapons` with `-Weapons Uzi,LMG` ALSO fails: PowerShell splits a comma argument into
    #      an ARRAY during parsing, before binding, so the single-string parameter receives 2 elements and
    #      refuses with "Cannot convert value to type System.String".
    #
    # So the separator must be one PowerShell does not treat specially. Semicolon is not an array
    # separator, so `-Weapons Uzi;LMG;Shotgun` needs no quotes and cannot be swallowed by the next
    # parameter. Commas are still accepted for convenience.
    # Comma/space/semicolon separated weapon names. EMPTY BY DEFAULT ON PURPOSE - see the note below.
    [string]$Weapons = "",
    # Process only these, after the default set is applied. Lets a smoke test run one weapon.
    [string]$Only = "",

    [string]$Master = "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend",

    # Target QUADS, not triangles. 500 quads is ~1000 tris, matching the melee set.
    [int]$Quads = 500,

    # Retopo mode: "exact" or "adaptive".
    #
    # MEASURED, and this is the fix for the weapons that came out mangled. `--exact` forces ONE uniform
    # quad size across the whole model, which is right for a character or a chunky melee weapon and wrong
    # for a firearm: the Uzi's magazine came back as loose shards and the Crossbow's limbs dissolved,
    # because a quad large enough to tile the receiver is far too large to describe a 5 mm sling loop.
    # Adaptive mode lets the quad size vary, spending detail where the silhouette needs it, at the cost of
    # NOT honouring -Quads (the add-on's own note records 5000 -> 12480 polys with the default adaptive
    # size, against 5176 with --exact).
    #
    # A [string] default rather than a [bool] switch so the DEFAULT stays the existing behaviour; a switch
    # would change every future run the moment it was added.
    [string]$Mode = "exact",
    [double]$AdaptiveSize = 50.0,
    [int]$Res = 1024,
    [int]$Reach = 1600,

    [string]$OutDir = "A:\Zombera\artifacts\pipeline_guns",
    [string]$ExportDir = "A:\Zombera\artifacts\export_guns",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe",

    [switch]$SkipExisting,
    [switch]$StopAfterFirst,
    [switch]$KeepRunning,

    # Run ONLY stage 1 (extract + remesh) and stop. The retopo blend plus its .qr.json is all that is
    # needed to read the resulting poly count, and it costs ~40 s instead of the full five-stage run.
    # This exists because `adaptive_size` has NO closed-form relationship to the output poly count - the
    # add-on documents 5000 target -> 12480 polys at the default size 50 and -> 36788 at size 100 - so the
    # size that lands a model near a given budget can only be found by measuring.
    [switch]$RetopoOnly
)

# NOT "Stop": Blender writes DeprecationWarnings to stderr on a healthy run, and PowerShell turns a
# native command's stderr into a terminating error under Stop. Failures are detected explicitly.
$ErrorActionPreference = "Continue"

if (-not (Test-Path $Blender)) { throw "Blender not found: $Blender" }
if (-not (Test-Path $Master))  { throw "Master blend not found: $Master" }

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
#
# THE DEFAULT SET IS BUILT HERE, NOT IN THE param() BLOCK. This is the third design and the first that
# survives being launched as a scheduled/background process.
#
# MEASURED, and the reason the two earlier designs were wrong:
#   `[string[]]` + `-Weapons Uzi LMG Shotgun`  -> tokens bind to successive POSITIONAL parameters, so
#       `Shotgun` landed on `-Quads`: "Cannot convert value "Shotgun" to type "System.Int32"".
#   `[string]`  + `-Weapons Uzi,LMG`           -> PowerShell comma-splits into an ARRAY during parsing,
#       before binding, so the single-string parameter refuses: "Cannot convert value to type System.String".
#   `[string]`  + a `;`-separated DEFAULT      -> works in an interactive shell, but a background
#       `powershell -File` launch intermittently produced a single EMPTY weapon name: the loop ran once
#       with `$w = ""`, wrote `-0-extract.log`, and stage 0 failed with
#       "argument --object: expected one argument" while exit code stayed 0.
#
# A param-block default containing separator characters is re-parsed by the host, which is what made the
# behaviour differ between an interactive call and a spawned one. Keeping the default OUT of param() and
# normalising every accepted separator in one place removes the whole class of problem.
$DefaultWeapons = @(
    "Uzi", "LMG", "Revolver", "Pistol", "Shotgun", "M14", "50_Cal_Sniper_Rifle",
    "Crossbow", "RPG"
)

function Split-List {
    param($Value)
    # Flatten whatever arrives - a string, or an array from a quoted comma list - into one array of
    # non-blank trimmed names. Pipelining a trailing comma yields nothing rather than an empty element.
    @($Value) |
        ForEach-Object { [string]$_ } |
        ForEach-Object { $_ -split "[;,]" } |
        ForEach-Object { $_.Trim() } |
        Where-Object { $_ -ne "" }
}

$RequestedNames = @(Split-List $Weapons)

if ([string]::IsNullOrWhiteSpace($Only)) {
    $OnlyNames = @()
} else {
    $OnlyNames = @(Split-List $Only)
}

if ($OnlyNames.Count -gt 0) { $WeaponList = @($OnlyNames) } else { $WeaponList = @($RequestedNames) }
if ($WeaponList.Count -eq 0) { $WeaponList = @($DefaultWeapons) }

# Guard against an empty or whitespace weapon name reaching a Join-Path. Without this a blank name is not
# an error anywhere downstream - it produces a file called `-0-extract.log` and a stage that reports
# FAILED while the process still exits 0.
#
# DO NOT WRITE THIS AS `$bad = @($WeaponList | Where-Object { ... })` AND THEN TEST `$bad.Count`. MEASURED:
# when nothing matches, the pipeline emits NOTHING and `$null` is assigned - and `@($null)` is a
# ONE-element array, so `.Count -gt 0` is TRUE and the guard rejects a perfectly good list, printing
# "resolved weapon list contains a blank entry: []". Counting the GOOD entries and comparing totals has no
# such trap.
$goodCount = @($WeaponList | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count
if ($goodCount -ne $WeaponList.Count) {
    throw "resolved weapon list contains a blank entry: [$($WeaponList -join '|')]"
}
if ($WeaponList.Count -eq 0) { throw "-Weapons resolved to an empty list" }

# Guard the numeric parameters against the space-separated misbinding described above. PowerShell would
# already have thrown, but this names the actual mistake rather than reporting an int-parse failure.
if ($Quads -lt 4 -or $Quads -gt 200000) {
    throw "-Quads must be a plausible quad count (got $Quads). Remember -Weapons is comma-separated."
}

$scripts = "A:\Zombera\scripts\blender"
New-Item -ItemType Directory -Force -Path $OutDir, $ExportDir | Out-Null

Write-Host ""
Write-Host "RANGED RETOPO - $($WeaponList.Count) weapon(s), target $Quads quads, ${Res}px" -ForegroundColor Cyan
# Naming the resolved list here is deliberate. The bug this banner now prevents was a loop that iterated
# zero times because the default set was assigned to the wrong variable - the run printed a banner and a
# summary table, exited 0, and did no work at all. A count alone did not reveal it; a list does.
Write-Host "  weapons: $($WeaponList -join ', ')"
Write-Host "  master : $Master"
Write-Host "  pipeline: $OutDir"
Write-Host "  export  : $ExportDir"
Write-Host ""

$results = @()
$index = 0

foreach ($w in $WeaponList) {
    $index++
    Write-Host ""
    Write-Host "================ [$index/$($WeaponList.Count)] $w ================" -ForegroundColor Cyan

    $src     = Join-Path $OutDir "${w}_source.blend"
    $retopo  = Join-Path $OutDir "${w}_$Quads.blend"
    $baked   = Join-Path $OutDir "${w}_baked.blend"
    $padded  = Join-Path $OutDir "${w}_padded.blend"
    $final   = Join-Path $OutDir "${w}_final.blend"
    $padDir  = Join-Path $OutDir "padded\$w"
    $fbx     = Join-Path $ExportDir "${w}_Retopo.fbx"
    $texDir  = Join-Path $ExportDir "textures\$w"

    $status = [ordered]@{
        weapon = $w; extract = ""; retopo = ""; bake = ""; pad = ""; export = ""
        polys = 0; tris = 0; ok = $false
    }

    # ---- 0. extract from the master
    if ($SkipExisting -and (Test-Path $src)) {
        Write-Host "  0/5 extract  (skipped, exists)" -ForegroundColor DarkGray
        $status.extract = "skipped"
    } else {
        $log = Join-Path $OutDir "$w-0-extract.log"
        & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "extract-weapon-source.py") -- `
            --blend $Master --object $w --output $src *> $log
        $exitErr = Get-BlenderExitError $LASTEXITCODE $log
        if ($exitErr) {
            Write-Host "  0/5 extract  FAILED: $exitErr" -ForegroundColor Red
            $results += [pscustomobject]$status
            if ($StopAfterFirst) { break } else { continue }
        }
        if (-not (Test-Path $src)) {
            Write-Host "  0/5 extract  FAILED - see $log" -ForegroundColor Red
            $results += [pscustomobject]$status
            if ($StopAfterFirst) { break } else { continue }
        }
        $sizeMb = [math]::Round((Get-Item $src).Length / 1MB, 1)
        $dims = (Select-String -Path $log -Pattern "EXTRACT verts=" | Select-Object -Last 1).Line
        Write-Host "  0/5 extract  -> $sizeMb MB" -ForegroundColor Green
        if ($dims) { Write-Host "               $($dims -replace '^EXTRACT\s*','')" -ForegroundColor DarkGray }
        $status.extract = "$sizeMb MB"
    }

    # ---- 1. retopo (GUI host required - no --background)
    if ($SkipExisting -and (Test-Path $retopo)) {
        Write-Host "  1/5 retopo   (skipped, exists)" -ForegroundColor DarkGray
        $status.retopo = "skipped"
    } else {
        $log = Join-Path $OutDir "$w-1-retopo.log"
        $modeArg = @()
        if ($Mode -ne "adaptive") { $modeArg = @("--exact") }
        Write-Host "  1/5 retopo   launching GUI Blender, mode=$Mode (Quad Remesher needs a live host)..." -ForegroundColor DarkGray
        # `-Wait` is required for `$proc.ExitCode` to be populated: with -PassThru alone it stays null
        # even after an explicit WaitForExit(), which would make a successful run look like a crash.
        $proc = Start-Process -FilePath $Blender -PassThru -Wait -RedirectStandardOutput $log `
            -RedirectStandardError "$log.err" -ArgumentList (@(
            "--factory-startup", "--python-exit-code", "1", "--python", (Join-Path $scripts "quad_remesh_gui_cli.py"), "--",
            "--input", $src, "--object", $w, "--output", $retopo,
            "--quads", "$Quads", "--adaptive", "$AdaptiveSize", "--symmetry", "none", "--keep-source"
        ) + $modeArg)
        $proc.WaitForExit()
        $exitErr = Get-BlenderExitError $proc.ExitCode $log
        if ($exitErr) {
            Write-Host "  1/5 retopo   FAILED: $exitErr" -ForegroundColor Red
            $results += [pscustomobject]$status
            if ($StopAfterFirst) { break } else { continue }
        }

        if (-not (Test-Path $retopo)) {
            Write-Host "  1/5 retopo   FAILED - see $log and $log.err" -ForegroundColor Red
            $tail = Get-Content $log -ErrorAction SilentlyContinue | Select-Object -Last 6
            $tail | ForEach-Object { Write-Host "               $_" -ForegroundColor DarkRed }
            $results += [pscustomobject]$status
            if ($StopAfterFirst) { break } else { continue }
        }
        $doneLine = (Select-String -Path $log -Pattern "DONE phase=" | Select-Object -Last 1).Line
        if ($doneLine -match "ok=False") {
            Write-Host "  1/5 retopo   stage reported failure: $doneLine" -ForegroundColor Red
            $results += [pscustomobject]$status
            if ($StopAfterFirst) { break } else { continue }
        }
        $imported = (Select-String -Path $log -Pattern "imported '" | Select-Object -Last 1).Line
        Write-Host "  1/5 retopo   $($imported -replace '^\[qr-cli\]\s*','')" -ForegroundColor Green
        $status.retopo = ($imported -replace '^\[qr-cli\]\s*imported\s*','')

        # Quad count straight off the stage-1 manifest - the same measurement the stage made.
        $qr = Join-Path $OutDir "$w`_$Quads.qr.json"
        if (Test-Path $qr) {
            $manifest = Get-Content $qr | ConvertFrom-Json
            $status.polys = [int]$manifest.after.polys
            Write-Host "               manifest: $($manifest.before.polys) -> $($manifest.after.polys) polys, symmetry=$($manifest.settings.symmetry)" -ForegroundColor DarkGray
        }
    }

    if ($RetopoOnly) {
        # Only means ONLY: report the poly count stage 1 produced and move on. Relative to -Quads 500, a
        # result near 500 means the budget was reachable; a large overshoot means the remesher could not
        # make quads big enough and the model genuinely needs more.
        Write-Host "  RETOPO-ONLY $w -> $($status.polys) polys (target $Quads, mode $Mode)" -ForegroundColor Yellow
        $status.ok = ($status.polys -gt 0)
        $results += [pscustomobject]$status
        continue
    }

    # ---- 2. UV unwrap + bake
    $log = Join-Path $OutDir "$w-2-bake.log"
    & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "qr_bake_textures.py") -- `
        $retopo $w "${w}_source" $OutDir $Res 16 *> $log
    $exitErr = Get-BlenderExitError $LASTEXITCODE $log
    if ($exitErr) {
        Write-Host "  2/5 bake     FAILED: $exitErr" -ForegroundColor Red
        $results += [pscustomobject]$status
        if ($StopAfterFirst) { break } else { continue }
    }
    if (-not (Test-Path $baked)) {
        Write-Host "  2/5 bake     FAILED (no $baked) - see $log" -ForegroundColor Red
        $results += [pscustomobject]$status
        if ($StopAfterFirst) { break } else { continue }
    }
    if (-not ((Get-Content $log -Raw) -match "DONE_BAKE")) {
        Write-Host "  2/5 bake     did not report DONE_BAKE - see $log" -ForegroundColor Red
        $results += [pscustomobject]$status
        if ($StopAfterFirst) { break } else { continue }
    }
    $chans = (Select-String -Path $log -Pattern "BAKED_CHANNELS" | Select-Object -Last 1).Line
    Write-Host "  2/5 bake     $($chans -replace '^BAKED_CHANNELS\s*','')" -ForegroundColor Green
    $status.bake = ($chans -replace '^BAKED_CHANNELS\s*','')

    # ---- 3. pad (per-weapon directory)
    $log = Join-Path $OutDir "$w-3-pad.log"
    & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "pad_baked_textures.py") -- `
        --mesh $baked --output $padded --object $w --reach $Reach --padded-dir $padDir *> $log
    $exitErr = Get-BlenderExitError $LASTEXITCODE $log
    if ($exitErr) {
        Write-Host "  3/5 pad      FAILED: $exitErr" -ForegroundColor Red
        $results += [pscustomobject]$status
        if ($StopAfterFirst) { break } else { continue }
    }
    if (-not ((Get-Content $log -Raw) -match "DONE_PAD")) {
        Write-Host "  3/5 pad      did not report DONE_PAD - see $log" -ForegroundColor Red
        $tail = Get-Content $log -ErrorAction SilentlyContinue | Select-Object -Last 4
        $tail | ForEach-Object { Write-Host "               $_" -ForegroundColor DarkRed }
        $results += [pscustomobject]$status
        if ($StopAfterFirst) { break } else { continue }
    }
    $cover  = (Select-String -Path $log -Pattern "coverage before" | Select-Object -Last 1).Line
    $verify = (Select-String -Path $log -Pattern "VERIFY"          | Select-Object -Last 1).Line
    Write-Host "  3/5 pad      $($cover  -replace '^\[pad\]\s*','')" -ForegroundColor Green
    Write-Host "               $($verify -replace '^\[pad\]\s*','')" -ForegroundColor Green
    $status.pad = ($verify -replace '^\[pad\]\s*VERIFY\s*','')

    # ---- 4. export
    $log = Join-Path $ExportDir "$w-4-export.log"
    & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $scripts "rig_with_padded.py") -- `
        --rigged $padded --padded $padDir --output $final `
        --fbx $fbx --textures $texDir --object $w *> $log
    $exitErr = Get-BlenderExitError $LASTEXITCODE $log
    if ($exitErr) {
        Write-Host "  4/5 export   FAILED: $exitErr" -ForegroundColor Red
        $results += [pscustomobject]$status
        if ($StopAfterFirst) { break } else { continue }
    }
    if (-not (Test-Path $fbx)) {
        Write-Host "  4/5 export   FAILED - see $log" -ForegroundColor Red
        $results += [pscustomobject]$status
        if ($StopAfterFirst) { break } else { continue }
    }
    if ((Get-Content $log -Raw) -match "no padded texture was applied") {
        Write-Host "  4/5 export   applied NO padded textures - see $log" -ForegroundColor Red
        $results += [pscustomobject]$status
        if ($StopAfterFirst) { break } else { continue }
    }
    $swap = (Select-String -Path $log -Pattern "swapped " | Select-Object -Last 1).Line
    $wrote = (Select-String -Path $log -Pattern "WROTE"   | Select-Object -Last 1).Line
    Write-Host "  4/5 export   $($swap  -replace '^\[rigpad\]\s*','')" -ForegroundColor Green
    Write-Host "               $($wrote -replace '^\[rigpad\]\s*','')" -ForegroundColor Green
    $status.export = ($wrote -replace '^\[rigpad\]\s*WROTE\s*','')
    $status.ok = $true

    $results += [pscustomobject]$status
    Write-Host "  DONE $w" -ForegroundColor Green

    if ($StopAfterFirst) {
        Write-Host "`n-StopAfterFirst: stopping after $w." -ForegroundColor Yellow
        break
    }
}

Write-Host ""
Write-Host "RANGED PIPELINE COMPLETE" -ForegroundColor Green
$results | Format-Table -AutoSize

$failed = @($results | Where-Object { -not $_.ok })
if ($failed.Count -gt 0) {
    $names = ($failed | ForEach-Object { $_.weapon }) -join ', '
    Write-Host "FAILED: $names" -ForegroundColor Red
    # Exit non-zero. MEASURED: a run where the very first stage failed still ended with exit code 0 and
    # the line "RANGED PIPELINE COMPLETE", because the failure path `continue`d the loop instead of
    # recording a non-zero status. A caller that checks only the exit code would have called that run a
    # success. The summary line above still prints, but the status now agrees with it.
    if (-not $KeepRunning) { exit 2 }
}

# The GUI windows stage 1 opens are short-lived and self-closing, but say so in case one lingers.
if (-not $KeepRunning) {
    Write-Host "`nDone. Stage 1's Blender windows close themselves." -ForegroundColor DarkGray
}
