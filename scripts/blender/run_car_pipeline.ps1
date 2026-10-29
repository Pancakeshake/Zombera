<#
.SYNOPSIS
    Reduce a car to a target triangle budget without retopologising it: fill, scale, split wheels, decimate, export.

.DESCRIPTION
    WHY THIS DOES NOT USE THE RETOPO PIPELINE. The character and weapon pipelines exist to rebuild topology
    with Quad Remesher, which is a curvature-following field remesher. That is right for a zombie and wrong
    for a car: a car's read comes from long straight creases and precise radii, and a uniform quad field has
    no concept of a crease. Measured on the Sedan, remeshing at 3000 quads produced WHEELS SHATTERED into
    loose triangles and diamonds while the body came out clean, and the retopo was 6150 tris against a
    10135-tri source - it removed detail and put it back.

    So this pipeline never remeshes. It fixes what is actually wrong with a generated car and then reduces
    triangles with tools that preserve hard-surface shape:

      0. extract    pull the car out of the master .blend
      1. fill       close the open boundaries the generator left (measured: 315 on the Sedan)
      2. scale      Meshy normalises every export into a unit cube, so a car arrives at ~23% of true size
      3. split      body + four wheels as separate objects, detected from connected components
      4. decimate   planar dissolve for the flat panels (free), then collapse for what is left
      5. export     one FBX with all five objects, textures written out beside it

    THE ORDER MATTERS IN ONE PLACE. Scale runs BEFORE the split, because `scale-prop.py` takes a single
    object; splitting first would mean scaling five objects and getting the wheel pivots wrong.

    DECIMATION PRESERVES THE UVs, so the car keeps the texture it already had and nothing is re-baked. That
    is the standard LOD approach and the reason this is fast.

.PARAMETER Cars
    Car object names as they appear in the master .blend, semicolon-separated. A comma-separated list is
    ALSO accepted. See `run_ranged_retopo.ps1` for the measured PowerShell binding traps that made a
    semicolon the separator and a [string] the type - a space-separated list binds successive tokens to
    positional parameters and a comma list is split into an array during parsing.

.PARAMETER Lods
    Comma-separated TOTAL triangle budgets, nearest tier first - e.g. `"10000,4000,1000"`. The order IS the
    LOD order; the runner does not sort it. One entry produces no chain.

.PARAMETER WheelShare
    Fraction of a tier's budget given to EACH wheel (default 0.07, so four wheels are 28% of the car). It
    scales with the tier rather than being a fixed count: at a hero budget the wheels deserve far more than
    at a background budget, and a fixed number is wrong at both ends.

.PARAMETER JoinFromLod
    LOD index from which the wheels are merged into the body (default 1). LOD0 keeps them separate so they
    can rotate; below that the pivots stop mattering and five objects is five draw calls.

.EXAMPLE
    # one car, report only - detection, wheel split and every tier's budget, nothing written
    powershell -File scripts\blender\run_car_pipeline.ps1 -Cars Sedan -DryRun

.EXAMPLE
    # the full chain: 10k hero, 4k prop, 1k background
    powershell -File scripts\blender\run_car_pipeline.ps1 -Cars Sedan

.EXAMPLE
    # one tier only, no chain
    powershell -File scripts\blender\run_car_pipeline.ps1 -Cars Sedan -Lods 4000
