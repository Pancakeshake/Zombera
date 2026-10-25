<#
.SYNOPSIS
    Re-unwrap and re-bake every published retopo, overwriting its Unity atlases in place.

.DESCRIPTION
    Runs `reunwrap_rebake.py` once per character, then regenerates each character's URP metallic-gloss pack
    from the new roughness map. The atlases are written to their EXISTING paths with their EXISTING names -
    that is what keeps every Unity material reference alive, because the asset `.meta` (and its GUID) is
    matched by filepath.

    WHY THIS EXISTS. The published retopos carry the DENSE mesh's UV coordinates (decimation preserves UVs),
    so they sample the original texture directly and nothing was ever baked. Collapsing 3,526 verts to 726
    destroys the duplicated vertices that split UV seams, so triangles straddle chart boundaries and
    rasterisation averages unrelated atlas regions. Measured on the Patient:

        dense mesh (7,097 tris)            1.38x   (UV area vs 3D area, p90/p10)
        retopo with the dense mesh's UVs   3.17x   <- what shipped
        retopo after a fresh unwrap        1.43x

    and rendered unlit against the original, the shipped retopo measured 0.9321 (6.8% dark) while the
    re-unwrapped one measures 0.9963 (0.4% dark). The fix needs BOTH halves: the unwrap removes the
    seam-straddling triangles, and the re-bake transfers the colour onto the new layout. Doing only one
    produces garbage (new UVs against an old atlas) or a smear (a bake onto broken UVs).

.PARAMETER Only
    Optional comma-separated subset of characters, for a single-character re-run.

.PARAMETER OutRoot
    Where per-character working files and the JSON reports go (default: artifacts/retopo-rebake).

.PARAMETER NoRender
    Skip the unlit A/B render. Cheaper, but then nothing has checked what the bake actually looks like.

.EXAMPLE
    powershell -File scripts\blender\run_rebake_all.ps1
    powershell -File scripts\blender\run_rebake_all.ps1 -Only Patient
#>
[CmdletBinding()]
param(
    [string]$Only = "",
    [string]$OutRoot = "A:\Zombera\artifacts\retopo-rebake",
    [switch]$NoRender,
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
)

# Not "Stop": Blender writes DeprecationWarnings to stderr on a healthy run, and under
# $ErrorActionPreference = "Stop" PowerShell turns a native command's stderr into a terminating error.
$ErrorActionPreference = "Continue"
$repo = "A:\Zombera"
$assets = Join-Path $repo "Assets\01_Game\04_Zombies\Assets"
$batch = Join-Path $repo "artifacts\pipeline\batch"
$script = Join-Path $repo "scripts\blender\reunwrap_rebake.py"
$pack = Join-Path $repo "scripts\pack_metallic_smoothness.py"

# Character -> its pipeline pair, its published folder, and the THREE published filenames in the order
# albedo, normal, roughness. The filenames are NOT uniform across characters (most use basecolor.jpg, the
# Stripper uses basecolor.png, the SWAT prefixes everything with Swat_), so they are spelled out rather
# than guessed - guessing is how a previous step silently padded the wrong texture.
$characters = @(
    @{ Name = "Civilian_Male";       Retopo = "$batch\Civilian_Male\Civilian_Male_rigged.blend";             Source = "$batch\Civilian_Male\Civilian_Male_static.blend";             Pub = "$assets\Civilian Zombie\Retopo";     Names = "basecolor.jpg,normal.png,roughness.png" }
    @{ Name = "Construction_Worker"; Retopo = "$batch\Construction_Worker\Construction_Worker_rigged.blend"; Source = "$batch\Construction_Worker\Construction_Worker_static.blend"; Pub = "$assets\Construction Zombie\Retopo"; Names = "basecolor.jpg,normal.png,roughness.png" }
    @{ Name = "Farmer";              Retopo = "$batch\Farmer\Farmer_rigged.blend";                           Source = "$batch\Farmer\Farmer_static.blend";                           Pub = "$assets\Farmer\Retopo";              Names = "basecolor.jpg,normal.png,roughness.png" }
    @{ Name = "Firefighter";         Retopo = "$batch\Firefighter\Firefighter_rigged.blend";                 Source = "$batch\Firefighter\Firefighter_static.blend";                 Pub = "$assets\Firefighter\Retopo";         Names = "basecolor.jpg,normal.png,roughness.png" }
    @{ Name = "Hazmat";              Retopo = "$batch\Hazmat\Hazmat_rigged.blend";                           Source = "$batch\Hazmat\Hazmat_static.blend";                           Pub = "$assets\Hazmat\Retopo";              Names = "basecolor.jpg,normal.png,roughness.png" }
    @{ Name = "Mechanic";            Retopo = "$batch\Mechanic\Mechanic_rigged.blend";                       Source = "$batch\Mechanic\Mechanic_static.blend";                       Pub = "$assets\Mechanic\Retopo";            Names = "basecolor.jpg,normal.png,roughness.png" }
    @{ Name = "Patient";             Retopo = "$batch\Patient\Patient_rigged.blend";                         Source = "$batch\Patient\Patient_static.blend";                         Pub = "$assets\Hospital patient\Retopo";    Names = "basecolor.jpg,normal.png,roughness.png" }
    @{ Name = "Soldier";             Retopo = "$batch\Soldier\Soldier_rigged.blend";                         Source = "$batch\Soldier\Soldier_static.blend";                         Pub = "$assets\Military\Retopo";            Names = "basecolor.jpg,normal.png,roughness.png" }
    @{ Name = "Stripper";            Retopo = "$batch\Stripper\Stripper_rigged.blend";                       Source = "$batch\Stripper\Stripper_static.blend";                       Pub = "$assets\Zombie_Stripper\Retopo";     Names = "basecolor.png,normal.png" }
    @{ Name = "Swat";                Retopo = "$repo\artifacts\pipeline\Swat_rigged.blend";                 Source = "$repo\artifacts\pipeline\Swat_static.blend";                  Pub = "$assets\Swat_zombie\Retopo";         Names = "Swat_basecolor.png,Swat_normal.png,Swat_roughness.png" }
)

