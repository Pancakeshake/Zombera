# Probe-Prefab.ps1 — read one generated building and report it against its own ledger.
#
# READ-ONLY. Touches nothing under Assets/.
#
# WHAT IT CHECKS, all of which have been wrong at least once this session:
#   1. Every RoomVolume lands inside the building footprint.
#   2. No two RoomVolumes overlap (they are one rectangle per maximal run of a room's cells).
#   3. The cells each room's volumes cover are EXACTLY the cells the ledger's roomGrid assigns it.
#      Cell identity, not a cell count — a volume in the wrong place with the right area passes a count
#      check and fails this one.
#   4. Every wall/arch piece the ledger lists exists in the prefab at the position it claims, and no
#      extra wall/arch piece exists that the ledger does not mention.
#
# The ledger is parsed from artifacts/house-plan-<name>.txt. Its roomGrid is the trustworthy source for
# cell ownership; its `pair=` names are not (they disagree with its own grid on several buildings).

param(
    [Parameter(Mandatory = $true)][string]$Prefab,
    [Parameter(Mandatory = $true)][string]$Ledger
)

$ErrorActionPreference = 'Stop'
$CellSize = 3.0
$pass = 0
$fail = 0

function Report([string]$label, [bool]$ok, [string]$detail) {
    if ($ok) { $script:pass++ } else { $script:fail++ }
    $tag = if ($ok) { 'PASS' } else { 'FAIL' }
    Write-Output ("[{0}] {1}{2}" -f $tag, $label, $(if ($detail) { " — $detail" } else { '' }))
}

# ---------------------------------------------------------------- ledger
$lines = Get-Content $Ledger

$legend = @{}
$legLine = $lines | Select-String 'legend:' | Select-Object -First 1
if ($legLine) {
    foreach ($m in [regex]::Matches($legLine.Line, '(\d+)=(\w+)')) { $legend[[int]$m.Groups[1].Value] = $m.Groups[2].Value }
}

$grid = @{}
$gridW = 0; $gridD = 0
$inGrid = $false
foreach ($l in $lines) {
    if ($l -match 'roomGrid grid=(\d+)x(\d+)') { $gridW = [int]$Matches[1]; $gridD = [int]$Matches[2]; $inGrid = $true; continue }
    if (-not $inGrid) { continue }
    if ($l -match '^\s+iz=(\d+)\s+(.*)$') {
        $iz = [int]$Matches[1]
        $vals = $Matches[2] -split '\s+' | Where-Object { $_ -ne '' }
        for ($ix = 0; $ix -lt $vals.Count; $ix++) { $grid["$ix,$iz"] = [int]$vals[$ix] }
    }
}

$want = @{}
foreach ($k in $grid.Keys) {
    $rn = $legend[$grid[$k]]
    if (-not $want.ContainsKey($rn)) { $want[$rn] = New-Object System.Collections.ArrayList }
    [void]$want[$rn].Add($k)
}

$ledgerRooms = @{}
foreach ($m in ($lines | Select-String 'room=(\w+)\s+cells=(\d+)')) {
    $ledgerRooms[$m.Matches[0].Groups[1].Value] = [int]$m.Matches[0].Groups[2].Value
}

# Ledger wall segments: "wallSegment  pair=0|1  alongX  pos=0,4.5  doorway"
$ledgerWalls = New-Object System.Collections.ArrayList
foreach ($m in ($lines | Select-String 'wallSegment\s+pair=(\S+)\s+(along[XYZ])\s+pos=([-\d\.]+),([-\d\.]+)')) {
    [void]$ledgerWalls.Add([pscustomobject]@{
                Axis = $m.Matches[0].Groups[2].Value
                X    = [double]$m.Matches[0].Groups[3].Value
                Z    = [double]$m.Matches[0].Groups[4].Value
            })
}

# ---------------------------------------------------------------- prefab
$raw = Get-Content $Prefab -Raw
$name = [System.IO.Path]::GetFileNameWithoutExtension($Prefab)

