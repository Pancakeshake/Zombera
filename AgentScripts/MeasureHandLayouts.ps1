# MeasureHandLayouts.ps1
# Reads the hand-authored layout prefabs under Prop_Placement (which are prefabs OF prefab
# instances) and prints, for every placed prop: its room-local pose and the resulting gaps
# to each room edge, so the seating rule the user authored can be read off the data.
#
# Pure file parsing - does not touch Unity and does not write anything to Assets/.

param(
    [string]$LayoutRoot = 'A:\Zombera\Assets\02_Shared\Prefabs\Prop_Placement',
    [string]$MetaRoots  = @('A:\Zombera\Assets\02_Shared\Prefabs\Props_Per_Room',
                            'A:\Zombera\Assets\02_Shared\Prefabs\Props Library'),
    [string]$PaletteDir = 'A:\Zombera\Assets\02_Shared\ScriptableObjects\Buildings\Props'
)

$ErrorActionPreference = 'Stop'

# ---- guid -> prefab name, for resolving m_SourcePrefab of each instance ------------------
$guidToName = @{}
foreach ($mr in $MetaRoots) {
    if (-not (Test-Path $mr)) { continue }
    foreach ($meta in Get-ChildItem $mr -Recurse -Filter *.prefab.meta) {
        $line = Select-String -Path $meta.FullName -Pattern '^guid: (\w+)' -List
        if ($line) { $guidToName[$line.Matches[0].Groups[1].Value] = $meta.Name -replace '\.prefab\.meta$','' }
    }
}

# ---- measured geometry per prop, from the palettes --------------------------------------
$geo = @{}
foreach ($pal in Get-ChildItem $PaletteDir -Filter *.asset) {
    $lines = Get-Content $pal.FullName
    $cur = $null
    foreach ($l in $lines) {
        if ($l -match '^  - prefabName: (.+)$') { $cur = $Matches[1].Trim(); $geo[$cur] = [ordered]@{ Palette=$pal.BaseName } ; continue }
        if (-not $cur) { continue }
        if ($l -match '^    (run|protrusion|behindPivot|belowPivot|mountHeight|minDepth|maxDepth|minAlongRun|maxAlongRun|wallBacked|frontIsNegativeZ|role): (.+)$') {
            $geo[$cur][$Matches[1]] = $Matches[2].Trim()
        }
    }
}

function Get-EulerY([string]$body) {
    $m = [regex]::Match($body, 'propertyPath: m_LocalEulerAnglesHint\.y\s*\r?\n\s*value: ([-\d.e]+)')
    if ($m.Success) { return [double]$m.Groups[1].Value }
    $q = [regex]::Match($body, 'propertyPath: m_LocalRotation\.([xyzw])\s*\r?\n\s*value: ([-\d.e]+)')
    return 0
}

# ---- walk every layout prefab -----------------------------------------------------------
foreach ($f in Get-ChildItem $LayoutRoot -Recurse -Filter *.prefab | Sort-Object FullName) {
    $label = $f.FullName.Replace("$LayoutRoot\", '')
    $txt = Get-Content $f.FullName -Raw

    $rows = @()
    foreach ($m in [regex]::Matches($txt, '(?ms)^--- !u!\d+ &(\d+)\r?\nPrefabInstance:\r?\n(.*?)(?=^--- |\z)')) {
        $body = $m.Groups[2].Value

        $srcGuid = if ($body -match 'm_SourcePrefab: \{fileID: \d+, guid: (\w+)') { $Matches[1] } else { $null }
        $srcName = if ($srcGuid -and $guidToName.ContainsKey($srcGuid)) { $guidToName[$srcGuid] } else { "<unknown:$srcGuid>" }

        $vals = @{}
        foreach ($mm in [regex]::Matches($body, 'propertyPath: (m_LocalPosition\.[xyz]|m_LocalRotation\.[xyzw]|m_LocalEulerAnglesHint\.[xyz])\s*\r?\n\s*value: ([-\d.e]+)')) {
            $vals[$mm.Groups[1].Value] = [double]$mm.Groups[2].Value
        }
        if ($vals.Count -eq 0) { continue }

        $px = if ($vals.ContainsKey('m_LocalPosition.x')) { $vals['m_LocalPosition.x'] } else { 0 }
        $py = if ($vals.ContainsKey('m_LocalPosition.y')) { $vals['m_LocalPosition.y'] } else { 0 }
        $pz = if ($vals.ContainsKey('m_LocalPosition.z')) { $vals['m_LocalPosition.z'] } else { 0 }
        $yaw = if ($vals.ContainsKey('m_LocalEulerAnglesHint.y')) { $vals['m_LocalEulerAnglesHint.y'] } else { 0 }

        $rows += [pscustomobject]@{ Name=$srcName; X=$px; Y=$py; Z=$pz; Yaw=$yaw }
    }

    "`n=== $label   (instances=$($rows.Count)) ==="
    if ($rows.Count -eq 0) { "  (no prop instances)"; continue }

    $rows = $rows | Sort-Object Name
    foreach ($r in $rows) {
        $g = $geo[$r.Name]
        $extra = ''
        if ($g) {
            $md = [double]$g['minDepth']; $xd = [double]$g['maxDepth']
            $ml = [double]$g['minAlongRun']; $xl = [double]$g['maxAlongRun']
            $bp = [double]$g['belowPivot']
            $extra = ("  depth[{0,6:N3}..{1,6:N3}] run[{2,6:N3}..{3,6:N3}] below={4,6:N3} wallBacked={5} frontNegZ={6}" -f `
                $md,$xd,$ml,$xl,$bp,$g['wallBacked'],$g['frontIsNegativeZ'])
        } else { $extra = '  (no palette measurement)' }
        "  {0,-26} pos=({1,7:N3},{2,7:N3},{3,7:N3}) yaw={4,6:N1}{5}" -f $r.Name,$r.X,$r.Y,$r.Z,$r.Yaw,$extra
    }
}
