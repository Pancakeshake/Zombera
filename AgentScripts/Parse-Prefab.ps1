param(
    [Parameter(Mandatory = $true)][string]$Path,
    [string]$Match = '^IntWall_',
    [string]$NotMatch = '',
    [switch]$ShowAll
)

# Reads a Unity .prefab YAML document directly, expanding nested PrefabInstances, and reports each
# matching object's WORLD transform. Independent of Unity's API and of any prefab-to-grid frame
# assumption: the numbers printed here are the numbers written in the file.

$lines = Get-Content -LiteralPath $Path
if (-not $lines) { throw "no lines read from $Path" }

# --- 1. Split the file into documents -------------------------------------
$docs = New-Object System.Collections.ArrayList
$cur = $null
foreach ($l in $lines) {
    if ($l -match '^--- !u!(\d+) &(\d+)') {
        if ($cur) { [void]$docs.Add($cur) }
        $cur = [pscustomobject]@{ Class = $Matches[1]; Id = $Matches[2]; Body = (New-Object System.Collections.ArrayList) }
        continue
    }
    if ($null -ne $cur) { [void]$cur.Body.Add($l) }
}
if ($cur) { [void]$docs.Add($cur) }
Write-Host "documents: $($docs.Count)"

# --- 2. Plain GameObjects and Transforms ----------------------------------
$goName = @{}
$trGo = @{}
$trLocal = @{}
$trFather = @{}

foreach ($d in $docs) {
    if ($d.Class -eq '1') {
        foreach ($b in $d.Body) { if ($b -match '^  m_Name: (.*)$') { $goName[$d.Id] = $Matches[1]; break } }
    }
    elseif ($d.Class -eq '4') {
        $x = 0.0; $y = 0.0; $z = 0.0
        foreach ($b in $d.Body) {
            if ($b -match '^  m_GameObject: \{fileID: (\d+)\}') { $trGo[$d.Id] = $Matches[1]; continue }
            if ($b -match '^  m_Father: \{fileID: (\d+)\}') { $trFather[$d.Id] = $Matches[1]; continue }
            if ($b -match '^  m_LocalPosition: \{x: ([^,]+), y: ([^,]+), z: ([^}]+)\}') {
                $x = [double]$Matches[1]; $y = [double]$Matches[2]; $z = [double]$Matches[3]
            }
        }
        $trLocal[$d.Id] = @($x, $y, $z)
    }
}

# --- 3. PrefabInstances ---------------------------------------------------
# Each one is an object whose name and local position are OVERRIDES inside m_Modifications; the source
# prefab asset is only needed for its identity, not its geometry, because the pivot of every piece in
# this kit sits at the object's own origin.
$inst = @{}
foreach ($d in $docs) {
    if ($d.Class -ne '1001') { continue }
    $parent = '0'
    $name = $null
    $px = 0.0; $py = 0.0; $pz = 0.0
    $hasPos = $false
    $prop = $null
    foreach ($b in $d.Body) {
        if ($b -match '^    m_TransformParent: \{fileID: (\d+)\}') { $parent = $Matches[1]; continue }
        if ($b -match '^      propertyPath: (.*)$') { $prop = $Matches[1]; continue }
        if ($b -match '^      value: (.*)$') {
            $v = $Matches[1]
            switch ($prop) {
                'm_Name' { $name = $v }
                'm_LocalPosition.x' { $px = [double]$v; $hasPos = $true }
                'm_LocalPosition.y' { $py = [double]$v; $hasPos = $true }
                'm_LocalPosition.z' { $pz = [double]$v; $hasPos = $true }
            }
            $prop = $null
            continue
        }
    }
    $inst[$d.Id] = [pscustomobject]@{ Parent = $parent; Name = $name; X = $px; Y = $py; Z = $pz; HasPos = $hasPos }
}
Write-Host "prefab instances: $($inst.Count)"

# --- 4. World positions ---------------------------------------------------
$worldCache = @{}
function Get-WorldOf {
    param([string]$Id, [int]$Depth = 0)
    if ($Depth -gt 32) { return @(0.0, 0.0, 0.0, '?') }
    if ($worldCache.ContainsKey($Id)) { return $worldCache[$Id] }

    $lx = 0.0; $ly = 0.0; $lz = 0.0
    $parent = '0'

    if ($inst.ContainsKey($Id)) {
        $o = $inst[$Id]
        $lx = $o.X; $ly = $o.Y; $lz = $o.Z
        $parent = $o.Parent
    }
    elseif ($trLocal.ContainsKey($Id)) {
        $p = $trLocal[$Id]
        $lx = $p[0]; $ly = $p[1]; $lz = $p[2]
        if ($trFather.ContainsKey($Id)) { $parent = $trFather[$Id] }
    }

    if ($parent -eq '0' -or [string]::IsNullOrEmpty($parent)) {
        $r = @($lx, $ly, $lz, '')
    }
    else {
        $up = Get-WorldOf -Id $parent -Depth ($Depth + 1)
        $r = @(($up[0] + $lx), ($up[1] + $ly), ($up[2] + $lz), $up[3])
    }
    $worldCache[$Id] = $r
    return $r
}

# --- 5. Report ------------------------------------------------------------
$re = [regex]$Match
$reNot = if ($NotMatch) { [regex]$NotMatch } else { $null }
$rows = New-Object System.Collections.ArrayList

foreach ($id in $inst.Keys) {
    $n = $inst[$id].Name
    if (-not $n) { continue }
    if (-not $re.IsMatch($n)) { continue }
    if ($reNot -and $reNot.IsMatch($n)) { continue }
    $w = Get-WorldOf -Id $id
    [void]$rows.Add([pscustomobject]@{
            Name = $n; X = [Math]::Round($w[0], 3); Y = [Math]::Round($w[1], 3); Z = [Math]::Round($w[2], 3)
            Own = if ($inst[$id].HasPos) { 'pos' } else { 'inherit' }
        })
}
foreach ($id in $trGo.Keys) {
    $n = $goName[$trGo[$id]]
    if (-not $n) { continue }
    if (-not $re.IsMatch($n)) { continue }
    if ($reNot -and $reNot.IsMatch($n)) { continue }
    $w = Get-WorldOf -Id $id
    [void]$rows.Add([pscustomobject]@{
            Name = $n; X = [Math]::Round($w[0], 3); Y = [Math]::Round($w[1], 3); Z = [Math]::Round($w[2], 3)
            Own = 'local'
        })
}

Write-Host "matched $($rows.Count) objects"
$rows | Sort-Object X, Z, Name | Format-Table -AutoSize