Write-Output "=== $name ==="
Write-Output "ledger grid ${gridW}x${gridD}, $($grid.Count) cells, $($want.Count) rooms, $($ledgerWalls.Count) ledger wall segments"
Write-Output ''

# Room volumes
$vols = New-Object System.Collections.ArrayList
foreach ($b in [regex]::Matches($raw, 'roomName:\s*(\w+)[\s\S]{0,400}?boundsMin:\s*\{x:\s*([-\d\.]+),\s*y:\s*([-\d\.]+),\s*z:\s*([-\d\.]+)\}[\s\S]{0,200}?boundsMax:\s*\{x:\s*([-\d\.]+),\s*y:\s*([-\d\.]+),\s*z:\s*([-\d\.]+)\}')) {
    [void]$vols.Add([pscustomobject]@{
            n  = $b.Groups[1].Value
            x0 = [double]$b.Groups[2].Value; x1 = [double]$b.Groups[5].Value
            z0 = [double]$b.Groups[4].Value; z1 = [double]$b.Groups[7].Value
        })
}

# Every wallFamily piece with its position and yaw, expanded from nested PrefabInstance overrides.
$pieces = New-Object System.Collections.ArrayList
$curName = $null; $x = $null; $z = $null; $qx = $null; $qy = $null
foreach ($l in (Get-Content $Prefab)) {
    if ($l -match 'propertyPath:\s*m_Name') { $grabName = $true; continue }
    if ($grabName -and $l -match 'value:\s*(\S+)') { $curName = $Matches[1]; $grabName = $false; continue }
    if ($l -match 'propertyPath:\s*m_LocalPosition\.x') { $grabX = $true; continue }
    if ($l -match 'propertyPath:\s*m_LocalPosition\.z') { $grabZ = $true; continue }
    if ($l -match 'propertyPath:\s*m_LocalRotation\.x') { $grabQx = $true; continue }
    if ($l -match 'propertyPath:\s*m_LocalRotation\.y') { $grabQy = $true; continue }
    if ($l -match '^\s+value:\s*([-\d\.eE]+)\s*$') {
        if ($grabX) { $x = [double]$Matches[1]; $grabX = $false }
        elseif ($grabZ) { $z = [double]$Matches[1]; $grabZ = $false }
        elseif ($grabQx) { $qx = [double]$Matches[1]; $grabQx = $false }
        elseif ($grabQy) { $qy = [double]$Matches[1]; $grabQy = $false }
    }
    if ($curName -and $null -ne $x -and $null -ne $z) {
        if ($curName -match '^(IntWall|Arch)') {
            # Candidate seam positions per piece. A WALL is centre-pivoted on the seam, so it gets exactly one
            # candidate: where it sits.
            #
            # AN ARCH gets one candidate per plausible reading of its run. It is left-edge pivoted and sits
            # (tile + 0.5) cells back along its run from the seam it spans, but the run's DIRECTION is not
            # reliably derivable from the stored rotation — a span along Z here carries quaternion
            # (x = -0.7071, y = 0), a 90-degree ROLL rather than the yaw its tile positions imply. Rather than
            # bet on one convention, both readings are offered and nearest-seam matching picks whichever lands
            # on a seam the ledger names.
            $cands = New-Object System.Collections.ArrayList
            if ($curName -like 'Arch*') {
                $tile = 0
                if ($curName -match '_(\d+)$') { $tile = [int]$Matches[1] }
                $shift = ($tile + 0.5) * $CellSize

                [void]$cands.Add(@(($x + $shift), $z))
                [void]$cands.Add(@($x, ($z + $shift)))
                [void]$cands.Add(@($x, $z))
            }
            else { [void]$cands.Add(@($x, $z)) }

            [void]$pieces.Add([pscustomobject]@{ Name = $curName; Cand = $cands })
        }
        $curName = $null; $x = $null; $z = $null; $qx = $null; $qy = $null
    }
}

