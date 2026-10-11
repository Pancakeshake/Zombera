param(
    [Parameter(Mandatory = $true)][string]$Path,
    [float]$CellSize = 3.0,
    [float]$Tol = 0.2
)

# Cell-edge coverage check for a generated building, read straight out of the prefab.
#
# FRAME — verified against three generated prefabs, not reasoned about. For a building whose rooms are laid
# out on an n x m grid:
#
#   floor slab Floor_L0_<ix>_<iz>          sits at (3*ix, 3*iz)
#   RoomVolume for a room ix0..ix1, iz0..iz1   min = (3*ix0 - 1.5, 3*iz0 - 1.5)
#                                              max = (3*ix1 + 1.5, 3*iz1 + 1.5)
#   an alongZ piece (yaw +/-90) is a SEAM at   x = 3*ix + 1.5,  running in z
#   an alongX piece (yaw 0/180) is a SEAM at   z = 3*iz + 1.5,  running in x
#
# so a room's extent and a piece's seam are in the SAME frame and the half-cell corrections are explicit.
# Getting this wrong is not subtle: an off-by-one on the seam index reports every wall one cell over and
# invents a hole on every private-room edge.

$lines = Get-Content -LiteralPath $Path

# --- room bounds from RoomVolume blocks (plain components, so no prefab-instance indirection) ---
$rooms = @()
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -notmatch 'roomName: (.*)$') { continue }
    $name = $Matches[1].Trim()
    $min = $null; $max = $null
    for ($j = $i; $j -lt [Math]::Min($i + 6, $lines.Count); $j++) {
        if ($lines[$j] -match 'boundsMin: \{x: ([-\d.]+), y: [-\d.]+, z: ([-\d.]+)\}') {
            $min = @([double]$Matches[1], [double]$Matches[2])
        }
        if ($lines[$j] -match 'boundsMax: \{x: ([-\d.]+), y: [-\d.]+, z: ([-\d.]+)\}') {
            $max = @([double]$Matches[1], [double]$Matches[2])
        }
    }
    if ($min -and $max) {
        # Cell (ix,iz) centres on (C*ix - C/2, C*iz - C/2), so a room's extent is
        #   min = C*ix0 - C/2      -> ix0 = (min + C/2) / C
        #   max = C*ix1 + C/2      -> ix1 = (max + C/2) / C          <- INCLUSIVE last column
        #
        # The max conversion needs + C/2 inside the division, NOT - C/2: the bound sits half a cell PAST the
        # last cell's centre, so subtracting puts the room one column short. That reported a 4 m Hallway as
        # `ix[2..1]` — an empty range — on a 4x5.
        $rooms += [pscustomobject]@{
            Name = $name
            Ix0 = [int][Math]::Round(($min[0] + $CellSize / 2) / $CellSize)
            Ix1 = [int][Math]::Round(($max[0] - $CellSize / 2) / $CellSize)
            Iz0 = [int][Math]::Round(($min[1] + $CellSize / 2) / $CellSize)
            Iz1 = [int][Math]::Round(($max[1] - $CellSize / 2) / $CellSize)
        }
    }
}
if ($rooms.Count -eq 0) { throw "no RoomVolume blocks in $Path" }

$nx = ($rooms | ForEach-Object { $_.Ix1 } | Measure-Object -Maximum).Maximum + 1
$nz = ($rooms | ForEach-Object { $_.Iz1 } | Measure-Object -Maximum).Maximum + 1

$at = @{}
foreach ($r in $rooms) {
    # Inclusive last column/row, matching the conversion above.
    for ($ix = $r.Ix0; $ix -le $r.Ix1; $ix++) {
        for ($iz = $r.Iz0; $iz -le $r.Iz1; $iz++) { $at["$ix,$iz"] = $r.Name }
    }
}

# --- pieces. Interior pieces are nested PREFAB INSTANCES, so name and transform live in m_Modifications. ---
$pieces = @()
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -notmatch '^--- !u!1001 &') { continue }
    $name = $null; $px = $null; $pz = $null; $qy = 0.0
    $prop = $null
    for ($j = $i + 1; $j -lt [Math]::Min($i + 400, $lines.Count); $j++) {
        if ($lines[$j] -match '^--- ') { break }
        if ($lines[$j] -match '^      propertyPath: (.*)$') { $prop = $Matches[1]; continue }
        if ($lines[$j] -match '^      value: (.*)$') {
            $v = $Matches[1]
            switch ($prop) {
                'm_Name' { $name = $v }
                'm_LocalPosition.x' { $px = [double]$v }
                'm_LocalPosition.z' { $pz = [double]$v }
                'm_LocalRotation.y' { $qy = [double]$v }
            }
            $prop = $null
        }
    }
    if (-not $name -or $null -eq $px -or $null -eq $pz) { continue }
    if ($name -notmatch '^(IntWall_|Arch_)') { continue }

    $yaw = [Math]::Round(2.0 * [Math]::Atan2($qy, [Math]::Sqrt([Math]::Max(0.0, 1.0 - $qy * $qy))) * 180.0 / [Math]::PI, 1)
    $axis = if ([Math]::Abs([Math]::Abs($yaw) - 90) -lt 45) { 'Z' } else { 'X' }

    $pieces += [pscustomobject]@{
        Name = $name; X = $px; Z = $pz; Axis = $axis
        Door = ($name -match 'IntWall_Door')
        Arch = ($name -match '^Arch_')
    }
}

