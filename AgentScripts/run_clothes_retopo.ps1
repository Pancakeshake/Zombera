<#
.SYNOPSIS
    Retopo + re-UV the clothes section of D:\Downloads\Clothes.blend.

.DESCRIPTION
    Four garments (BackPack, Camo_Hat, Camo_pants, Shirt) through the established Blender retopo
    pipeline documented in docs/zombie-retopo-pipeline.md:

        extract -> 1 retopologise -> 2 UV+bake -> 2b gain+pad -> assemble

    STAGE 1 IS THE ONLY STAGE THAT NEEDS TO RUN OUTSIDE THE DSH FILE SANDBOX. The Quad Remesher engine
    is in TRIAL mode and performs an HTTPS licence check through Windows schannel, which cannot acquire
    TLS credentials inside the sandbox (curl: schannel AcquireCredentialsHandle failed,
    SEC_E_NO_CREDENTIALS 0x8009030E). This is confinement, not the network: Blender's own bundled
    OpenSSL, launched from the same sandboxed shell, returns HTTP 200 from exoside.com. Stages 2, 2b and
    the assembly are pure headless CPU work with no network and run sandboxed.

    Stage 1 also needs a LIVE GUI HOST (the engine reports ERR:FERRCNT3 without one), so it is launched
    with Start-Process rather than &.

    Every stage verifies itself, and the reach/refusal behaviour is the pipeline's own:
      * stage 2 asserts the target and source are co-located before baking;
      * stage 2b MEASURES the albedo gain rather than hard-coding it, and refuses to under-pad unless
        --allow-partial-pad is passed;
      * the assembler reports each object's quad %, UV layers, wired PBR sockets, and - critically - the
        p05/black% of every packed atlas, because the padding swap can silently ship unpadded pixels.

.PARAMETER Stage
    extract | 1 | 2 | 2b | assemble | all      (default: all)

.PARAMETER Garments
    Which garments to process. Default: the whole clothes section.

.PARAMETER Quads
    Stage 1 target quad count, used with --exact.

.EXAMPLE
    powershell -File AgentScripts\run_clothes_retopo.ps1 -Stage all
#>
[CmdletBinding()]
param(
    [string]$Stage = "all",
    [string[]]$Garments = @("BackPack", "Camo_Hat", "Camo_pants", "Shirt"),
    [int]$Quads = 1000,
    [string]$Source = "D:\Downloads\Clothes.blend",
    [string]$Root = "A:\Zombera\artifacts\clothes-retopo",
    # The padded atlases are the shipped textures, so they are written straight to the export location
    # rather than to a build directory and copied afterwards - one copy, no drift.
    [string]$Textures = "A:\Zombera\artifacts\export\clothes\textures",
    [string]$Deliverable = "A:\Zombera\artifacts\pipeline\Clothes_Retopo.blend",
    [string]$Collection = "Retopo_Clothes",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
)

# Blender writes DeprecationWarnings to stderr on a healthy run; under "Stop" PowerShell turns a native
# command's stderr into a terminating error and the driver aborts on a warning. Failures are detected
# explicitly instead, by exit status and by the output file existing.
$ErrorActionPreference = "Continue"

$work = Join-Path $Root "work"
$bake = Join-Path $Root "bake"
$scripts = "A:\Zombera\scripts\blender"
$summary = New-Object System.Collections.Generic.List[string]

function Say($text) {
    Write-Host $text
    $script:summary.Add($text)
}

function Log-Tail($path, $pattern, $count = 8) {
    if (-not (Test-Path $path)) { return @() }
    return @(Select-String -Path $path -Pattern $pattern -ErrorAction SilentlyContinue |
             Select-Object -Last $count | ForEach-Object { $_.Line.Trim() })
}