Write-Output "prefab: $($vols.Count) RoomVolume(s), $($pieces.Count) wall/arch piece(s)"
Write-Output ''

# ---------------------------------------------------------------- 1. inside the footprint
# Cell (ix,iz) centres on `ix * CellSize - CellSize * 0.5`, so W columns run from `-CellSize * 0.5` to
# `W * CellSize - CellSize * 0.5` — and D rows use D, NOT W. Using one span for both axes is only correct
# on a square footprint, and reported a Hallway/Bedroom hanging outside a 3x4 that were entirely inside it.
$minX = -$CellSize * 0.5
$maxX = $gridW * $CellSize - $CellSize * 0.5
$minZ = -$CellSize * 0.5
$maxZ = $gridD * $CellSize - $CellSize * 0.5
$outside = @($vols | Where-Object { $_.x0 -lt $minX - 0.01 -or $_.z0 -lt $minZ - 0.01 -or $_.x1 -gt $maxX + 0.01 -or $_.z1 -gt $maxZ + 0.01 })
Report 'volumes inside building footprint' ($outside.Count -eq 0) $(if ($outside.Count) { ($outside | ForEach-Object { $_.n }) -join ',' } else { "footprint x[$minX..$maxX] z[$minZ..$maxZ]" })

# ---------------------------------------------------------------- 2. no overlap
$overlaps = New-Object System.Collections.ArrayList
for ($i = 0; $i -lt $vols.Count; $i++) {
    for ($j = $i + 1; $j -lt $vols.Count; $j++) {
        $a = $vols[$i]; $b = $vols[$j]
        $ox = [Math]::Min($a.x1, $b.x1) - [Math]::Max($a.x0, $b.x0)
        $oz = [Math]::Min($a.z1, $b.z1) - [Math]::Max($a.z0, $b.z0)
        if ($ox -gt 0.001 -and $oz -gt 0.001) { [void]$overlaps.Add("$($a.n)x$($b.n) ${ox}x${oz}m") }
    }
}
Report 'no overlapping room volumes' ($overlaps.Count -eq 0) $(if ($overlaps.Count) { $overlaps -join '; ' } else { '' })

# ---------------------------------------------------------------- 3. cell identity
$got = @{}
foreach ($v in $vols) {
    $ix0 = [int][Math]::Round(($v.x0 + $CellSize * 0.5) / $CellSize)
    $ix1 = [int][Math]::Round(($v.x1 + $CellSize * 0.5) / $CellSize) - 1
    $iz0 = [int][Math]::Round(($v.z0 + $CellSize * 0.5) / $CellSize)
    $iz1 = [int][Math]::Round(($v.z1 + $CellSize * 0.5) / $CellSize) - 1
    if (-not $got.ContainsKey($v.n)) { $got[$v.n] = New-Object System.Collections.ArrayList }
    for ($ix = $ix0; $ix -le $ix1; $ix++) { for ($iz = $iz0; $iz -le $iz1; $iz++) { [void]$got[$v.n].Add("$ix,$iz") } }
}

$cellBad = New-Object System.Collections.ArrayList
foreach ($rn in ($want.Keys | Sort-Object)) {
    $w = ($want[$rn] | Sort-Object) -join ' '
    $g = if ($got.ContainsKey($rn)) { ($got[$rn] | Sort-Object) -join ' ' } else { '(none)' }
    if ($w -ne $g) { [void]$cellBad.Add("$rn ledger=[$w] shipped=[$g]") }
}
Report 'room volumes cover exactly the ledger cells' ($cellBad.Count -eq 0) $(if ($cellBad.Count) { $cellBad -join ' | ' } else { "$($want.Count) rooms match cell-for-cell" })