$PRIVATE = @('Bedroom', 'Bathroom')
$open = 0; $privHoles = 0; $closed = 0

Write-Host ("{0}   grid {1}x{2}" -f (Split-Path $Path -Leaf), $nx, $nz)
foreach ($r in $rooms) {
    Write-Host ("  {0,-11} ix[{1}..{2}] iz[{3}..{4}]  = {5} cells" -f `
        $r.Name, $r.Ix0, $r.Ix1, $r.Iz0, $r.Iz1, (($r.Ix1 - $r.Ix0 + 1) * ($r.Iz1 - $r.Iz0 + 1)))
}
Write-Host "  ---- grid ----"
for ($iz = $nz - 1; $iz -ge 0; $iz--) {
    $rowLine = "  iz=$iz  "
    for ($ix = 0; $ix -lt $nx; $ix++) {
        $v = $at["$ix,$iz"]
        $rowLine += if ($v) { $v.Substring(0, [Math]::Min(2, $v.Length)).PadRight(4) } else { "??  " }
    }
    Write-Host $rowLine
}
Write-Host ("  pieces: {0} ({1} walls, {2} doors, {3} arch tiles)" -f $pieces.Count,
    ($pieces | Where-Object { -not $_.Door -and -not $_.Arch }).Count,
    ($pieces | Where-Object { $_.Door }).Count,
    ($pieces | Where-Object { $_.Arch }).Count)

# --- every cell edge between two different rooms ---
#
# NO ARRAY OF ARRAYS. Two attempts at holding each edge as a small array both went wrong — `@() += , @(...)`
# flattens the inner array, and even an ArrayList of `@(...)` produced a wrong element at index 2 — and each
# failure reported a hole on an edge that does not exist. The two neighbours are now separate scalars, bx/bz
# and nx2/nz2, with the axis passed explicitly.
function Test-Edge {
    param(
        [string]$a, [string]$b,
        [int]$bx, [int]$bz, [string]$axis,
        [int]$seamIx, [int]$seamIz, [int]$runIx, [int]$runIz
    )
    if ($null -eq $b -or $b -eq $a) { return }

    if ($axis -eq 'Z') {
        # Seam between columns seamIx-1 and seamIx is x = C*seamIx - C/2.
        $seam = $CellSize * $seamIx - $CellSize / 2
        $lo = $CellSize * $runIz - $CellSize * 1.5
    }
    else {
        $seam = $CellSize * $seamIz - $CellSize / 2
        $lo = $CellSize * $runIx - $CellSize * 1.5
    }
    $hi = $lo + $CellSize

    $w = 0; $d = 0; $ar = 0
    foreach ($p in $pieces) {
        if ($p.Axis -ne $axis) { continue }
        $pseam = if ($axis -eq 'Z') { $p.X } else { $p.Z }
        if ([Math]::Abs($pseam - $seam) -gt $Tol) { continue }
        $plo = if ($axis -eq 'Z') { $p.Z - $CellSize / 2 } else { $p.X - $CellSize / 2 }
        $phi = $plo + $CellSize
        if ($phi -le $lo + $Tol -or $plo -ge $hi - $Tol) { continue }
        if ($p.Arch) { $ar++ } elseif ($p.Door) { $d++ } else { $w++ }
    }

    if ($w + $d -gt 0) { $script:closed++; return }

    $script:open++
    $priv = ($PRIVATE -contains $a) -or ($PRIVATE -contains $b)
    $what = if ($ar -gt 0) { "ARCH ONLY" } else { "NOTHING" }
    $tag = ""
    if ($priv) { $script:privHoles++; $tag = "   <== HOLE ON $a | $b" }
    $seamLabel = if ($axis -eq 'Z') { "x=$($seam.ToString('F1'))" } else { "z=$($seam.ToString('F1'))" }
    Write-Host ("  open  [{0},{1}]={2} | [{3},{4}]={5}  {6,-7} run[{7}..{8}]  {9}{10}" -f `
        $runIx, $runIz, $a, $bx, $bz, $b, $seamLabel, $lo.ToString('F1'), $hi.ToString('F1'), $what, $tag)
}

for ($ix = 0; $ix -lt $nx; $ix++) {
    for ($iz = 0; $iz -lt $nz; $iz++) {
        $a = $at["$ix,$iz"]; if (-not $a) { continue }

        # East: (ix,iz) -> (ix+1,iz), seam along Z, run window on this row.
        if ($ix + 1 -lt $nx) {
            Test-Edge -a $a -b $at["$($ix+1),$iz"] -bx ($ix + 1) -bz $iz -axis 'Z' `
                -seamIx ($ix + 1) -seamIz 0 -runIx $ix -runIz $iz
        }

        # North: (ix,iz) -> (ix,iz+1), seam along X, run window on this column.
        if ($iz + 1 -lt $nz) {
            Test-Edge -a $a -b $at["$ix,$($iz+1)"] -bx $ix -bz ($iz + 1) -axis 'X' `
                -seamIx 0 -seamIz ($iz + 1) -runIx $ix -runIz $iz
        }
    }
}

Write-Host ""
Write-Host "  edges closed by wall or door: $closed"
Write-Host "  edges with NO wall and NO door: $open   on a Bedroom/Bathroom: $privHoles"
