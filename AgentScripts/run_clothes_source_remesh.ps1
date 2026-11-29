<#
.SYNOPSIS
    Run the established Quad Remesher -> re-UV -> bake -> pad chain over a set of source garments
    pulled out of the master .blend.

.DESCRIPTION
    This is `run_clothes_retopo.ps1` decoupled from `D:\Downloads\Clothes.blend`: the garments now live
    in a `Clothes Source` collection inside `Master_with_UMA.blend`, and that file is 305 MB of
    hand-organised content. Each garment is EXTRACTED to its own small working file before anything
    touches it, so no stage ever opens the master for writing.

    Per garment:

        extract -> 1 remesh (Quad Remesher) -> 2 re-UV + bake -> 2b gain + pad -> proof render

    STAGE 1 NEEDS A LIVE GUI HOST AND NETWORK. The Quad Remesher engine reports
    `Cannot connect to internet. Working in TRIAL mode requires an internet connection.` when the
    licence check cannot reach the network, and `HostApp com failed` without a live Blender window.
    It is therefore launched with Start-Process and no `--background`. Everything after it is pure
    headless CPU work.

    A garment that fails is recorded and the loop moves on - one bad source must not cost the batch.

.PARAMETER Garments
    Object names as they appear in the master's `Clothes Source` collection.

.PARAMETER Quads
    Stage 1 target quad count, used with --exact.

.EXAMPLE
    powershell -File AgentScripts\run_clothes_source_remesh.ps1 -Quads 500
#>
[CmdletBinding()]
param(
    [string[]]$Garments = @("Backpack", "Camo_boots", "Camo_Hat", "Camo_Pants", "White_Shirt"),
    [int]$Quads = 500,
    [string]$Source = "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend",
    [string]$Root = "A:\Zombera\pants-remesh",
    [string[]]$Stages = @("extract", "1", "2", "2b", "verify", "proof"),
    # CLOSE THE SOURCE'S HOLES before it is remeshed, into a SEPARATE `<name>_clean.blend`. The bake keeps reading
    # the original extraction, because it transfers colour through the source's own UVs. Needed for a ripped
    # import: the police shirt measured 209 open boundary edges, which is why it had no hem to solve and black
    # smudges in its baked atlas. See AgentScripts/clean_source_mesh.py.
    [switch]$Clean,
    [double]$Weld = 0.0002,
    # WHAT THE CLEAN FILLS, as `Name=all` / `Name=rips` pairs. `all` runs the old fill-every-hole clean (a ripped
    # import, whose build-218 behaviour must be kept); `rips` fills only loops that measure as rips, so a
    # garment whose openings are authored keeps them. A garment not named here is not cleaned.
    [string]$CleanMode = "",
    # WHICH OPENINGS THIS GARMENT MUST KEEP, as `Name=kind` pairs (`shirt`, `singlet`, `legwear`, `none`).
    # `clean_source_mesh.py` fills only loops that measure as RIPs and leaves every other loop open, and the
    # kind tells it which openings to name in `SOURCE_OPENINGS`. Passed per garment because one poly-budget
    # group can hold shirts and trousers.
    [string]$Openings = "",
    # PAIRS THAT MUST BE REMESHED ONE HALF AT A TIME, as a comma list. Measured 2026-10-26 on Surgical_Gloves:
    # its two hand islands are 2.49 mm apart at centre X and Quad Remesher at 1000 turned them into ONE 751-vert
    # island spanning both sides, so the fit put the pair on one hand. A row opts in with `remesh_split="x"`;
    # `AgentScripts/remesh_pair_halves.py` splits at centre X, remeshes each half (half the budget, symmetry
    # none), joins them and keeps `<Item>_source` for the single bake. A name not listed here is untouched.
    [string]$SplitPairs = "",
    # Metres of NEW SLEEVE to grow down each arm, in the source's own frame. A short-sleeve garment has no sleeve
    # edge to re-place and no length knob that reaches the arms, so the sleeve is generated (AgentScripts/
    # extend_sleeves.py) on the cleaned copy - after the holes are closed, because the sweep needs a closed cuff.
    [double]$SleeveReach = 0.0,
    # WHICH garments may have sleeves grown, because the sweep is blind and the run is grouped by poly budget.
    # Measured the hard way: with the reach applied to a whole 1000-quad group, the TROUSERS grew "sleeves" off
    # their waistband and the CAP grew a bar through its own brim, and the remesher then produced 3,014-vertex
    # trousers full of holes. A garment name that is not listed is left exactly as it was.
    [string]$SleeveGarments = "",
    # Read the remesh input from work\<garment>_density.blend instead of work\<garment>_source.blend, and
    # let that file's vertex-colour attribute vary the local quad density. Paint it with
    # scripts/complete-asset/density_paint.py first. Measured on the SWAT armour: painting only the collar
    # at 4x took it from 78 faces to 608 for +194 faces on the whole garment, with the shell untouched.
    [switch]$DensityMap,
    # PER-ROW OPT-INS for the two measured texture fixes (comma lists of garment names).
    #   StripFins      collapses remesh fins after the unwrap and before the bake. Measured on the 11 fitted
    #                  controls: 0 faces on eight, 3 on Police_Shirt, 4 on Denim_Jacket, and 4 on
    #                  Fur_Rimmed_Jacket whose collapse consumed a 7-vertex 8.96 mm rim (the openings guard
    #                  refuses). Opt-in, not default; proven rows: Button_Up_Shirt, Denim_Shorts, Gym_Shorts.
    #   BasecolorGuard refills basecolor texels whose cage ray misses / is back-facing / lands >3 mm from the
    #                  nearest source point. Measured on Hi_Vis_Pants (5.7% bad hits, cleaner after) and
    #                  Brown_Cowboy_Boots (30.6%, but the refill smeared a pale patch and was rejected).
    [string]$StripFins = "",
    [string]$BasecolorGuard = "",
    # STAGE 1 ENGINE. `qr` is the existing Quad Remesher path, unchanged, and the fallback. `quadriflow`
    # runs Blender's own operator under --background (no GUI window, no Exoside engine), with the same
    # arguments and the same output layout, so stages 2/2b/verify read it unchanged.
    [ValidateSet("qr", "quadriflow", "headless")]
    # A13 (Cody 2026-11-29 "Yes, make it default"): `headless` is the default. It runs the garment's class preset
    # (scripts/blender/headless_garment.py) and falls back to `qr` for a class with no preset (jackets, helmets).
    # Pass -Engine qr to force the old Quad Remesher route for every garment.
    [string]$Engine = "headless",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
)

