# ExportOutfitSet.ps1
# Export the whole clothing set out of Master_with_UMA.blend: seven garments per gender, twelve items.
#
# WHY A SCRIPT AND NOT TWELVE TYPED COMMANDS. The exporter takes ELEVEN arguments of which four decide
# whether the result is usable at all (--mesh, --armature, --body, --align-body), and the male and female
# rigs differ in every one of them. Typing that twelve times is how an item quietly gets the other gender's
# armature and exports a garment that renders at the wrong scale.
#
# THE MANIFEST IS THE PRODUCT. One row per EXPORTED item is written to AgentScripts/outfits.txt, which is what the
# Unity side reads - the Blender args and the pipeline inputs cannot drift apart because they come from the
# same table.
#
# TWO THINGS THIS ENCODES THAT COST REAL DEBUGGING TIME:
#   * the boots are TWO objects per gender (`Camo_boots_M` + `Camo_boots_M_Left`). Exporting the named one
#     alone ships half a pair and nothing complains; --mesh takes a comma list and joins them.
#   * a backpack must be RIGID-BOUND to one bone. Soft-weighted to glutes, spine and shoulders it shears
#     whenever the worn pose differs from the authored rest, and a pack cannot bend.
#
# USAGE
#   powershell -File scripts\blender\ExportOutfitSet.ps1
#   powershell -File scripts\blender\ExportOutfitSet.ps1 -Only White_Shirt_F,Camo_Hat_M
param(
    [string]$Blend = 'C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend',
    [string]$OutRoot = 'A:\Zombera\master-shirt-export\outfits',
    [string]$MaleBodyJson = 'A:\Zombera\master-shirt-export\uma-body.json',
    [string]$FemaleBodyJson = 'A:\Zombera\master-shirt-export\uma-body-female.json',
    [string]$ManifestPath = 'A:\Zombera\AgentScripts\outfits.txt',
    [string[]]$Only = @()
)

# `powershell -File ... -Only A,B` delivers the comma list as ONE string (the -File parser does not split it
# into a [string[]]), so the documented multi-item form matched no item at all; split it before the filter.
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

# NOT 'Stop'. Blender writes deprecation warnings to stderr on every run (and this script was killed by
# one: "'Material.use_nodes' is expected to be removed in Blender 6.0"). With ErrorActionPreference=Stop
# a native command's stderr becomes a TERMINATING NativeCommandError, so the first warning aborted the
# whole set before a single garment had exported. Failures are raised explicitly below instead.
$ErrorActionPreference = 'Continue'
$blender = 'C:\Program Files\Blender Foundation\Blender 5.1\blender.exe'
$exporter = 'A:\Zombera\scripts\blender\ExportShirtShellToBody.py'

if (-not (Test-Path $blender)) { throw "blender not found: $blender" }
if (-not (Test-Path $Blend)) { throw "master blend not found: $Blend" }
if (-not (Test-Path $MaleBodyJson)) { throw "male body json missing - run ExportUmaBodyJson.RunAll first" }
if (-not (Test-Path $FemaleBodyJson)) { throw "female body json missing - run ExportUmaBodyJson.RunAll first" }

# THE FULL BLENDER OUTPUT IS KEPT, per item. The exporter prints a Python traceback WITHOUT the
# '[shirt-shell]' prefix, so filtering the stream in place (the old behaviour) discarded the only text that
# names a failure and there was no log to fall back on. Only the prefixed lines are echoed; on failure the
# log tail is quoted, which is what the sibling orchestrators do with `*> $log`.
function Write-BlenderLogTail($path) {
    if (-not (Test-Path -LiteralPath $path)) { return }
    Write-Host ("    blender log: {0}" -f $path)
    Get-Content -LiteralPath $path -Tail 24 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host ('    ' + $_) }
}