foreach ($d in @($work, $bake, $Textures, (Split-Path -Parent $Deliverable))) {
    if (-not (Test-Path $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
}

if (-not (Test-Path $Blender)) { throw "Blender not found: $Blender" }
if (-not (Test-Path $Source)) { throw "Source blend not found: $Source" }

# --------------------------------------------------------------------------- extract

function Invoke-Extract($g) {
    # One object per working file. `qremesher.remesh()` refuses unless exactly one object is selected, and
    # a file assembled by DELETING the others produced an object that could not be selected at all - so
    # this appends into an empty scene, which never removes an object and cannot reach that state.
    $out = Join-Path $work "${g}_source.blend"
    $log = Join-Path $work "0-extract-$g.log"
    & $Blender --background --factory-startup --python (Join-Path $scripts "extract-weapon-source.py") -- `
        --blend $Source --object $g --output $out *> $log
    if (-not (Test-Path $out)) {
        Say "  [$g] EXTRACT FAILED"
        Log-Tail $log "EXTRACT|Error" 4 | ForEach-Object { Say "      $_" }
        return $false
    }
    Log-Tail $log "selectable=" 1 | ForEach-Object { Say "      $_" }
    return $true
}

# --------------------------------------------------------------------------- stage 1

function Invoke-Stage1($g) {
    $src = Join-Path $work "${g}_source.blend"
    $out = Join-Path $work "${g}_$Quads.blend"
    $log = Join-Path $work "1-retopo-$g.log"

    if (-not (Test-Path $src)) {
        Say "  [$g] SKIP - no extracted source at $src (run -Stage extract)"
        return $false
    }

    # GUI host, so it cannot be run with &. Start-Process also gives a real exit code.
    $p = Start-Process -FilePath $Blender -PassThru -RedirectStandardOutput $log `
        -RedirectStandardError "$log.err" -ArgumentList @(
        "--factory-startup", "--python", (Join-Path $scripts "quad_remesh_gui_cli.py"), "--",
        "--input", $src, "--object", $g, "--output", $out,
        "--quads", "$Quads", "--exact", "--symmetry", "X", "--keep-source")
    $null = $p.WaitForExit(1800000)

    if (-not (Test-Path $out)) {
        Say "  [$g] STAGE 1 FAILED - no output"
        Log-Tail $log "engine error|DONE phase|Error" 4 | ForEach-Object { Say "      $_" }
        return $false
    }
    if ((Get-Content $log -Raw) -match "DONE phase=\S+ ok=False") {
        Say "  [$g] STAGE 1 reported failure"
        Log-Tail $log "engine error|DONE phase" 4 | ForEach-Object { Say "      $_" }
        return $false
    }
    Log-Tail $log "imported '|DONE phase" 2 | ForEach-Object { Say "      $_" }
    return $true
}

# --------------------------------------------------------------------------- stage 2

function Invoke-Stage2($g) {
    $retopo = Join-Path $work "${g}_$Quads.blend"
    # qr_bake_textures.py writes <target>_baked.blend into its OUTDIR argument, not beside its input.
    $baked = Join-Path $bake "${g}_baked.blend"
    $log = Join-Path $work "2-bake-$g.log"

    & $Blender --background --factory-startup --python (Join-Path $scripts "qr_bake_textures.py") -- `
        $retopo $g "${g}_source" $bake 2048 16 *> $log

    if (-not (Test-Path $baked)) {
        Say "  [$g] STAGE 2 FAILED - no output"
        Log-Tail $log "Error|Traceback|no " 6 | ForEach-Object { Say "      $_" }
        return $false
    }
    if (-not ((Get-Content $log -Raw) -match "DONE_BAKE")) {
        Say "  [$g] STAGE 2 did not report DONE_BAKE"
        Log-Tail $log "Error|Traceback" 6 | ForEach-Object { Say "      $_" }
        return $false
    }
    Log-Tail $log "SMART_PROJECT|BAKED_CHANNELS|REBUILT_MATERIAL" 3 | ForEach-Object { Say "      $_" }
    return $true
}

# --------------------------------------------------------------------------- stage 2b

function Invoke-Stage2b($g) {
    $baked = Join-Path $bake "${g}_baked.blend"
    $padOut = Join-Path $work "${g}_padded.blend"
    $atlas = Join-Path $bake "${g}_basecolor_2048.png"
    $gainJson = Join-Path $work "${g}_albedo_gain.json"
    $gainLog = Join-Path $work "2b0-gain-$g.log"
    $padLog = Join-Path $work "2b-pad-$g.log"

    # A textured bake can land well below the source texture's brightness (measured 0.515 on the Nurse).
    # It is measured per asset rather than hard-coded, and applied BEFORE the flood fill so the padding
    # inherits corrected brightness instead of leaving a dark halo around every island.
    $gain = 1.0
    & $Blender --background --factory-startup --python (Join-Path $scripts "measure_albedo_gain.py") -- `
        --blend $baked --target $g --source "${g}_source" --atlas $atlas --report $gainJson *> $gainLog
    if ((Test-Path $gainJson) -and ((Get-Content $gainJson -Raw) -match '"gain"')) {
        $gain = [double]((Get-Content $gainJson -Raw | ConvertFrom-Json).gain)
        Log-Tail $gainLog "brightness ratio|gain to apply" 2 | ForEach-Object { Say "      $_" }
    } else {
        Say "      [$g] WARNING: gain unmeasurable; padding at 1.0 (model may render dark)"
    }

    # The reach is a CAP, not a budget: the script uses max(requested, needed), so a generous value can
    # only stop it refusing. A character needed 405, a Pool_Cue 924 - 1600 covers both.
    & $Blender --background --factory-startup --python (Join-Path $scripts "pad_baked_textures.py") -- `
        --mesh $baked --output $padOut --object $g --reach 1600 --gain $gain --padded-dir $Textures *> $padLog

    if ((Get-Content $padLog -Raw) -match "padding reach too small") {
        Say "  [$g] STAGE 2b refused - padding reach too small"
        Log-Tail $padLog "reach" 4 | ForEach-Object { Say "      $_" }
        return $false
    }
    Log-Tail $padLog "coverage before|reach requirement|VERIFY|DONE_PAD|NO ISLANDS" 6 |
        ForEach-Object { Say "      $_" }
    return (Test-Path $padOut)
}

# --------------------------------------------------------------------------- assemble

function Invoke-Assemble {
    $log = Join-Path $work "3-assemble.log"
    & $Blender --background --factory-startup --python "A:\Zombera\AgentScripts\assemble-clothes-retopo.py" -- `
        --root $work --padded $Textures --output $Deliverable --collection $Collection @Garments *> $log
    if (-not (Test-Path $Deliverable)) {
        Say "  ASSEMBLE FAILED - no output"
        Log-Tail $log "ASSEMBLE|Error|Traceback" 8 | ForEach-Object { Say "      $_" }
        return $false
    }
    Log-Tail $log "ASSEMBLE (Retopo|pruned|SAVED|objects=)" 8 | ForEach-Object { Say "      $_" }
    # The padded-pixel block is the one that catches finding 5's trap: a swap that logs success and still
    # ships unpadded pixels. It is printed in full because a regression here is invisible in a render.
    Log-Tail $log "black=" 30 | ForEach-Object { Say "      $_" }
    return $true
}

# --------------------------------------------------------------------------- run

Say "=== clothes retopo: stage=$Stage quads=$Quads ==="
if ($Stage -in @("assemble", "all")) {
    # One assembly for the whole set, so the summary below is not printed four times.
    $garmentLoop = if ($Stage -eq "assemble") { @() } else { $Garments }
} else {
    $garmentLoop = $Garments
}

foreach ($g in $garmentLoop) {
    Say "--- $g"
    switch ($Stage) {
        "extract" { $null = Invoke-Extract $g }
        "1"       { $null = Invoke-Stage1 $g }
        "2"       { $null = Invoke-Stage2 $g }
        "2b"      { $null = Invoke-Stage2b $g }
        "all" {
            if (Invoke-Extract $g) {
                if (Invoke-Stage1 $g) {
                    if (Invoke-Stage2 $g) { $null = Invoke-Stage2b $g }
                }
            }
        }
        default { throw "unknown stage: $Stage" }
    }
}
if ($Stage -in @("assemble", "all")) { $null = Invoke-Assemble }

Say "=== summary ==="
foreach ($g in $Garments) {
    Say ("  {0,-11} retopo={1,-6} baked={2,-6} padded={3}" -f $g,
        (Test-Path (Join-Path $work "${g}_$Quads.blend")),
        (Test-Path (Join-Path $bake "${g}_baked.blend")),
        (Test-Path (Join-Path $work "${g}_padded.blend")))
}
Say ("  deliverable {0} ({1})" -f $Deliverable, (Test-Path $Deliverable))
Say ("  textures    {0} ({1} PNG)" -f $Textures,
    (Get-ChildItem $Textures -Filter *.png -ErrorAction SilentlyContinue | Measure-Object).Count)
$summary | Set-Content (Join-Path $Root "last-run.txt")
Say "DONE_CLOTHES_PIPELINE"