# ---------------------------------------------------------------- 4. pieces vs ledger
# MATCHED BY NEAREST SEAM. Four attempts to instead NORMALISE every piece into one coordinate convention all
# produced phantom defects, because the conventions genuinely differ and are not readable from the prefab:
#   * a wall piece is centre-pivoted and sits ON its seam;
#   * an arch piece is left-edge pivoted, so it sits (tile + 0.5) cells back along its run;
#   * an arch span along Z here stores rotation (x = -0.7071, y = 0) — a 90-degree ROLL, not the yaw its tile
#     positions imply — so the run cannot be recovered from the rotation the way it looks like it should.
# Rather than keep betting on one reading, each piece offers its candidates and matching picks the one that
# lands on a seam the ledger names. Walls are placed first because a wall's position IS its seam, so it
# anchors the unambiguous matches before arches consume what is left.
$wallTol = $CellSize * 0.2
$archTol = $CellSize * 0.75
$claimed = @{}
$missing = New-Object System.Collections.ArrayList

# Best distance from piece $i to ledger seam $lw, over that piece's own candidates. Inlined at both call
# sites rather than wrapped in a function: passing a PSCustomObject into a PowerShell function re-binds it as
# a string, so the helper silently returned MaxValue for every pair.
$exact = 0.15
foreach ($lw in $ledgerWalls) {
    for ($i = 0; $i -lt $pieces.Count; $i++) {
        if ($claimed.ContainsKey($i)) { continue }
        foreach ($c in $pieces[$i].Cand) {
            $d = [Math]::Sqrt([Math]::Pow($c[0] - $lw.X, 2) + [Math]::Pow($c[1] - $lw.Z, 2))
            if ($d -le $exact) { $claimed[$i] = $true; break }
        }
    }
}

# PHASE 2 — REMAINING SEAMS, nearest unclaimed piece, arches loosest.
foreach ($wantArch in @($false, $true)) {
    $tol = if ($wantArch) { $archTol } else { $wallTol }

    foreach ($lw in $ledgerWalls) {
        $best = -1; $bestDist = [double]::MaxValue

        for ($i = 0; $i -lt $pieces.Count; $i++) {
            if ($claimed.ContainsKey($i)) { continue }
            if (($pieces[$i].Name -like 'Arch*') -ne $wantArch) { continue }

            foreach ($c in $pieces[$i].Cand) {
                $d = [Math]::Sqrt([Math]::Pow($c[0] - $lw.X, 2) + [Math]::Pow($c[1] - $lw.Z, 2))
                if ($d -lt $bestDist) { $bestDist = $d; $best = $i }
            }
        }

        if ($best -ge 0 -and $bestDist -le $tol) { $claimed[$best] = $true }
        elseif ($best -ge 0 -and -not $wantArch) {
            [void]$missing.Add("$($lw.Axis)@$($lw.X),$($lw.Z) -> nearest $([Math]::Round($bestDist,2))m")
        }
    }

    if ($env:PROBE_DEBUG) {
        $who = @()
        for ($i = 0; $i -lt $pieces.Count; $i++) { if ($claimed.ContainsKey($i)) { $c = $pieces[$i].Cand[0]; $who += "$($pieces[$i].Name)@$($c[0]),$($c[1])" } }
        Write-Output ("  [debug] after wantArch=$wantArch claimed $($claimed.Count): " + ($who -join '; '))
    }
}

$extra = New-Object System.Collections.ArrayList
for ($i = 0; $i -lt $pieces.Count; $i++) {
    if (-not $claimed.ContainsKey($i)) {
        $c = $pieces[$i].Cand[0]
        [void]$extra.Add("$($pieces[$i].Name)@$($c[0]),$($c[1])")
    }
}

Report 'every ledger wall segment exists in the prefab' ($missing.Count -eq 0) $(if ($missing.Count) { "$($missing.Count) missing: $($missing -join '; ')" } else { "$($ledgerWalls.Count) segments matched" })
Report 'no wall/arch piece the ledger does not list' ($extra.Count -eq 0) $(if ($extra.Count) { "$($extra.Count) extra: $($extra -join '; ')" } else { '' })

Write-Output ''
Write-Output "RESULT: $pass passed, $fail failed"
if ($fail -gt 0) { exit 1 }