# item | wardrobe slot | source race | blend mesh object(s) | armature | reference body | rigid bone
#
# FIVE ITEMS PER GENDER, NOT SIX. The master was re-authored so the pack and its harness are ONE object
# (`Backpack_M` = 2,562 verts, the old 1,783-vert pack plus the 779-vert straps) and the two boots are ONE
# object (`Camo_boots_M` = 517 verts). A garment that is one object in the blend must be one ITEM in the
# pipeline: exporting the straps separately as well would equip the same geometry twice, and two recipes in
# the `Shoulders` slot cannot both exist anyway - UMA keys its wardrobe by slot.
#
# `--mesh` still takes a comma list because a garment MAY be split across objects (the pack was, before the
# join), but nothing here needs it now. Exporting only the named object is silent about the rest - that is
# how half a backpack shipped once - so if a future master splits an item again, add it here.
$items = @(
    @{ Item = 'White_Shirt_M'; Slot = 'Chest';  Race = 'HumanMale'; Mesh = 'White_Shirt_M'; Armature = 'Hips';        Body = 'UMA_Human_Male';   Rigid = '' }
    @{ Item = 'Camo_Pants_M';  Slot = 'Legs';   Race = 'HumanMale'; Mesh = 'Camo_Pants_M';  Armature = 'Hips';        Body = 'UMA_Human_Male';   Rigid = '' }
    @{ Item = 'Camo_Boots_M';  Slot = 'Feet';   Race = 'HumanMale'; Mesh = 'Camo_boots_M';  Armature = 'Hips';        Body = 'UMA_Human_Male';   Rigid = '' }
    @{ Item = 'Camo_Hat_M';    Slot = 'Helmet'; Race = 'HumanMale'; Mesh = 'Camo_Hat_M';    Armature = 'Hips';        Body = 'UMA_Human_Male';   Rigid = '' }
    @{ Item = 'Backpack_M';    Slot = 'Cape';   Race = 'HumanMale'; Mesh = 'Backpack_M';    Armature = 'Hips';        Body = 'UMA_Human_Male';   Rigid = 'Spine1Adjust' }

    @{ Item = 'White_Shirt_F'; Slot = 'Chest';  Race = 'HumanFemale'; Mesh = 'White_Shirt_F'; Armature = 'Hips_Female'; Body = 'UMA_Human_Female'; Rigid = '' }
    @{ Item = 'Camo_Pants_F';  Slot = 'Legs';   Race = 'HumanFemale'; Mesh = 'Camo_Pants_F';  Armature = 'Hips_Female'; Body = 'UMA_Human_Female'; Rigid = '' }
    @{ Item = 'Camo_Boots_F';  Slot = 'Feet';   Race = 'HumanFemale'; Mesh = 'Camo_boots_F';  Armature = 'Hips_Female'; Body = 'UMA_Human_Female'; Rigid = '' }
    @{ Item = 'Camo_Hat_F';    Slot = 'Helmet'; Race = 'HumanFemale'; Mesh = 'Camo_Hat_F';    Armature = 'Hips_Female'; Body = 'UMA_Human_Female'; Rigid = '' }
    @{ Item = 'Backpack_F';    Slot = 'Cape';   Race = 'HumanFemale'; Mesh = 'Backpack_F';    Armature = 'Hips_Female'; Body = 'UMA_Human_Female'; Rigid = 'Spine1Adjust' }
)

# THE MANIFEST DESCRIBES WHAT WAS ACTUALLY EXPORTED. Rows are added per successful export in the loop below,
# not from `$items`: a `-Only` run must not list the nine FBX it did not produce, and a failed item must not
# leave a row naming a stale file - UmaOutfitSetRunner refuses the WHOLE set on one missing FBX.
$manifest = New-Object System.Collections.Generic.List[string]
$manifest.Add('# item|wardrobeSlot|sourceRace|exportFbx|textureDir')

