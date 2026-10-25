# Diff the bone names UMA declares in its TPose assets against the bone names of the rig we
# author garments against (dumped from Blender into bone-compare.json).
#
# Reads only; writes uma-export/rig-name-diff.txt.

$ErrorActionPreference = 'Stop'

$dump   = 'A:\Zombera\artifacts\uma-export\unity-rig-dump.txt'
$json   = 'A:\Zombera\artifacts\uma-export\bone-compare.json'
$out    = 'A:\Zombera\artifacts\uma-export\rig-name-diff.txt'

if (-not (Test-Path $dump)) { throw "missing $dump" }
if (-not (Test-Path $json)) { throw "missing $json" }

# --- our authored rig's 153 bone names, from the Blender comparison ------------
$data = Get-Content $json -Raw | ConvertFrom-Json
$workArm = $data._work_armature
$workBones = @($data.work.armatures.$workArm.bones)

# --- parse each "--- tpose <path> ---" block out of the Unity dump ------------
$sections = @{}
$current = $null
$inBones = $false

foreach ($line in Get-Content $dump) {
    if ($line -match '^--- tpose (.+) ---$') {
        $current = $Matches[1].Trim()
        $sections[$current] = New-Object System.Collections.Generic.List[string]
        $inBones = $false
        continue
    }
    if ($null -eq $current) { continue }
    if ($line -match '^  boneInfo names') { $inBones = $true; continue }
    if ($line -match '^  humanInfo')      { $inBones = $false; continue }
    if ($line -match '^  chunkBytes=')    { $inBones = $false; continue }
    if ($inBones -and $line -match '^    (\S.*)$') {
        $sections[$current].Add($Matches[1].Trim())
    }
}

$sb = New-Object System.Text.StringBuilder
function Add-Line([string]$t) { [void]$sb.AppendLine($t) }

Add-Line "RIG NAME DIFF -- UMA declared TPose vs our authored rig"
Add-Line ("=" * 72)
Add-Line ""
Add-Line ("our authored rig : armature='$workArm'  bones=" + $workBones.Count)
Add-Line ""

# UMA adds these bones to every race's TPose. They are not bones of the rig garments are
# authored against, so they belong on the TPose side of the diff and are not a disagreement.
#   Global, Position, Hips   UMA's wrapper chain, pinned at the avatar's feet (AGENTS.md).
#   <Race>_Unified           the race's own root bone.
#   <Race>_Unified(Clone)    the _Mecanim TPoses carry that root as a clone of itself.
#   UMA_<Race>_Rig           UMA's rig wrapper bone.
#   UMA_Human_<Race>         UMA's human wrapper bone.
$expectedUmaBones = @(
    'Global', 'Position', 'Hips',
    'Male_Unified', 'Male_Unified(Clone)', 'Female_Unified', 'Female_Unified(Clone)',
    'UMA_Male_Rig', 'UMA_Female_Rig', 'UMA_Human_Male', 'UMA_Human_Female'
)

$sectionsCompared = 0
$sectionsDiffer   = 0
$seenExpected     = New-Object System.Collections.Generic.HashSet[string]

foreach ($path in ($sections.Keys | Sort-Object)) {
    $tp = @($sections[$path])
    if ($tp.Count -eq 0) { continue }
    $sectionsCompared++

    $tpset  = New-Object System.Collections.Generic.HashSet[string]
    foreach ($n in $tp) { [void]$tpset.Add($n) }
    $workset = New-Object System.Collections.Generic.HashSet[string]
    foreach ($n in $workBones) { [void]$workset.Add($n) }

    $inTpOnly  = @($tp | Where-Object { -not $workset.Contains($_) } | Sort-Object -Unique)
    $inWorkOnly = @($workBones | Where-Object { -not $tpset.Contains($_) } | Sort-Object -Unique)
    $expectedHere = @($inTpOnly | Where-Object { $expectedUmaBones -contains $_ } | Sort-Object -Unique)
    $unexpected   = @($inTpOnly | Where-Object { $expectedUmaBones -notcontains $_ } | Sort-Object -Unique)
    foreach ($n in $expectedHere) { [void]$seenExpected.Add($n) }
    $shared = 0
    foreach ($n in $workBones) { if ($tpset.Contains($n)) { $shared++ } }

    Add-Line ("--- " + (Split-Path $path -Leaf) + " ---")
    Add-Line ("  declared=" + $tp.Count + "  ours=" + $workBones.Count + "  shared=" + $shared)
    Add-Line ("  expected UMA bones (" + $expectedHere.Count + "): " + (($expectedHere -join ', ') -replace '^$', '(none)'))
    Add-Line ("  in TPose only (" + $unexpected.Count + "): " + (($unexpected -join ', ') -replace '^$', '(none)'))
    Add-Line ("  in ours only  (" + $inWorkOnly.Count + "): " + (($inWorkOnly -join ', ') -replace '^$', '(none)'))
    Add-Line ""

    if ($unexpected.Count -gt 0 -or $inWorkOnly.Count -gt 0) { $sectionsDiffer++ }
}

# The expected list is an assertion, not a skip-list: any expected bone the dump no longer
# declares means the expectation itself is stale and must not pass silently.
$staleExpected = @($expectedUmaBones | Where-Object { -not $seenExpected.Contains($_) } | Sort-Object)

$text = $sb.ToString()
Set-Content -Path $out -Value $text -Encoding UTF8
Write-Output $text

if ($sectionsDiffer -gt 0 -or $staleExpected.Count -gt 0) {
    if ($sectionsDiffer -gt 0) {
        Write-Output ("FAILED: " + $sectionsDiffer + " of " + $sectionsCompared + " TPose section(s) disagree with the authored rig")
    }
    if ($staleExpected.Count -gt 0) {
        Write-Output ("FAILED: expected UMA bone(s) not declared by this dump: " + ($staleExpected -join ', '))
    }
    exit 1
}
Write-Output ("OK: " + $sectionsCompared + " TPose section(s) match the authored rig; only UMA's expected wrapper bones differ")