#>
[CmdletBinding()]
param(
    [string]$Cars = "",
    [string]$Only = "",
    # Consolidated asset library. Masters moved here from D:\Downloads on 2026-10-16; every script that
    # referenced the old location was updated at the same time, because a moved master that scripts still
    # point at is a pipeline that fails with "Master blend not found" on the next run.
    [string]$Master = "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend",
    [string]$Collection = "Vehicles",

    # LOD tiers as a comma-separated list of TOTAL triangle budgets, nearest first. One entry = no chain.
    #
    # 3000 for the far tier, not 1000. A car has to pay for four wheels before the body gets anything: at a
    # 1000 budget the 200-per-wheel floor consumed 800 and left the body 200, which Blender floored at 552 -
    # below the point where the body is still a vehicle. Measured by rendering the body alone: 398 tris
    # shredded, 898 read as a Jeep, 1698 read well. 3000 is the smallest tier that has held up across every
    # vehicle measured here, including the motorcycle.
    [string]$Lods = "10000,4000,3000",
    # Fraction of each tier's budget given to EACH wheel. 0.07 puts 28% of the car into its four wheels,
    # which is about right: a wheel is a circle, and a circle is the first thing to show facets.
    [double]$WheelShare = 0.07,
    # Faces each surviving part should average in the BODY. The part cap for a tier is the body's budget
    # divided by this, so a far tier keeps FEWER, LARGER parts rather than the same parts at fewer triangles
    # each. Blender's collapse reduces every part proportionally, so N parts sharing B triangles get B/N
    # each however big they started - at ~14 per part the Jeep's body came back as loose shards and floating
    # triangles rather than a simplified vehicle. Measured good at ~40 faces per part.
    [int]$PartBudget = 40,
    # How the wheels sit relative to the body in the exported asset:
    #   parent   - body is the root, wheels are children keeping their own pivots. Default: a vehicle keeps
    #              its wheels turnable AND moves as one unit.
    #   join     - one merged mesh. One draw call, but the wheels can never rotate again.
    #   separate - five unrelated objects, which is what the split stage produces and what the exporter
    #              gets if neither of the above is asked for.
    [ValidateSet("parent", "join", "separate")]
    [string]$WheelMode = "parent",
    # Planar dissolve angle in degrees. Higher merges more, and past ~15 it starts rounding off the panel
    # creases that make a car read as a car.
    [double]$DissolveAngle = 5.0,

    [string]$OutDir = "A:\Zombera\artifacts\cars",
    [string]$ExportDir = "A:\Zombera\artifacts\export_cars",
    [string]$Blender = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe",
    [string]$Scripts = "A:\Zombera\scripts\blender",

    [switch]$SkipExisting,
    [switch]$DryRun,
    [switch]$StopAfterFirst,
    [switch]$KeepRunning
)

$ErrorActionPreference = "Continue"

# Every call below passes `--python-exit-code 1`, and each stage folds `$code = $LASTEXITCODE` into its own
# existing FAILED branch, so an uncaught Python exception fails THAT car and the others still run. The code is
# never the only test: it is ANDed with the stage's output file (and its log marker, where one is already read),
# because an output left by a previous run must not be able to read as success.
if (-not (Test-Path $Blender)) { throw "Blender not found: $Blender" }
if (-not (Test-Path $Master))  { throw "Master blend not found: $Master" }

# REAL-WORLD LENGTH IN METRES, by car name. This has to be a table and not a guess: the source meshes are
# all normalised to a unit cube, so their dimensions carry no information about the real vehicle's size, and
# scaling by anything derived from the mesh would just preserve the error. Add a row per car; a car that is
# not listed is NOT scaled, and says so, because a silently unscaled car is a toy in a real world.
$CarLengths = @{
    "Sedan"      = 4.20   # Nissan Almera N16
    "Black_Jeep" = 4.75   # Jeep Wrangler Unlimited (4-door, JK) - long wheelbase variant
    "White_Jeep" = 4.75   # same mesh as Black_Jeep, different texture
    "White_Ute"  = 5.30   # trayback ute (HiLux/Colorado class) - ASSUMED, confirm against the model
    "Harley"     = 2.40   # Harley-Davidson cruiser - ASSUMED, confirm against the model
    # Charger/Taurus-class police sedan: body roof-height/length is 0.30, the extra height is antennas + light bar.
    "Police_Interceptor" = 5.15   # Ford Taurus-based Police Interceptor Sedan - ASSUMED, confirm against the model
    # Add a row per car. NOTE the length is the VEHICLE's, measured without accessories: the Black_Jeep
    # carries a roof rack that makes the mesh 14% taller than the real truck, and scaling by height would
    # bake that rack into the vehicle's size. Length is the axis no bolt-on accessory changes.
}

# Vehicles whose source is NOT an object in the master. `Harley.blend` is the 30042-tri high-poly base and
# the master only ever held the 4668-tri low-poly, so redoing it "from the fresh base" means reading a
# standalone file whose single object is generically named `Mesh_0`. Extracted objects are renamed to the
# car name so every later stage - which addresses objects by name - needs no special case.
$CarSources = @{
    "Harley" = @{ Blend = "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Vehicles\Harley.blend"; Object = "Mesh_0" }
    # Imported Meshy FBX, already joined/renamed by import-car-fbx.py so every later stage finds one named object.
    "Police_Interceptor" = @{ Blend = "A:\Zombera\artifacts\cars\police\Police_Interceptor_raw.blend"; Object = "Police_Interceptor" }
}