$results = @()
foreach ($row in $items) {
    if ($Only.Count -gt 0 -and ($Only -notcontains $row.Item)) { continue }

    $item = $row.Item
    $out = Join-Path $OutRoot $item
    $json = if ($row.Race -eq 'HumanFemale') { $FemaleBodyJson } else { $MaleBodyJson }
    $args = @(
        '--blend', $Blend
        '--mesh', $row.Mesh
        '--armature', $row.Armature
        '--body', $row.Body
        '--align-body', $json
        '--outdir', $out
        '--stem', $item
        '--textures', (Join-Path $out 'textures')
        '--clearance', '0'
        '--report', ($item + '-export.json')
    )
    if ($row.Rigid) { $args += @('--rigid-bone', $row.Rigid) }

    Write-Host ("=== {0,-20} slot={1,-10} race={2}" -f $item, $row.Slot, $row.Race)
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $logPath = Join-Path $out ($item + '-export.log')
    $reportPath = Join-Path $out ($item + '-export.json')
    # The exporter writes the report in a `finally`; a report left by the PREVIOUS run must not be read as this
    # run's result when the process dies before that (a crash, a bad --report value, an import failure).
    Remove-Item -LiteralPath $reportPath -ErrorAction SilentlyContinue
    $blenderOutput = & $blender --background --factory-startup --python $exporter -- @args 2>&1
    $blenderOutput | ForEach-Object { $_.ToString() } | Set-Content -Path $logPath -Encoding UTF8
    $lines = $blenderOutput | Select-String -Pattern '^\[shirt-shell\]' | ForEach-Object { $_.Line }
    $lines | Select-String -Pattern 'solved frame|joined |rigid-bound|signed fit PLACED|re-import|check .* FAIL|DONE|WARNING|Error' |
        ForEach-Object { Write-Host ('    ' + $_.Line) }

    if (-not (Test-Path $reportPath)) {
        Write-BlenderLogTail $logPath
        throw "no report written for $item - the export died before the finally block (log: $logPath)"
    }
    $report = Get-Content $reportPath -Raw | ConvertFrom-Json
    # NO $LASTEXITCODE GATE, deliberately: the report JSON is the verdict (it names the failed checks and
    # carries the measurements), so the exporter's sys.exit(0 if ok else 1) is inert for this caller.
    # A raised stage writes the report with no `checks`, and the traceback in the log is then the only reason.
    if (-not $report.ok -and -not $report.checks) { Write-BlenderLogTail $logPath }

    $ok = [bool]$report.ok
    $results += [pscustomobject]@{
        Item      = $item
        Ok        = $ok
        Verts     = $report.verify.vertices
        Residual  = $report.align_body.residual_m
        FitMedian = $report.fit_placed.median_m
        FitMax    = $report.fit_placed.max_m
        Inside    = $report.fit_placed.fraction_inside
        Bones     = $report.verify.bones
        Bytes     = $report.written.bytes
        Failed    = if ($report.checks) { ($report.checks.PSObject.Properties | Where-Object { -not $_.Value } | ForEach-Object { $_.Name }) -join ',' } else { 'no checks' }
    }

    if ($ok) {
        $manifest.Add(('{0}|{1}|{2}|{3}\{0}\{0}.fbx|{3}\{0}\textures' -f $row.Item, $row.Slot, $row.Race, $OutRoot))
    }
}

if ($results.Count -eq 0) { throw "no item was exported (check -Only) - manifest left unchanged: $ManifestPath" }
$manifest -join "`n" | Set-Content -Path $ManifestPath -Encoding UTF8
Write-Host "`nmanifest -> $ManifestPath ($($manifest.Count - 1) item(s) exported ok)"
Write-Host "`n=== SUMMARY ==="
$results | Format-Table -AutoSize | Out-String -Width 200 | Write-Host

$bad = $results | Where-Object { -not $_.Ok }
if ($bad) {
    Write-Host "FAILED: $($bad.Count) item(s):"
    $bad | ForEach-Object { Write-Host ("  {0}: {1}" -f $_.Item, $_.Failed) }
    exit 2
}
Write-Host "ALL EXPORTS OK ($($results.Count) item(s))"
