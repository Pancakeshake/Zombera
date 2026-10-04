# Diff the bone names UMA declares in its TPose assets against the bone names of the rig we
# author garments against (dumped from Blender into bone-compare.json).
#
# Reads only; writes uma-export/rig-name-diff.txt.

$ErrorActionPreference = 'Stop'

$dump   = 'A:\Zombera\artifacts\jobs\artifacts\uma-export\unity-rig-dump.txt'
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

foreach ($path in ($sections.Keys | Sort-Object)) {
    $tp = @($sections[$path])
    if ($tp.Count -eq 0) { continue }

    $tpset  = New-Object System.Collections.Generic.HashSet[string]
    foreach ($n in $tp) { [void]$tpset.Add($n) }
    $workset = New-Object System.Collections.Generic.HashSet[string]
    foreach ($n in $workBones) { [void]$workset.Add($n) }

    $inTpOnly  = @($tp | Where-Object { -not $workset.Contains($_) } | Sort-Object -Unique)
    $inWorkOnly = @($workBones | Where-Object { -not $tpset.Contains($_) } | Sort-Object -Unique)
    $shared = 0
    foreach ($n in $workBones) { if ($tpset.Contains($n)) { $shared++ } }

    Add-Line ("--- " + (Split-Path $path -Leaf) + " ---")
    Add-Line ("  declared=" + $tp.Count + "  ours=" + $workBones.Count + "  shared=" + $shared)
    Add-Line ("  in TPose only (" + $inTpOnly.Count + "): " + (($inTpOnly -join ', ') -replace '^$', '(none)'))
    Add-Line ("  in ours only  (" + $inWorkOnly.Count + "): " + (($inWorkOnly -join ', ') -replace '^$', '(none)'))
    Add-Line ""
}

$text = $sb.ToString()
Set-Content -Path $out -Value $text -Encoding UTF8
Write-Output $text