# A COMMA-JOINED STAGE LIST ARRIVES AS ONE STRING under `powershell -File` (and from `pipeline.py`, which passes
# "-Stages" "extract,1,2,2b,verify" to protect the commas). `-contains "extract"` then matches nothing and EVERY
# stage is skipped - the script prints its header, prints each garment name, and reports remesh=False with no
# extract log at all. That is what a first real retopo of a new garment hit: the source step had never run through
# this path. Normalising here fixes every caller instead of asking each one to know the trap.
$Stages = @($Stages | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

# THE SAME TRAP BITES `-Garments`, AND IT COST A RUN. `pipeline.py` groups the items by poly budget and passes
# them as one comma-joined argument, so two pieces that share a budget arrive as the single name
# "Police_Shirt,Police_Pants" - the loop then runs ONCE, the extract reports
# `object 'Police_Shirt,Police_Pants' not found`, and the run dies at the bake gate with both items missing
# while the third (which had its own budget) succeeded. Measured on build 218. Every previous source run was
# affected too; it was invisible only because those runs happened to pass one garment at a time.
$Garments = @($Garments | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

# NOT "Stop": Blender writes DeprecationWarnings to stderr on a healthy run, and PowerShell turns a
# native command's stderr into a terminating error. Failures are detected explicitly, by exit status
# and by the expected output existing.
$ErrorActionPreference = "Continue"

$work = Join-Path $Root "work"
$bake = Join-Path $Root "bake-q$Quads"
$tex = Join-Path $Root "textures-q$Quads"
$proof = Join-Path $Root "final-proof-q$Quads"
# Relative to this script, so a worktree runs its own copies (on live this is still A:\Zombera).
$scripts = Join-Path (Split-Path -Parent $PSScriptRoot) "scripts\blender"
$agent = $PSScriptRoot
$summary = New-Object System.Collections.Generic.List[string]

foreach ($d in @($work, $bake, $tex, $proof)) {
    if (-not (Test-Path $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
}

function Say($text) {
    Write-Host $text
    $script:summary.Add($text)
}

function Log-Tail($path, $pattern, $count = 6) {
    if (-not (Test-Path $path)) { return @() }
    return @(Select-String -Path $path -Pattern $pattern -ErrorAction SilentlyContinue |
             Select-Object -Last $count | ForEach-Object { $_.Line.Trim() })
}

if (-not (Test-Path $Blender)) { throw "Blender not found: $Blender" }
if (-not (Test-Path $Source)) { throw "master blend not found: $Source" }

# --------------------------------------------------------------------------- extract

function Invoke-Extract($g) {
    $out = Join-Path $work "${g}_source.blend"
    $log = Join-Path $work "0-extract-$g.log"
    & $Blender --background --factory-startup --python (Join-Path $scripts "extract-weapon-source.py") -- `
        --blend $Source --object $g --rename-to $g --output $out *> $log
    if (-not (Test-Path $out)) {
        Say "  [$g] EXTRACT FAILED"
        Log-Tail $log "EXTRACT|Error|Traceback" 5 | ForEach-Object { Say "      $_" }
        return $false
    }
    Log-Tail $log "EXTRACT verts=|EXTRACT material" 4 | ForEach-Object { Say "      $_" }
    # WHICH MODE THIS GARMENT ASKS FOR. A group can hold a ripped import (`all`) beside an authored source
    # (`rips`), so the mode is looked up by name; a garment the list does not name is not cleaned at all.
    # The local name is NOT `$cleanMode`: PowerShell variables are case-insensitive, so that would overwrite the
    # `$CleanMode` parameter and make every garment look unnamed (measured on build 223, which skipped the clean).
    $fillMode = "rips"
    $cleanThis = [bool]$Clean
    if ($Clean -and $CleanMode) {
        $cleanThis = $false
        foreach ($pair in @($CleanMode -split ",")) {
            $kv = @($pair -split "=", 2)
            if ($kv.Count -eq 2 -and $kv[0].Trim() -eq $g) { $fillMode = $kv[1].Trim(); $cleanThis = $true }
        }
    }
    if ($cleanThis) {
        $clean = Join-Path $work "${g}_clean.blend"
        $clog = Join-Path $work "0-clean-$g.log"
        $kind = "none"
        if ($Openings) {
            foreach ($pair in @($Openings -split ",")) {
                $kv = @($pair -split "=", 2)
                if ($kv.Count -eq 2 -and $kv[0].Trim() -eq $g) { $kind = $kv[1].Trim() }
            }
        }
        & $Blender --background --factory-startup --python (Join-Path $agent "clean_source_mesh.py") -- `
            --blend $out --object $g --output $clean --weld $Weld --openings $kind --mode $fillMode *> $clog
        if (Test-Path $clean) {
            Log-Tail $clog "SOURCE_OPENINGS\||CLEAN\|" 6 | ForEach-Object { Say "      $_" }
        } else {
            Say "  [$g] CLEAN FAILED - the remesh will read the raw extraction"
            Log-Tail $clog "CLEAN|Error|Traceback" 5 | ForEach-Object { Say "      $_" }
        }
        $sleeveList = @($SleeveGarments | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } |
                        Where-Object { $_ })
        if ($SleeveReach -gt 0 -and ($sleeveList -contains $g) -and (Test-Path $clean)) {
            $slog = Join-Path $work "0-sleeve-$g.log"
            & $Blender --background --factory-startup --python (Join-Path $agent "extend_sleeves.py") -- `
                --blend $clean --object $g --output $clean --reach $SleeveReach *> $slog
            Log-Tail $slog "SLEEVE\|" 4 | ForEach-Object { Say "      $_" }
        }
    }
    return $true
}

# --------------------------------------------------------------------------- stage 1

function Invoke-Remesh($g) {
    $src = Join-Path $work "${g}_source.blend"
    # THE CLEANED COPY WINS WHEN IT EXISTS: it is the same garment with its holes closed, which is what the
    # remesher and everything downstream (hem solve, bake coverage) actually needs.
    $clean = Join-Path $work "${g}_clean.blend"
    if ($Clean -and (Test-Path $clean)) { $src = $clean }
    $out = Join-Path $work "${g}_$Quads.blend"
    $log = Join-Path $work "1-retopo-$g.log"
    $extra = @()

    if ($DensityMap) {
        $painted = Join-Path $work "${g}_density.blend"
        if (Test-Path $painted) {
            $src = $painted
            $extra += "--use-vertex-color"
        } else {
            Say "  [$g] SKIP density map - no $painted (paint it with density_paint.py first)"
            return $false
        }
    }

    if (-not (Test-Path $src)) {
        Say "  [$g] SKIP remesh - no extracted source (run -Stages extract)"
        return $false
    }
    if (Test-Path $out) { Remove-Item $out -Force }

    # STAGE 1 ENGINE SELECTION. QR keeps the original Start-Process call byte-for-byte. QuadriFlow is Blender's
    # own operator, so it needs no GUI host: one `&` call under --background, same args, same output.
    # A13: headless runs the garment's class preset in one call; exit 3 = no preset, so this garment takes QR.
    $engineFor = $Engine
    if ($Engine -eq "headless") {
        & python (Join-Path $scripts "headless_garment.py") --garment $g --input $src --output $out `
            --work (Join-Path $work "headless-$g") --blender $Blender --fit-master $Source *> $log
        $engineFor = if ($LASTEXITCODE -eq 3) { "qr" } else { "done" }
        if ($engineFor -eq "qr") { Say "  [$g] no headless preset for this garment's class - QR fallback" }
    }
    $remeshScript = if ($engineFor -eq "quadriflow") {
        Join-Path $scripts "quadriflow_remesh_cli.py"
    } else {
        Join-Path $scripts "quad_remesh_gui_cli.py"
    }
    # A PAIR THAT FUSES IS REMESHED AS TWO HALVES. The driver runs the two GUI remeshes SEQUENTIALLY (concurrent
    # runs share the engine's temp FBX and corrupt each other), then joins them and adds the authored source back
    # so the one bake still has `<Item>_source` to sample. The branch exists only for a named row; every other
    # garment takes the same Start-Process call, with the same arguments, as before.
    $splitList = @($SplitPairs | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } |
                   Where-Object { $_ })
    if ($engineFor -eq "done") {
        # headless_garment.py already wrote $out (or failed, which the check below reports)
    } elseif ($splitList -contains $g) {
        $halfQuads = [int][math]::Round($Quads / 2.0)
        Say "      [$g] PAIR-SPLIT remesh: 2 halves at $halfQuads quads each"
        & python (Join-Path $agent "remesh_pair_halves.py") --input $src --object $g --output $out `
            --quads $Quads --blender $Blender --remesh $remeshScript `
            --temp (Join-Path $work "${g}_halves") *> $log
    } elseif ($engineFor -eq "quadriflow") {
        & $Blender --background --factory-startup --python $remeshScript -- `
            --input $src --object $g --output $out `
            --quads "$Quads" --exact --symmetry "X" --keep-source --timeout "900" @extra *> $log
    } else {
        # GUI host: the engine needs a live Blender window, so this cannot use &.
        $argList = @(
            "--factory-startup", "--python", $remeshScript, "--",
            "--input", $src, "--object", $g, "--output", $out,
            "--quads", "$Quads", "--exact", "--symmetry", "X", "--keep-source", "--timeout", "900") + $extra
        $p = Start-Process -FilePath $Blender -PassThru -RedirectStandardOutput $log `
            -RedirectStandardError "$log.err" -ArgumentList $argList
        $null = $p.WaitForExit(1200000)
    }

    if (-not (Test-Path $out)) {
        Say "  [$g] REMESH FAILED - no output"
        Log-Tail $log "QF_FAILED|engine error|ProgressValueFloat|DONE phase|Error" 4 | ForEach-Object { Say "      $_" }
        return $false
    }
    Log-Tail $log "QF_DONE|imported '|DONE phase" 2 | ForEach-Object { Say "      $_" }
    return $true
}

# --------------------------------------------------------------------------- stage 2

function Invoke-Bake($g) {
    $retopo = Join-Path $work "${g}_$Quads.blend"
    $baked = Join-Path $bake "${g}_baked.blend"
    $log = Join-Path $work "2-bake-$g.log"

    if (-not (Test-Path $retopo)) {
        Say "  [$g] SKIP bake - no remesh output"
        return $false
    }
    # Opt in only the named rows. The bake defaults both steps OFF; the env var is read per bake process.
    $stripList = @($StripFins | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $guardList = @($BasecolorGuard | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $env:QR_STRIP_FINS = if ($stripList -contains $g) { "on" } else { "off" }
    $env:QR_BASECOLOR_GUARD = if ($guardList -contains $g) { "on" } else { "off" }
    # Headless presets reshape on purpose (straight glove fingers, rebuilt cap brim), so the box-size proxy would refuse
    # them: measure the real surface gap instead. 20 mm median: Surgical_Gloves measured 14.3 mm, a wrong frame is 100s.
    $fit = if ($Engine -eq "headless" -and (Test-Path (Join-Path $work "headless-$g"))) { @("--fit-tolerance", "0.020") } else { @() }
    & $Blender --background --factory-startup --python (Join-Path $scripts "qr_bake_textures.py") -- `
        $retopo $g "${g}_source" $bake 2048 16 @fit *> $log

    if (-not (Test-Path $baked)) {
        Say "  [$g] BAKE FAILED - no output"
        Log-Tail $log "not co-located|mesh sizes differ|Traceback|Error" 6 | ForEach-Object { Say "      $_" }
        return $false
    }
    if (-not ((Get-Content $log -Raw) -match "DONE_BAKE")) {
        Say "  [$g] BAKE did not report DONE_BAKE"
        Log-Tail $log "Traceback|Error" 6 | ForEach-Object { Say "      $_" }
        return $false
    }
    Log-Tail $log "CENTRE_DELTA|SMART_PROJECT|BAKED_CHANNELS|SKIP " 5 | ForEach-Object { Say "      $_" }
    return $true
}

# --------------------------------------------------------------------------- stage 2b

function Invoke-Pad($g) {
    $baked = Join-Path $bake "${g}_baked.blend"
    $padOut = Join-Path $work "${g}_${Quads}_padded.blend"
    $atlas = Join-Path $bake "${g}_basecolor_2048.png"
    $gainJson = Join-Path $work "${g}_albedo_gain.json"
    $gainLog = Join-Path $work "2b0-gain-$g.log"
    $padLog = Join-Path $work "2b-pad-$g.log"

    if (-not (Test-Path $baked)) {
        Say "  [$g] SKIP padding - no baked blend"
        return $false
    }

    # Measured per asset, never hard-coded: a textured bake can land well below the source's
    # brightness, and applying the correction BEFORE the flood fill stops the padding inheriting a
    # dark halo from it.
    $gain = 1.0
    & $Blender --background --factory-startup --python (Join-Path $scripts "measure_albedo_gain.py") -- `
        --blend $baked --target $g --source "${g}_source" --atlas $atlas --report $gainJson *> $gainLog
    if ((Test-Path $gainJson) -and ((Get-Content $gainJson -Raw) -match '"gain"')) {
        $gain = [double]((Get-Content $gainJson -Raw | ConvertFrom-Json).gain)
        Log-Tail $gainLog "brightness ratio|gain to apply" 2 | ForEach-Object { Say "      $_" }
    } else {
        Say "      [$g] WARNING: gain unmeasurable; padding at 1.0"
    }

    # `reach` is a CAP, not a budget - the script uses max(requested, needed), so a generous value can
    # only stop it refusing.
    & $Blender --background --factory-startup --python (Join-Path $scripts "pad_baked_textures.py") -- `
        --mesh $baked --output $padOut --object $g --reach 1600 --gain $gain --padded-dir $tex *> $padLog

    if ((Get-Content $padLog -Raw) -match "padding reach too small") {
        Say "  [$g] PAD refused - reach too small"
        Log-Tail $padLog "reach" 4 | ForEach-Object { Say "      $_" }
        return $false
    }
    Log-Tail $padLog "coverage before|empty-reach needed|VERIFY|DONE_PAD|NO ISLANDS" 6 |
        ForEach-Object { Say "      $_" }
    return (Test-Path $padOut)
}

# --------------------------------------------------------------------------- verify + proof

function Invoke-Verify($g) {
    $padOut = Join-Path $work "${g}_${Quads}_padded.blend"
    $log = Join-Path $work "3-verify-$g.log"
    if (-not (Test-Path $padOut)) { Say "  [$g] SKIP verify - no padded blend"; return $false }
    $pngs = @("basecolor", "normal", "roughness", "metallic" | ForEach-Object { Join-Path $tex "${g}_${_}_2048.png" })
    & $Blender --background --factory-startup --python (Join-Path $agent "verify_pants_result.py") -- `
        $padOut $g @pngs *> $log
    Log-Tail $log "GEOM\||DISK_ATLASES|  ${g}|MISSING" 8 | ForEach-Object { Say "      $_" }
    return ((Get-Content $log -Raw) -match "VERIFY_DONE")
}

function Invoke-Proof($g) {
    $src = Join-Path $work "${g}_source.blend"
    $bakeSrc = Join-Path $work "headless-$g\bake-source.blend"  # gloves bake from the fitted glove, not the extraction
    if (Test-Path $bakeSrc) { $src = $bakeSrc }
    $padOut = Join-Path $work "${g}_${Quads}_padded.blend"
    $outDir = Join-Path $proof $g
    $log = Join-Path $work "4-render-$g.log"
    if (-not (Test-Path $src) -or -not (Test-Path $padOut)) {
        Say "  [$g] SKIP proof - missing source or padded blend"
        return $false
    }
    & $Blender --background --factory-startup --python (Join-Path $scripts "render-retopo-compare.py") -- `
        --source $src --source-object $g --retopo $padOut --retopo-object $g --out $outDir --res 900 *> $log
    $count = (Get-ChildItem $outDir -Filter *.png -ErrorAction SilentlyContinue | Measure-Object).Count
    Say "      [$g] proof renders: $count (expected 12)"
    return ($count -ge 12)
}

# --------------------------------------------------------------------------- run

Say "=== clothes source remesh: quads=$Quads garments=$($Garments -join ',') ==="
Say "    source: $Source"
if ($Engine -eq "quadriflow") { Say "    stage 1: QuadriFlow (headless, no GUI window)" }
if ($Engine -eq "headless") { Say "    stage 1: headless_garment.py class presets, QR for classes without one (no GUI window)" }

foreach ($g in $Garments) {
    Say "--- $g"
    $ok = $true
    if ($Stages -contains "extract") { $ok = Invoke-Extract $g }
    if ($ok -and $Stages -contains "1") { $ok = Invoke-Remesh $g }
    if ($ok -and $Stages -contains "2") { $ok = Invoke-Bake $g }
    if ($ok -and $Stages -contains "2b") { $null = Invoke-Pad $g }
    if ($Stages -contains "verify") { $null = Invoke-Verify $g }
    if ($Stages -contains "proof") { $null = Invoke-Proof $g }
}

Say "=== summary ==="
foreach ($g in $Garments) {
    $retopo = Join-Path $work "${g}_$Quads.blend"
    $baked = Join-Path $bake "${g}_baked.blend"
    $padded = Join-Path $work "${g}_${Quads}_padded.blend"
    $renders = (Get-ChildItem (Join-Path $proof $g) -Filter *.png -ErrorAction SilentlyContinue | Measure-Object).Count
    Say ("  {0,-12} remesh={1,-6} baked={2,-6} padded={3,-6} proofs={4}" -f $g,
        (Test-Path $retopo), (Test-Path $baked), (Test-Path $padded), $renders)
}
$summary | Set-Content (Join-Path $Root "last-batch.txt")
Say "DONE_CLOTHES_SOURCE_REMESH"