$wanted = @()
if ($Only) { $wanted = $Only.Split(",") | ForEach-Object { $_.Trim() } | Where-Object { $_ } }

$results = @()
$failed = @()
$sw = [System.Diagnostics.Stopwatch]::StartNew()

foreach ($c in $characters) {
    if ($wanted.Count -gt 0 -and ($wanted -notcontains $c.Name)) { continue }

    Write-Host ""
    Write-Host ("=" * 78) -ForegroundColor DarkGray
    Write-Host "  $($c.Name)" -ForegroundColor Cyan
    Write-Host ("=" * 78) -ForegroundColor DarkGray

    if (-not (Test-Path $c.Retopo)) { Write-Host "  MISSING retopo blend: $($c.Retopo)" -ForegroundColor Red; $failed += $c.Name; continue }
    if (-not (Test-Path $c.Source)) { Write-Host "  MISSING source blend: $($c.Source)" -ForegroundColor Red; $failed += $c.Name; continue }
    if (-not (Test-Path $c.Pub))    { Write-Host "  MISSING publish folder: $($c.Pub)" -ForegroundColor Red; $failed += $c.Name; continue }

    $out = Join-Path $OutRoot $c.Name
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $log = Join-Path $out "rebake.log"

    # `--python-exit-code 1` (before `--python`) is half of the gate: on an uncaught Python exception Blender
    # otherwise prints a traceback and still exits 0, so `$code` below would never see the crash.
    $blenderArgs = @("--background", "--factory-startup", "--python-exit-code", "1", "--python", $script, "--",
                     "--character", $c.Name,
                     "--retopo-blend", $c.Retopo,
                     "--source-blend", $c.Source,
                     "--out", $out,
                     "--publish", $c.Pub,
                     "--names", $c.Names)
    if ($NoRender) { $blenderArgs += "--no-render" }

    $t = [System.Diagnostics.Stopwatch]::StartNew()
    & $Blender @blenderArgs *> $log
    $code = $LASTEXITCODE
    $t.Stop()

    Select-String -Path $log -Pattern "^\[rebake\]" | ForEach-Object { Write-Host "  $($_.Line)" }
    if ($code -ne 0 -or -not (Select-String -Path $log -Pattern "DONE_REBAKE" -Quiet)) {
        Write-Host "  FAILED (exit $code) - see $log" -ForegroundColor Red
        Select-String -Path $log -Pattern "Error|Traceback|raise SystemExit" | Select-Object -Last 4 |
            ForEach-Object { Write-Host "    $($_.Line)" -ForegroundColor Red }
        $failed += $c.Name
        continue
    }

    # The metallic-gloss pack has to be regenerated whenever the roughness map changes, or the surface keeps
    # shading from the OLD atlas. URP reads roughness from the ALPHA of `_MetallicGlossMap` and multiplies it
    # by `_Smoothness`, so a standalone roughness map is unusable there.
    $names = $c.Names.Split(",") | ForEach-Object { $_.Trim() }
    $roughName = if ($names.Count -ge 3) { $names[2] } else { $null }
    $msName = if ($c.Name -eq "Swat") { "Swat_metallic_smoothness.png" } else { "metallic_smoothness.png" }
    $msPath = Join-Path $c.Pub $msName
    $packedMs = $false
    if ($roughName -and (Test-Path (Join-Path $c.Pub $roughName)) -and (Test-Path $msPath)) {
        $packLog = Join-Path $out "pack.log"
        # DELETE THE STALE ATLAS FIRST, for the same measured reason the Blender stages do: the pack overwrites
        # in place, so "the file exists" cannot tell a fresh pack from the OLD atlas - and under "Continue" a
        # missing `python` only raises a non-terminating error, leaving `$LASTEXITCODE` on Blender's 0. Removing
        # the target is what makes "the output exists" mean "this run produced it".
        Remove-Item $msPath -Force
        & python $pack (Join-Path $c.Pub $roughName) $msPath *> $packLog
        $packCode = $LASTEXITCODE
        Select-String -Path $packLog -Pattern "wrote|smoothness" | ForEach-Object { Write-Host "  pack: $($_.Line.Trim())" }
        # An unread exit code is a silent pass: without this the loop moved on and the run ended REBAKE ALL OK
        # with the surface still shading from the old atlas.
        if ($packCode -ne 0 -or -not (Test-Path $msPath)) {
            Write-Host "  pack FAILED (exit $packCode) - see $packLog" -ForegroundColor Red
            Select-String -Path $packLog -Pattern "Error|Traceback|raise SystemExit" | Select-Object -Last 4 |
                ForEach-Object { Write-Host "    $($_.Line)" -ForegroundColor Red }
            $failed += $c.Name
            continue
        }
        $packedMs = $true
    } elseif ($roughName) {
        Write-Host "  pack: skipped (no roughness map at $(Join-Path $c.Pub $roughName))" -ForegroundColor Yellow
    }

    # A green log is not evidence. Each published file is checked for existence and a non-zero size, because
    # the failure this guards against is a bake that reports success and writes nothing. The metallic-gloss
    # atlas is part of that set whenever the pack ran - it is a published deliverable, not a side effect.
    $checkNames = @($names)
    if ($packedMs) { $checkNames += $msName }
    $published = @()
    foreach ($n in $checkNames) {
        $p = Join-Path $c.Pub $n
        if (Test-Path $p) { $published += [pscustomobject]@{ Name = $n; KB = [math]::Round((Get-Item $p).Length / 1KB) } }
    }
    Write-Host "  published:" -ForegroundColor Green
    $published | ForEach-Object { Write-Host ("    {0,-34} {1,8} KB" -f $_.Name, $_.KB) }
    # A publish that wrote one of three files used to print a green list and end REBAKE ALL OK. Compare the
    # count to what the character is supposed to publish and fail the character, not just the file.
    if ($published.Count -ne $checkNames.Count) {
        Write-Host ("  published {0} of {1} expected file(s) - the publish is short" -f $published.Count, $checkNames.Count) -ForegroundColor Red
        $failed += $c.Name
        continue
    }

    $json = Join-Path $out "rebake.json"
    $data = $null
    if (Test-Path $json) { $data = Get-Content $json -Raw | ConvertFrom-Json }
    $results += [pscustomobject]@{
        Character = $c.Name
        Before    = if ($data) { [math]::Round($data.before.p90_over_p10, 2) } else { $null }
        After     = if ($data) { [math]::Round($data.after.p90_over_p10, 2) } else { $null }
        Ratio     = if ($data -and $data.ratio_mean) { [math]::Round($data.ratio_mean, 4) } else { $null }
        Seconds   = [math]::Round($t.Elapsed.TotalSeconds, 1)
        Files     = $published.Count
    }
}

$sw.Stop()
Write-Host ""
Write-Host ("=" * 78) -ForegroundColor DarkGray
Write-Host "  SUMMARY  ($([math]::Round($sw.Elapsed.TotalMinutes,1)) min)" -ForegroundColor Cyan
Write-Host ("=" * 78) -ForegroundColor DarkGray
$results | Format-Table -AutoSize
Write-Host "  UV distortion p90/p10: Before = the shipped layout, After = re-unwrapped. Lower is better."
Write-Host "  Ratio = re-baked unlit brightness / shipped unlit brightness. 1.0000 is a perfect match."
if ($failed.Count -gt 0) {
    Write-Host ""
    Write-Host "  FAILED: $($failed -join ', ')" -ForegroundColor Red
    exit 1
}
Write-Host ""
Write-Host "  REBAKE ALL OK" -ForegroundColor Green
