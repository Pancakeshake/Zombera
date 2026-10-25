<#
.SYNOPSIS
    Run the full retopo pipeline over a list of characters, at a target face count.

.DESCRIPTION
    Five stages per character, in the order this pipeline requires:

      0  clear pose        the source FBX imports POSED; Quad Remesher would remesh the posed silhouette
                           and return a rest-pose mesh, and baking one against the other cannot work
      1  to static         apply the armature deformation so the mesh is a plain world-space mesh
      2  decimate          to the requested face count (Quad Remesher ignores its budget on these meshes)
      3  re-texture        reuse the mesh's ORIGINAL UVs against the authored textures - no bake
      4  rig               transfer the authored weights from the character's own rigged FBX
      5  export            FBX with the rig and the material

    Stage 3 deliberately does NOT bake. Baking samples a surface that is already unwrapped, so each
    3-vertex island carries only a flat colour and the transfer smears; measured on the SWAT at 999
    polys. Reusing the original UVs keeps the authored detail.

    Every stage is skipped if its output exists, so the run is resumable: a failure at character 7 does
    not cost the six before it. Each character is independent, and a failure is reported and stepped over
    rather than aborting the batch.

.EXAMPLE
    powershell -File scripts\blender\run_zombie_batch.ps1 -Faces 1500
#>
[CmdletBinding()]
param(
    [int]$Faces = 1500,
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe",
    [string]$OutRoot = "A:\Zombera\artifacts\pipeline\batch",
    [string]$Scripts = "A:\Zombera\scripts\blender",
    [string[]]$Only = @()
)

$ErrorActionPreference = "Continue"