$DefaultCars = @("Sedan")

function Split-List {
    param($Value)
    @($Value) | ForEach-Object { [string]$_ } | ForEach-Object { $_ -split "[;,]" } |
        ForEach-Object { $_.Trim() } | Where-Object { $_ -ne "" }
}

$Requested = @(Split-List $Cars)
$OnlyNames = @(Split-List $Only)
if ($OnlyNames.Count -gt 0) { $CarList = @($OnlyNames) }
elseif ($Requested.Count -gt 0) { $CarList = @($Requested) }
else { $CarList = @($DefaultCars) }

$good = @($CarList | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count
if ($good -ne $CarList.Count) { throw "car list contains a blank entry: [$($CarList -join '|')]" }

# Parse the LOD list into a set of tiers. Index drives `-JoinFromLod`, so the order in `-Lods` IS the
# LOD order - the runner does not sort it, because "nearest first" is the caller's statement of intent.
$LodSet = @()
$i = 0
foreach ($t in (Split-List $Lods)) {
    $v = 0
    if (-not [int]::TryParse($t, [ref]$v) -or $v -lt 50) {
        throw "-Lods entries must be triangle budgets of at least 50 (got '$t'). Example: -Lods ""10000,4000,1000"""
    }
    $LodSet += [pscustomobject]@{ Index = $i; Name = "LOD$i"; Tris = $v }
    $i++
}
if ($LodSet.Count -eq 0) { throw "-Lods resolved to an empty list" }

New-Item -ItemType Directory -Force -Path $OutDir, $ExportDir | Out-Null

Write-Host ""
Write-Host "CAR PIPELINE - $($CarList.Count) car(s), $($LodSet.Count) LOD tier(s)" -ForegroundColor Cyan
Write-Host "  cars   : $($CarList -join ', ')"
Write-Host "  lods   : $(($LodSet | ForEach-Object { "$($_.Name)=$($_.Tris)" }) -join ', ')  (wheel = $([int]($WheelShare*100))% of each)"
Write-Host "  wheels : $WheelMode  (parent = body root, wheels keep pivots; join = one mesh)"
Write-Host "  parts  : cap = tier tris / $PartBudget  (far tiers keep fewer, larger parts)"
Write-Host "  master : $Master  (collection '$Collection')"
Write-Host "  out    : $OutDir"
Write-Host "  export : $ExportDir"
if ($DryRun) { Write-Host "  DRY RUN - nothing will be written" -ForegroundColor Yellow }
Write-Host ""

$results = @()
$index = 0

foreach ($car in $CarList) {
    $index++
    Write-Host ""
    Write-Host "================ [$index/$($CarList.Count)] $car ================" -ForegroundColor Cyan

    $src      = Join-Path $OutDir "$car`_source.blend"
    $filled   = Join-Path $OutDir "$car`_filled.blend"
    $scaled   = Join-Path $OutDir "$car`_scaled.blend"
    $split    = Join-Path $OutDir "$car`_split.blend"
    # `$decimated`, `$fbx` and `$texDir` are per-LOD and are built inside the LOD loop below.

    $status = [ordered]@{
        car = $car; extracted = 0; holes = ""; length = ""; wheels = ""
        trisBefore = 0; trisAfter = 0; objects = 0; ok = $false; lodFail = ""
    }

    # ---- 0. extract from the master
    if ($SkipExisting -and (Test-Path $src)) {
        Write-Host "  0/5 extract  (skipped, exists)" -ForegroundColor DarkGray
    } else {
        # DELETE THE STALE OUTPUT FIRST. The stage's only success test is "does $src exist", and a failed run
        # leaves the PREVIOUS run's file exactly where it was - so the check passes and every later stage
        # works on stale geometry. Measured: a SyntaxError in the extract script (introduced by a blanket
        # path replacement, see the docstring note) made the extract fail on every vehicle, and two of them
        # still reported success off files written a day earlier. Removing the target first is what makes
        # "the output exists" mean "this run produced it".
        if (Test-Path $src) { Remove-Item $src -Force }
        $log = Join-Path $OutDir "$car-0-extract.log"
        $extractArgs = @("--blend", $Master, "--object", $car, "--output", $src)
        if ($CarSources.ContainsKey($car)) {
            $extractArgs = @("--blend", $CarSources[$car].Blend, "--object", $CarSources[$car].Object,
                             "--output", $src, "--rename-to", $car)
            Write-Host "  0/5 extract  from $($CarSources[$car].Blend) object '$($CarSources[$car].Object)'" -ForegroundColor DarkGray
        }
        & $Blender --background --factory-startup --python-exit-code 1 --python (Join-Path $Scripts "extract-weapon-source.py") -- @extractArgs *> $log
        $code = $LASTEXITCODE
        $logText = (Get-Content $log -Raw -ErrorAction SilentlyContinue)
        if ($code -ne 0 -or -not (Test-Path $src) -or $logText -notmatch "DONE_EXTRACT") {
            Write-Host "  0/5 extract  FAILED (exit $code) - see $log" -ForegroundColor Red
            Get-Content $log -ErrorAction SilentlyContinue | Select-Object -Last 4 | ForEach-Object { Write-Host "               $_" -ForegroundColor DarkRed }
            $results += [pscustomobject]$status
            if ($StopAfterFirst) { break } else { continue }
        }
        $line = (Select-String -Path $log -Pattern "EXTRACT verts=" | Select-Object -Last 1).Line
        $status.extracted = if ($line -match "verts=(\d+)") { [int]$Matches[1] } else { 0 }
        Write-Host "  0/5 extract  $($line -replace '^EXTRACT\s*','')" -ForegroundColor Green
    }

    # ---- 1. fill holes
    # DELETE THE STALE OUTPUT FIRST: an exit-0 stage that writes nothing must not leave an older file to satisfy the check.
    if (Test-Path $filled) { Remove-Item $filled -Force }
    $log = Join-Path $OutDir "$car-1-fill.log"
    & $Blender -b --factory-startup --python-exit-code 1 --python (Join-Path $Scripts "fill-mesh-holes.py") -- `
        --blend $src --object $car --out $filled *> $log
    $code = $LASTEXITCODE
    $b = (Select-String -Path $log -Pattern "before:" | Select-Object -Last 1).Line
    $a = (Select-String -Path $log -Pattern "after:"  | Select-Object -Last 1).Line
    if ($code -ne 0 -or -not (Test-Path $filled)) {
        Write-Host "  1/5 fill     FAILED (exit $code) - see $log" -ForegroundColor Red
        $results += [pscustomobject]$status; continue
    }
    $status.holes = if ($b -match "boundary edge\(s\) over (\d+) loop") { $Matches[1] } else { "?" }
    Write-Host "  1/5 fill     $($b -replace '^\[fill\]\s*','')" -ForegroundColor Green
    Write-Host "               $($a -replace '^\[fill\]\s*','')" -ForegroundColor Green

    # ---- 2. scale to real-world length (before the split - the scaler takes one object)
    $work = $filled
    if ($CarLengths.ContainsKey($car)) {
        $len = $CarLengths[$car]
        # DELETE THE STALE OUTPUT FIRST, for the same measured reason as stage 0: this stage's only success
        # test is "does $scaled exist", so a failed run would otherwise pass off the PREVIOUS run's file and
        # every later stage would run on old geometry, reporting DONE while shipping it. Removing the target
        # first is what makes "the output exists" mean "this run produced it".
        if (Test-Path $scaled) { Remove-Item $scaled -Force }
        $log = Join-Path $OutDir "$car-2-scale.log"
        & $Blender -b --factory-startup --python-exit-code 1 --python (Join-Path $Scripts "scale-prop.py") -- `
            --blend $filled --object $car --target-length $len --out $scaled *> $log
        $code = $LASTEXITCODE
        if ($code -eq 0 -and (Test-Path $scaled)) {
            $line = (Select-String -Path $log -Pattern "spans after" | Select-Object -Last 1).Line
            $status.length = "$len m"
            Write-Host "  2/5 scale    to $len m -> $($line -replace '^\[scale\]\s*','')" -ForegroundColor Green
            $work = $scaled
        } else {
            # A car that could not be scaled is a unit-cube toy in a real world - the exact thing $CarLengths
            # exists to prevent - so it FAILS here, like every other stage. Falling through left `$work` on the
            # filled (unscaled) blend, and every later stage then succeeded on it: `DONE <car>` in green, a
            # blank `length` cell, and exit 0. `$status.ok` stays $false, so the table and the exit code below
            # report it; the other cars still run.
            Write-Host "  2/5 scale    FAILED (exit $code) - see $log" -ForegroundColor Red
            Get-Content $log -ErrorAction SilentlyContinue | Select-Object -Last 4 | ForEach-Object { Write-Host "               $_" -ForegroundColor DarkRed }
            $status.length = "FAILED"
            $results += [pscustomobject]$status; continue
        }
    } else {
        Write-Host "  2/5 scale    NO LENGTH FOR '$car' in `$CarLengths - left unscaled (it is a unit-cube export)" -ForegroundColor Yellow
        $status.length = "UNSCALED"
    }

    # ---- 3. split wheels. Always dry-run first: the split is only valid if exactly four wheels are found,
    # and the dry run is what proves that before anything is written.
    $log = Join-Path $OutDir "$car-3-split.log"
    & $Blender -b --factory-startup --python-exit-code 1 --python (Join-Path $Scripts "split-car-wheels.py") -- `
        --blend $work --object $car --out $split --dry-run *> $log
    $code = $LASTEXITCODE
    # The trailing `\S+\s+centre=` matters: the stage also prints a summary line starting
    # "[split] wheel geometry = ...", which a looser "^\[split\] wheel " pattern counts as a fifth wheel.
    # Measured - it reported "found 5 of 4 wheels" on a split that was perfectly good.
    $wheelLines = Select-String -Path $log -Pattern "^\[split\] wheel \S+\s+centre="
    # HOW MANY WHEELS IS READ FROM WHAT THE SPLITTER CHOSE, not hardcoded. A motorcycle has two, and
    # requiring four rejected a perfectly good Harley split - the bike layout had already auto-detected
    # itself, and the runner threw it away one stage later.
    $layoutLine = Select-String -Path $log -Pattern "chosen layout: (\w+)" | Select-Object -Last 1
    $layout = if ($layoutLine -and $layoutLine.Line -match "chosen layout: (\w+)") { $Matches[1] } else { "?" }
    $expectedWheels = if ($layout -eq "bike") { 2 } else { 4 }
    $warn = (Select-String -Path $log -Pattern "WARNING" | Select-Object -Last 1).Line
    if ($code -ne 0 -or $wheelLines.Count -ne $expectedWheels) {
        Write-Host "  3/5 split    FAILED (exit $code): layout '$layout' expects $expectedWheels wheel(s), found $($wheelLines.Count) - see $log" -ForegroundColor Red
        Get-Content $log | Select-String -Pattern "FAIL|REJECTED|group " | Select-Object -First 14 | ForEach-Object { Write-Host "               $_" -ForegroundColor DarkRed }
        $results += [pscustomobject]$status; continue
    }
    $wheelLines | ForEach-Object { Write-Host "  3/5 split    $($_.Line -replace '^\[split\]\s*','')" -ForegroundColor Green }
    Write-Host "  3/5 split    layout=$layout, $expectedWheels wheel(s)" -ForegroundColor Green
    if ($warn) { Write-Host "               $($warn -replace '^\[split\]\s*','')" -ForegroundColor Yellow }
    $status.wheels = "$expectedWheels"

    if (-not $DryRun) {
        # DELETE THE STALE OUTPUT FIRST: an exit-0 stage that writes nothing must not leave an older file to satisfy the check.
        if (Test-Path $split) { Remove-Item $split -Force }
        $log = Join-Path $OutDir "$car-3-split-run.log"
        & $Blender -b --factory-startup --python-exit-code 1 --python (Join-Path $Scripts "split-car-wheels.py") -- `
            --blend $work --object $car --out $split *> $log
        $code = $LASTEXITCODE
        if ($code -ne 0 -or -not (Test-Path $split)) {
            Write-Host "  3/5 split    FAILED to write (exit $code) - see $log" -ForegroundColor Red
            $results += [pscustomobject]$status; continue
        }
    }

    # ---- 4-5. DECIMATE + EXPORT, once per LOD tier.
    #
    # The LOD chain is derived from ONE source, not generated separately. Two separately generated models
    # would be different vehicles - different rack detail, different panels, different texture - and the
    # distance at which the swap happens would show it. Decimating one source gives identical geometry at
    # every tier, which is what makes a transition invisible.
    #
    # The wheel budget SCALES with the tier. It used to be a fixed 300, which is right for a 4k prop and
    # wrong at both ends: at a 10k hero budget the wheels are the most eye-catching part of a vehicle and
    # 300 leaves them visibly faceted, and at a 1k background budget 300 per wheel would be most of the
    # whole car. `-WheelShare` is the fraction of the tier's budget that goes to EACH wheel.
    #
    # LOD0 keeps the wheels separate so they can rotate. Below that they are joined, because five objects
    # is five draw calls and wheel pivots stop mattering at distance.
    foreach ($lod in $LodSet) {
        $decimated = Join-Path $OutDir "$car`_$($lod.Name).blend"
        $fbx = Join-Path $ExportDir "$car`_$($lod.Name).fbx"
        $texDir = Join-Path $ExportDir "textures\$car"

        # 200 per wheel is a FLOOR, not a preference. Measured: at an 80-tri target the Jeep's wheels came
        # back with 19-37% bounding-box drift - shredded, not simplified - and a wheel is the first part of
        # a car to break under reduction because it is the only true circle on it.
        $wheelTris = [Math]::Max(200, [int]($lod.Tris * $WheelShare))
        $bodyTris = [Math]::Max(150, $lod.Tris - (4 * $wheelTris))
        # The cap is derived from the BODY's budget, not the tier's - it is applied to the body and to each
        # wheel separately, so deriving it from the total would over-count the wheels four times over.
        $maxParts = [Math]::Max(8, [int]($bodyTris / $PartBudget))

        # A tier where the body gets less than ONE wheel is a tier that cannot work, whatever the part cap.
        # Said out loud, because the failure is a shredded mesh rather than an error and it is easy to read
        # the achieved triangle count as success.
        if ($bodyTris -lt $wheelTris) {
            Write-Host ("  !! $($lod.Name) budget $($lod.Tris) leaves the body $bodyTris tris against $wheelTris PER WHEEL - " +
                        "the body will shred. Raise the tier to about $((5 * $wheelTris)) or more.") -ForegroundColor Red
        }

        if ($DryRun) {
            Write-Host ("  {0}  {1,-5} target {2,6} tris (body {3} + 4 x {4})  max {5} parts  wheels={6}" -f `
                "$($lod.Index + 3)/$($LodSet.Count + 3)", $lod.Name, $lod.Tris, $bodyTris, $wheelTris, $maxParts, $WheelMode) -ForegroundColor DarkGray
            # The table reports LOD0 - the tier that defines the asset. Reporting the LAST tier instead says
            # a 10k hero is a 1k car, and in a dry run `ok` was never set at all because only index 0 sets it.
            if ($lod.Index -eq 0) { $status.trisAfter = $lod.Tris; $status.ok = $true }
            continue
        }

        # DELETE THE STALE OUTPUT FIRST: an exit-0 stage that writes nothing must not leave an older file to satisfy the check.
        if (Test-Path $decimated) { Remove-Item $decimated -Force }
        $log = Join-Path $OutDir "$car-4-decimate-$($lod.Name).log"
        & $Blender -b --factory-startup --python-exit-code 1 --python (Join-Path $Scripts "decimate-car.py") -- `
            --blend $split --out $decimated --body-tris $bodyTris --wheel-tris $wheelTris `
            --max-parts $maxParts --dissolve-angle $DissolveAngle *> $log
        $code = $LASTEXITCODE
        if ($code -ne 0 -or -not (Test-Path $decimated)) {
            Write-Host "  $($lod.Name)  decimate FAILED (exit $code) - see $log" -ForegroundColor Red
            # A FAILED TIER FAILS THE CAR. LOD0 succeeding was the only thing that set `ok`, so this `continue`
            # left the car green: COMPLETE printed, the run exited 0, and the table's LOD0 numbers agreed with
            # the short chain. Carry the tier that did not export into the status and the exit code.
            $status.ok = $false
            $status.lodFail = if ($status.lodFail) { "$($status.lodFail),$($lod.Name)" } else { $lod.Name }
            # The drift gate fails by exit code, so its reason exists only inside the redirected log. Echo the
            # offending lines: "FAILED (exit 1)" says nothing about which object drifted or by how much, and
            # the operator is looking at this line, not at a JSON nobody opens.
            if (Test-Path $log) {
                Select-String -Path $log -Pattern "!! WARNING|!! FAILED" | ForEach-Object {
                    Write-Host "    $($_.Line.Trim())" -ForegroundColor Red
                }
            }
            continue
        }
        $tot = (Select-String -Path $log -Pattern "TOTAL (\d+) -> (\d+)" | Select-Object -Last 1)
        $trisTxt = if ($tot -and $tot.Line -match "TOTAL (\d+) -> (\d+)") { "$($Matches[1]) -> $($Matches[2]) tris" } else { "?" }

        $log = Join-Path $ExportDir "$car-5-export-$($lod.Name).log"
        # THE ARGUMENT ARRAY IS BUILT EXPLICITLY, and that is not a style choice.
        #
        # The obvious `$joinArg = if ($join) { @("--join") } else { @() }` followed by `@joinArg` FAILS, and
        # the error does not look like a PowerShell problem at all:
        #
        #     export-car-fbx: error: unrecognized arguments: - - j o i n
        #
        # A single-element array assigned from an `if` expression is unrolled to a plain string, so `@joinArg`
        # splatted the six CHARACTERS of "--join" as six separate arguments. Building the array and
        # appending is immune, because `+=` keeps it an array.
        $exportArgs = @("--blend", $decimated, "--fbx", $fbx, "--name", $car,
                        "--save-blend", $decimated)
        if ($texDir) { $exportArgs += @("--textures", $texDir) }
        if ($WheelMode -eq "join") { $exportArgs += "--join" }
        if ($WheelMode -eq "parent") { $exportArgs += "--parent-wheels" }
        # DELETE THE STALE OUTPUT FIRST, for the same measured reason as stages 0 and 2 - and here it matters
        # most: the FBX is the DELIVERABLE, not an intermediate that a later stage re-reads. A crashed export
        # can leave a truncated .fbx that `Test-Path` accepts, and nothing downstream can tell it from a
        # complete one; the exit code fails the run but would leave that corpse looking publishable.
        if (Test-Path $fbx) { Remove-Item $fbx -Force }
        & $Blender -b --factory-startup --python-exit-code 1 --python (Join-Path $Scripts "export-car-fbx.py") -- @exportArgs *> $log
        $code = $LASTEXITCODE
        if ($code -ne 0 -or -not (Test-Path $fbx)) {
            Write-Host "  $($lod.Name)  export FAILED (exit $code) - see $log" -ForegroundColor Red
            # Same as the decimate branch: the tier is part of the car's result, so a missing FBX must not
            # leave `ok` true off an earlier tier.
            $status.ok = $false
            $status.lodFail = if ($status.lodFail) { "$($status.lodFail),$($lod.Name)" } else { $lod.Name }
            continue
        }
        $line = (Select-String -Path $log -Pattern "WROTE .*objects=" | Select-Object -Last 1).Line
        $struct = (Select-String -Path $log -Pattern "parented \d+ object|joined \d+ objects" | Select-Object -Last 1).Line
        Write-Host "  $($lod.Name)  $trisTxt  ->  $((Split-Path $fbx -Leaf))  $($line -replace '^\[carfbox\]\s*WROTE\s*\S+\s*','')" -ForegroundColor Green
        if ($struct) { Write-Host "        $($struct -replace '^\[carfbox\]\s*','')" -ForegroundColor DarkGray }
        if ($lod.Index -eq 0) {
            $status.ok = $true
            if ($tot -and $tot.Line -match "TOTAL (\d+) -> (\d+)") {
                $status.trisBefore = [int]$Matches[1]; $status.trisAfter = [int]$Matches[2]
            }
            if ($line -match "objects=(\d+)") { $status.objects = [int]$Matches[1] }
        }
    }

    $results += [pscustomobject]$status
    if ($status.ok) {
        Write-Host "  DONE $car" -ForegroundColor Green
    } else {
        # `DONE` in green is what the green-job read was made of, so it is only printed for a car whose every
        # requested tier exported. The missing tier is named here as well as in its own stage line.
        Write-Host "  INCOMPLETE $car - $($status.lodFail) did not export; the LOD chain is short" -ForegroundColor Red
    }
}

Write-Host ""
Write-Host "CAR PIPELINE COMPLETE" -ForegroundColor Green
$results | Format-Table -AutoSize

$failed = @($results | Where-Object { -not $_.ok })
if ($failed.Count -gt 0) {
    Write-Host "FAILED: $(($failed | ForEach-Object { $_.car }) -join ', ')" -ForegroundColor Red
    if (-not $KeepRunning) { exit 2 }
}