# name = Master.blend object name; fbx = rigged weight source; mesh = mesh name inside that FBX
$characters = @(
    @{ Name = "Civilian_Male";         Fbx = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Civilian Zombie\Civilian_Zombie.fbx";     Mesh = "" },
    @{ Name = "Construction_Worker";   Fbx = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Construction Zombie\Construction_Zombie.fbx"; Mesh = "" },
    @{ Name = "Farmer";                Fbx = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Farmer\Farmer_Zombie.fbx";                 Mesh = "" },
    @{ Name = "Firefighter";           Fbx = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Firefighter\Meshy_AI_Camouflage_Firefighte_biped_Animation_Walking_withSkin.fbx"; Mesh = "" },
    @{ Name = "Hazmat";                Fbx = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Hazmat\Meshy_AI_Hazmat_Stance_biped_Animation_Walking_withSkin.fbx"; Mesh = "" },
    @{ Name = "Mechanic";              Fbx = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Mechanic\Meshy_AI_The_Mechanic_biped_Animation_Walking_withSkin.fbx"; Mesh = "" },
    @{ Name = "Patient";               Fbx = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Hospital patient\Hospital_Zombie.fbx";       Mesh = "" },
    @{ Name = "Soldier";               Fbx = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Military\Soldier.fbx";                      Mesh = "" },
    @{ Name = "Stripper";              Fbx = "A:\Zombera\Assets\01_Game\04_Zombies\Assets\Zombie_Stripper\Zombie Stripper.fbx";      Mesh = "" }
)

$batchLog = Join-Path $OutRoot "batch-log.txt"
New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null

function Write-Log($msg) {
    $line = "{0}  {1}" -f (Get-Date -Format "HH:mm:ss"), $msg
    Write-Host $line
    Add-Content -Path $batchLog -Value $line -Encoding UTF8
}

function Invoke-Blender($script, [string[]]$scriptArgs) {
    # `--python-exit-code 1` makes an uncaught Python exception exit non-zero. The check below is the other
    # half: without it the code is discarded and a stage that crashed after writing its output reads as done.
    $out = & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $Scripts $script) -- @scriptArgs 2>&1
    $code = $LASTEXITCODE
    $text = ($out | Out-String)
    # Throwing is how a failed stage is reported per character: the caller's try/catch logs it and steps over
    # to the next character, which is what the batch already promises. The tail names the traceback.
    if ($code -ne 0) {
        $tail = ($text -split "`n" | Where-Object { $_ -match "Error|Traceback|error" } | Select-Object -First 3) -join " | "
        throw "$script exited with code $code. $tail"
    }
    return $text
}

function Stage-Done($path) { return (Test-Path $path) }

function Get-StageLine($text, $pattern) {
    $m = ($text -split "`n") | Where-Object { $_ -match $pattern } | Select-Object -Last 1
    if ($m) { return $m.Trim() } else { return "" }
}

Write-Log "=== zombie retopo batch: target $Faces faces, $($characters.Count) characters ==="

$results = @()

foreach ($c in $characters) {
    $name = $c.Name
    if ($Only.Count -gt 0 -and $Only -notcontains $name) { continue }

    $dir = Join-Path $OutRoot $name
    New-Item -ItemType Directory -Force -Path $dir | Out-Null

    $restBlend   = Join-Path $dir "${name}_rest.blend"
    $staticBlend = Join-Path $dir "${name}_static.blend"
    $decBlend    = Join-Path $dir "${name}_${Faces}.blend"
    $directBlend = Join-Path $dir "${name}_direct.blend"
    $riggedBlend = Join-Path $dir "${name}_rigged.blend"
    $exportFbx   = Join-Path $OutRoot "${name}_Retopo.fbx"

    Write-Log ""
    Write-Log "--- $name ---"

    if (-not (Test-Path $c.Fbx)) {
        Write-Log "  SKIP: weight source missing: $($c.Fbx)"
        $results += [pscustomobject]@{ Name = $name; Status = "no-source" }
        continue
    }

    try {
        # ---- 0 clear pose
        if (-not (Stage-Done $restBlend)) {
            $t = Invoke-Blender "clear_pose_to_blend.py" @("--fbx", $c.Fbx, "--output", $restBlend)
            Write-Log ("  pose:  " + (Get-StageLine $t "pose (before|after)"))
        } else { Write-Log "  pose:  cached" }

        # ---- 1 bake to static world-space mesh
        if (-not (Stage-Done $staticBlend)) {
            $t = Invoke-Blender "bake_to_static_mesh.py" @("--blend", $restBlend, "--output", $staticBlend)
            Write-Log ("  static:" + (Get-StageLine $t "after :"))
        } else { Write-Log "  static:cached" }

        # ---- 2 decimate to target
        if (-not (Stage-Done $decBlend)) {
            $t = Invoke-Blender "decimate_to_target.py" @("--blend", $staticBlend, "--output", $decBlend, "--faces", "$Faces")
            Write-Log ("  dec:   " + (Get-StageLine $t "after :"))
        } else { Write-Log "  dec:   cached" }

        # ---- 3 re-texture from the authored maps (no bake)
        # Meshy exports name the albedo `..._texture_0.png`, which the matcher recognises.
        $texDir = Split-Path -Parent $c.Fbx
        if (-not (Stage-Done $directBlend)) {
            $t = Invoke-Blender "retexture_from_source.py" @("--blend", $decBlend, "--output", $directBlend, "--tex-dir", $texDir)
            Write-Log ("  tex:   " + (Get-StageLine $t "Base Color"))
        } else { Write-Log "  tex:   cached" }

        # ---- 4 rig
        if (-not (Stage-Done $riggedBlend)) {
            $args4 = @("--base", $c.Fbx, "--mesh", $directBlend, "--output", $riggedBlend, "--object", "char1")
            $t = Invoke-Blender "rig_transfer_weights.py" $args4
            Write-Log ("  rig:   " + (Get-StageLine $t "transferred:"))
            Write-Log ("         " + (Get-StageLine $t "REST deviation"))
            # The stage's own assertions are the reliable signal: the script prints DONE_RIG ok=True/False
            # and throws "apart after fitting" when the mesh and skeleton disagree.
            if ($t -match "apart after fitting") {
                throw "rig fit failed - mesh and skeleton disagree"
            }
            if (-not (Stage-Done $riggedBlend)) {
                throw "rig produced no output file"
            }
        } else { Write-Log "  rig:   cached" }

        # ---- 5 export
        #
        # The check is on the FILE, then on its contents. An earlier version tested the round-trip text
        # before confirming a file existed, so a stage that never ran was reported as "lost the skinning"
        # - a wrong diagnosis that would have sent this looking in the wrong place entirely.
        if (-not (Stage-Done $exportFbx)) {
            $t = Invoke-Blender "check_fbx_skin_export.py" @("--blend", $riggedBlend, "--fbx", $exportFbx)
            Write-Log ("  export:" + (Get-StageLine $t "round-trip:"))
            if (-not (Stage-Done $exportFbx)) {
                $tail = ($t -split "`n" | Where-Object { $_ -match "Error|Traceback|error" } | Select-Object -First 3) -join " | "
                throw "export produced no FBX. $tail"
            }
            # `check_fbx_skin_export.py` prints a `weighted=` line twice: once for the SOURCE blend before
            # the export, once for the re-imported file afterwards. Only the second proves the skinning
            # survived the round trip - the source blend was just weighted by stage 4, so its count is
            # always nonzero and matching the merged text let a `vgroups=0` re-import pass the gate.
            $rt = $t -split "=== RE-IMPORTED ===", 2
            if ($rt.Count -lt 2) {
                throw "export round-trip never reached the re-import - skinning unverified"
            }
            if ($rt[1] -notmatch "weighted=[1-9]") {
                throw "export round-trip reports no weighted vertices"
            }
        } else { Write-Log "  export:cached" }

        $results += [pscustomobject]@{ Name = $name; Status = "ok" }
    }
    catch {
        Write-Log "  FAILED: $_"
        $results += [pscustomobject]@{ Name = $name; Status = "failed" }
    }
}

Write-Log ""
Write-Log "=== summary ==="
foreach ($r in $results) { Write-Log ("  {0,-22} {1}" -f $r.Name, $r.Status) }
$ok = ($results | Where-Object { $_.Status -eq "ok" }).Count
Write-Log "ok=$ok  failed=$(($results | Where-Object { $_.Status -eq 'failed' }).Count)  total=$($results.Count)"
Write-Log "exports in $OutRoot"
Write-Log "DONE_BATCH"
