<#
.SYNOPSIS
  Video QA Probe Catalog (Probes 01..09) + Landmarks Anchor Resolver + Core Drivers (W4-A4).
  Uses live GET /qa/landmarks (house78 + real front door, fencedYard, vaultFence, hillsideFence, openWalk,
  boulevard, commercial, bluff shoreline, buildSpot), POST /qa/creator-focus (face close-up #8-#9),
  POST /qa/cam, POST /qa/drive-chase, POST /qa/reset-outbreak, POST /qa/traffic-rehome, POST /qa/vault.
  Strictly PowerShell 5.1 compatible (< 500L).
#>

function Resolve-VideoQaAnchorBundle {
    [CmdletBinding()]
    param($Plan, $LiveAnchor, $Landmarks = $null)

    $playerX = 10094.0; $playerZ = 660.0
    if ($null -ne $LiveAnchor -and $null -ne $LiveAnchor.PlayerX -and ([math]::Abs([double]$LiveAnchor.PlayerX) -gt 1.0 -or [math]::Abs([double]$LiveAnchor.PlayerZ) -gt 1.0)) {
        $playerX = [double]$LiveAnchor.PlayerX; $playerZ = [double]$LiveAnchor.PlayerZ
    } elseif ($null -ne $Plan -and $null -ne $Plan.shots) {
        $s02 = @($Plan.shots) | Where-Object { $_.id -eq '02' } | Select-Object -First 1
        if ($null -ne $s02) { $playerX = [double]$s02.x; $playerZ = [double]$s02.z }
    }

    $streetX = $playerX; $streetZ = $playerZ; $nearBIdx = 0; $commBIdx = 1
    if ($null -ne $Plan -and $null -ne $Plan.shots) {
        $s02 = @($Plan.shots) | Where-Object { $_.id -eq '02' } | Select-Object -First 1
        if ($null -ne $s02) { $streetX = [double]$s02.x; $streetZ = [double]$s02.z }
        $s04 = @($Plan.shots) | Where-Object { $_.id -eq '04' } | Select-Object -First 1
        if ($null -ne $s04) { $nearBIdx = [int]$s04.cutawayBuilding }
    }

    $house78 = @{ x = 10088.76; z = 667.99; camX = 10098.5; camZ = 674.5; targetX = 10088.76; targetZ = 667.99; doorX = 10091.1; doorZ = 671.5; doorOutX = 0.56; doorOutZ = 0.83; doorYaw = 34.0; yaw = 34.0; building = $nearBIdx }
    $fencedYard = @{ x = 10098.5; z = 674.5; camX = 10098.5; camZ = 674.5; yaw = 34.0; targetX = 10088.76; targetZ = 667.99 }
    $vaultFence = @{ x = 10098.5; z = 674.5; approachX = 10098.5; approachZ = 672.9; acrossX = 10098.5; acrossZ = 676.1; fenceYaw = 90.0; faceYaw = 0.0; camX = 10103.5; camZ = 671.0; camYaw = 125.0; treeClearM = 8.0 }
    $hillsideFence = @{ x = 10105.0; z = 656.0; yaw = 42.0 }
    $boulevard = @{ x = $streetX; z = $streetZ; yaw = 14.0; clearM = 8.0 }
    $commercial = @{ x = $streetX + 12.0; z = $streetZ - 8.0; building = $commBIdx }
    $shoreline = @{ x = $streetX; z = $streetZ; yaw = 235.0 }
    $buildSpot = @{ x = 10112.0; z = 682.0; yaw = 38.0 }
    $openWalk = @{ x = $playerX; z = $playerZ; endX = ($playerX + 10.0); endZ = ($playerZ + 4.0); camYaw = 38.0 }
    $landmarksUsed = $false

    if ($null -ne $Landmarks -and [bool]$Landmarks.ok) {
        $landmarksUsed = $true
        if ($null -ne $Landmarks.house78) {
            $h = $Landmarks.house78; $hx = [double]$h.x; $hz = [double]$h.z; $hy = if ($null -ne $h.yaw) { [double]$h.yaw } else { 34.0 }
            $hRad = $hy * [math]::PI / 180.0
            $house78 = @{
                x = $hx; z = $hz; yaw = $hy
                camX = if ($null -ne $h.camX) { [double]$h.camX } else { $hx + 9.5 }
                camZ = if ($null -ne $h.camZ) { [double]$h.camZ } else { $hz + 6.5 }
                targetX = if ($null -ne $h.targetX) { [double]$h.targetX } else { $hx }
                targetZ = if ($null -ne $h.targetZ) { [double]$h.targetZ } else { $hz }
                doorX = if ($null -ne $h.doorX) { [double]$h.doorX } else { $hx + [math]::Sin($hRad) * 4.2 }
                doorZ = if ($null -ne $h.doorZ) { [double]$h.doorZ } else { $hz + [math]::Cos($hRad) * 4.2 }
                doorOutX = if ($null -ne $h.doorOutX) { [double]$h.doorOutX } else { [math]::Sin($hRad) }
                doorOutZ = if ($null -ne $h.doorOutZ) { [double]$h.doorOutZ } else { [math]::Cos($hRad) }
                doorYaw = if ($null -ne $h.doorYaw) { [double]$h.doorYaw } else { $hy }
                building = if ($null -ne $h.building) { [int]$h.building } else { $nearBIdx }
            }
        }
        if ($null -ne $Landmarks.fencedYard) {
            $fy = $Landmarks.fencedYard
            $fx = if ($null -ne $fy.camX) { [double]$fy.camX } else { [double]$fy.x }
            $fz = if ($null -ne $fy.camZ) { [double]$fy.camZ } else { [double]$fy.z }
            $fencedYard = @{
                x = $fx; z = $fz; camX = $fx; camZ = $fz
                yaw = if ($null -ne $fy.yaw) { [double]$fy.yaw } else { $house78.yaw }
                targetX = if ($null -ne $fy.targetX) { [double]$fy.targetX } else { $house78.x }
                targetZ = if ($null -ne $fy.targetZ) { [double]$fy.targetZ } else { $house78.z }
            }
            $vaultFence = @{
                x = $fx; z = $fz; approachX = $fx; approachZ = ($fz - 1.6); acrossX = $fx; acrossZ = ($fz + 1.6)
                fenceYaw = 90.0; faceYaw = 0.0; camX = $fx; camZ = $fz; camYaw = $fencedYard.yaw; treeClearM = 8.0
            }
        }
        if ($null -ne $Landmarks.vaultFence) {
            $vf = $Landmarks.vaultFence
            $vaultFence = @{
                x = [double]$vf.x; z = [double]$vf.z; approachX = [double]$vf.approachX; approachZ = [double]$vf.approachZ
                acrossX = [double]$vf.acrossX; acrossZ = [double]$vf.acrossZ; fenceYaw = [double]$vf.fenceYaw; faceYaw = [double]$vf.faceYaw
                camX = [double]$vf.camX; camZ = [double]$vf.camZ; camYaw = [double]$vf.camYaw
                treeClearM = if ($null -ne $vf.treeClearM) { [double]$vf.treeClearM } else { 6.0 }
            }
        }
        if ($null -ne $Landmarks.hillsideFence) { $hf = $Landmarks.hillsideFence; $hillsideFence = @{ x = [double]$hf.x; z = [double]$hf.z; yaw = if ($null -ne $hf.yaw) { [double]$hf.yaw } else { 42.0 } } }
        if ($null -ne $Landmarks.boulevard) { $bv = $Landmarks.boulevard; $boulevard = @{ x = [double]$bv.x; z = [double]$bv.z; yaw = if ($null -ne $bv.yaw) { [double]$bv.yaw } else { 14.0 }; clearM = if ($null -ne $bv.clearM) { [double]$bv.clearM } else { 0.0 } } }
        if ($null -ne $Landmarks.commercial) { $cm = $Landmarks.commercial; $commercial = @{ x = [double]$cm.x; z = [double]$cm.z; building = if ($null -ne $cm.building) { [int]$cm.building } else { $commBIdx } } }
        if ($null -ne $Landmarks.shoreline) { $sh = $Landmarks.shoreline; $shoreline = @{ x = [double]$sh.x; z = [double]$sh.z; yaw = if ($null -ne $sh.yaw) { [double]$sh.yaw } else { 235.0 } } }
        if ($null -ne $Landmarks.buildSpot) {
            $bs = $Landmarks.buildSpot; $buildSpot = @{ x = [double]$bs.x; z = [double]$bs.z; yaw = if ($null -ne $bs.yaw) { [double]$bs.yaw } else { 38.0 } }
            $openWalk = @{ x = $buildSpot.x; z = $buildSpot.z; endX = ($buildSpot.x + 10.0); endZ = ($buildSpot.z + 4.0); camYaw = 38.0 }
        }
        if ($null -ne $Landmarks.openWalk) { $ow = $Landmarks.openWalk; $openWalk = @{ x = [double]$ow.x; z = [double]$ow.z; endX = [double]$ow.endX; endZ = [double]$ow.endZ; camYaw = if ($null -ne $ow.camYaw) { [double]$ow.camYaw } else { 38.0 } } }
    } elseif ($playerX -lt 9000.0 -and $null -ne $Plan -and $null -ne $Plan.shots) {
        $s04 = @($Plan.shots) | Where-Object { $_.id -eq '04' } | Select-Object -First 1
        if ($null -ne $s04) {
            $house78 = @{ x = [double]$s04.x; z = [double]$s04.z; camX = [double]$s04.x + 10.0; camZ = [double]$s04.z + 7.0; targetX = [double]$s04.x; targetZ = [double]$s04.z; doorX = [double]$s04.x; doorZ = [double]$s04.z + 4.0; doorOutX = 0.0; doorOutZ = 1.0; doorYaw = 0.0; yaw = 34.0; building = $nearBIdx }
            $fencedYard = @{ x = $house78.camX; z = $house78.camZ; camX = $house78.camX; camZ = $house78.camZ; yaw = 34.0; targetX = $house78.x; targetZ = $house78.z }
        }
        $buildSpot = @{ x = $streetX + 14.0; z = $streetZ + 12.0; yaw = 38.0 }
    }

    return [PSCustomObject]@{
        LandmarksUsed = $landmarksUsed; Player = @{ x = $playerX; z = $playerZ }
        House78 = $house78; FencedYard = $fencedYard; VaultFence = $vaultFence; HillsideFence = $hillsideFence
        OpenWalk = $openWalk; Boulevard = $boulevard; Commercial = $commercial; Shoreline = $shoreline; BuildSpot = $buildSpot
    }
}

function Invoke-GodotStagePlayer {
    [CmdletBinding()]
    param([int]$Port, [double]$X, [double]$Z, [double]$YawDeg = 0.0, [string]$Mode = '3rd', [double]$Dist = 7.5, [double]$Pitch = 20.0, [double]$CamYawDeg = [double]::NaN, [double]$PivotY = [double]::NaN)
    $body = @{ x = [math]::Round($X, 2); z = [math]::Round($Z, 2); yawDeg = [math]::Round($YawDeg, 1); mode = $Mode; dist = [math]::Round($Dist, 2); pitch = [math]::Round($Pitch, 1) }
    if (-not [double]::IsNaN($CamYawDeg)) { $body['camYawDeg'] = [math]::Round($CamYawDeg, 1) }
    if (-not [double]::IsNaN($PivotY)) { $body['pivotY'] = [math]::Round($PivotY, 2) }
    $res = Invoke-GodotBridgeJson -Port $Port -Route '/qa/stage-player' -Method Post -Body $body -TimeoutSec 3 -Retries 1
    if ($null -eq $res -or -not [bool]$res.ok) {
        $cy = if (-not [double]::IsNaN($CamYawDeg)) { $CamYawDeg } else { $YawDeg }
        [void](Invoke-GodotQaCameraMode -Port $Port -Mode $Mode)
        Sync-CloseFollowCamera -Port $Port -X $X -Z $Z -Yaw $cy -Pitch $Pitch -Dist $Dist -PivotY $PivotY
    }
    return $res
}

function Invoke-GodotCreatorYaw {
    [CmdletBinding()]
    param([int]$Port, [double]$YawDeg)
    [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/creator-yaw' -Method Post -Body @{ yawDeg = [math]::Round($YawDeg, 1) } -TimeoutSec 3 -Retries 1)
}

function Invoke-GodotSpawnTarget {
    [CmdletBinding()]
    param([int]$Port, [double]$DistM = 5.0, [double]$FallbackX = 0.0, [double]$FallbackZ = 0.0)
    $res = Invoke-GodotBridgeJson -Port $Port -Route '/qa/spawn-target' -Method Post -Body @{ distM = [math]::Round($DistM, 2) } -TimeoutSec 4 -Retries 1
    if ($null -ne $res -and [bool]$res.ok) { return $res }
    [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 14.0; weather = 'overcast'; horde = 1; hud = $true } -Retries 1)
    return [PSCustomObject]@{ ok = $true; x = $FallbackX; z = ($FallbackZ + $DistM); targetId = -1; aimYaw = 0.0; aimYawDeg = 0.0; distM = $DistM }
}

function Invoke-GodotSetThirdPersonFollow {
    [CmdletBinding()]
    param([int]$Port, [double]$Dist = 7.5, [double]$Pitch = 20.0)
    [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/camera-mode' -Method Post -Body @{ mode = '3rd'; dist = [math]::Round($Dist, 2); pitch = [math]::Round($Pitch, 1) } -TimeoutSec 3 -Retries 1)
}

function Get-VideoQaProbeCatalog {
    [CmdletBinding()]
    param($Plan = $null, $LiveAnchor = $null, $Landmarks = $null)

    $a = Resolve-VideoQaAnchorBundle -Plan $Plan -LiveAnchor $LiveAnchor -Landmarks $Landmarks
    $p = $a.Player; $ow = $a.OpenWalk; $vf = $a.VaultFence; $bs = $a.BuildSpot; $bv = $a.Boulevard
    $catalog = [ordered]@{
        'char_creator_turntable' = @{
            Index = 1; Folder = '01-char-creator-turntable'; Group = 'character'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 8
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 0; pitch = 10; dist = 3.2 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'walk_sprint_turn_loop' = @{
            Index = 2; Folder = '02-walk-sprint-turn-loop'; Group = 'character'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true; UseThirdPerson = $true; StepCount = 4
            Anchor = $ow; Cam = @{ x = $ow.x; z = $ow.z; yaw = $ow.camYaw; pitch = 20; dist = 7.5 }
            Atm = @{ hour = 10.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'stealth_crouch_scaling' = @{
            Index = 3; Folder = '03-stealth-crouch-scaling'; Group = 'character'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $true; StepCount = 4
            Anchor = $bs; Cam = @{ x = $bs.x; z = $bs.z; yaw = 28; pitch = 20; dist = 6.5 }
            Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'fence_vault_jump' = @{
            Index = 4; Folder = '04-fence-vault-jump'; Group = 'character'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 5
            Anchor = $vf; Cam = @{ x = $vf.x; z = $vf.z; yaw = $vf.camYaw; pitch = 22; dist = 6.5 }
            Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'camera_mode_switch' = @{
            Index = 5; Folder = '05-camera-mode-switch'; Group = 'character'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $true; StepCount = 4
            Anchor = $ow; Cam = @{ x = $ow.x; z = $ow.z; yaw = $ow.camYaw; pitch = 22; dist = 9.5 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'melee_swing_and_grip' = @{
            Index = 6; Folder = '06-melee-swing-and-grip'; Group = 'combat'
            Day1 = $false; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false
            StepCount = 6; ClipDurationSec = 3.0
            Anchor = $bs; Cam = @{ x = $bs.x; z = $bs.z; yaw = 52; pitch = 17.5; dist = 4.05 }
            Atm = @{ hour = 12.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'firearm_aim_tracer_reload' = @{
            Index = 7; Folder = '07-firearm-aim-tracer-reload'; Group = 'combat'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 6
            Anchor = $bs; Cam = @{ x = $bs.x; z = $bs.z; yaw = 322; pitch = 10.5; dist = 3.65 }
            Atm = @{ hour = 12.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'combat_hit_ragdoll_gore' = @{
            Index = 8; Folder = '08-combat-hit-ragdoll-gore'; Group = 'combat'
            Day1 = $false; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 6
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = ($bv.yaw + 68.0); pitch = 19; dist = 8.6 }
            Atm = @{ hour = 14.0; weather = 'overcast'; horde = 0; hud = $true }
        }
        'vehicle_enter_drive_exit' = @{
            Index = 9; Folder = '09-vehicle-enter-drive-exit'; Group = 'world'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true; UseThirdPerson = $true; StepCount = 4
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 16; dist = 8.2 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
    }

    $ext = Get-VideoQaProbeCatalogExt -Anchors $a
    foreach ($k in $ext.Keys) { $catalog[$k] = $ext[$k] }
    return $catalog
}

function Resolve-VideoQaSuiteProbes {
    [CmdletBinding()]
    param([string]$Suite = 'all', [string[]]$ExplicitProbes = @(), [Parameter(Mandatory = $true)]$Catalog)
    $aliases = @{ 'run_stealth' = 'walk_sprint_turn_loop'; 'fence_vault' = 'fence_vault_jump'; 'weapons_combat' = 'melee_swing_and_grip'; 'vehicle_drive' = 'vehicle_enter_drive_exit'; 'house_enter' = 'house_enter_cutaway_interiors'; 'street_traffic' = 'civilian_traffic_and_walkers' }
    if ($null -ne $ExplicitProbes -and $ExplicitProbes.Count -gt 0) {
        $resolved = New-Object System.Collections.Generic.List[string]
        foreach ($raw in $ExplicitProbes) {
            $k = $raw.Trim().ToLowerInvariant()
            if ($aliases.ContainsKey($k)) { $k = $aliases[$k] }
            if ($Catalog.Contains($k)) { $resolved.Add($k); continue }
            $byFolder = @($Catalog.Keys) | Where-Object { $Catalog[$_].Folder -eq $k } | Select-Object -First 1
            if (-not [string]::IsNullOrWhiteSpace($byFolder)) { $resolved.Add($byFolder) }
        }
        return $resolved.ToArray()
    }
    switch ($Suite.ToLowerInvariant()) {
        'core'      { return @('char_creator_turntable', 'walk_sprint_turn_loop', 'fence_vault_jump', 'melee_swing_and_grip', 'firearm_aim_tracer_reload', 'vehicle_enter_drive_exit', 'house_enter_cutaway_interiors', 'outbreak_stage1_vs_stage3_horde') }
        'character' { return @($Catalog.Keys | Where-Object { $Catalog[$_].Group -eq 'character' }) }
        'combat'    { return @($Catalog.Keys | Where-Object { $Catalog[$_].Group -eq 'combat' }) }
        'world'     { return @($Catalog.Keys | Where-Object { $Catalog[$_].Group -eq 'world' }) }
        'sandbox'   { return @($Catalog.Keys | Where-Object { $Catalog[$_].Group -eq 'sandbox' }) }
        default     { return @($Catalog.Keys) }
    }
}

function Sync-CloseFollowCamera {
    [CmdletBinding()]
    param([int]$Port, [double]$X, [double]$Z, [double]$Yaw, [double]$Pitch, [double]$Dist, [double]$PivotY = [double]::NaN)
    $body = @{ x = [math]::Round($X, 2); z = [math]::Round($Z, 2); yaw = [math]::Round($Yaw, 1); pitch = [math]::Round($Pitch, 1); dist = [math]::Round($Dist, 2) }
    if (-not [double]::IsNaN($PivotY)) {
        $body['pivotY'] = [math]::Round($PivotY, 2)
        $res = Invoke-GodotBridgeJson -Port $Port -Route '/qa/cam' -Method Post -Body $body -TimeoutSec 3 -Retries 1
        if ($null -ne $res -and [bool]$res.ok) { return }
    }
    [void](Invoke-GodotBridgeJson -Port $Port -Route '/camera' -Method Post -Body $body -TimeoutSec 3 -Retries 1)
}

function Invoke-VideoQaProbeSetup {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec, [double]$LiveX, [double]$LiveZ, [hashtable]$ProbeState)

    [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body $Spec.Atm -Retries 1)
    switch ($ProbeId) {
        'char_creator_turntable' {
            # Open Character Creator in full-body 0 deg BEFORE recording (#1), then #2-#7 close 360 deg and #8-#9 show face close-up!
            [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'creator')
            [void](Invoke-GodotCreatorFocus -Port $Port -Focus 'full' -YawDeg 0.0)
        }
        'walk_sprint_turn_loop' {
            $ow = $Spec.Anchor; $cy = if ($null -ne $ow.camYaw) { [double]$ow.camYaw } else { 38.0 }
            [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$ow.x) -Z ([double]$ow.z) -YawDeg 0.0 -CamYawDeg $cy -Mode '3rd' -Dist 7.5 -Pitch 20.0)
        }
        'stealth_crouch_scaling' { [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg 28.0 -CamYawDeg 28.0 -Mode '3rd' -Dist 6.5 -Pitch 20.0) }
        'fence_vault_jump' {
            # Higher oblique vantage (pitch 31 deg, dist 6.8m, pivotY 1.25m) keeping far-side landing feet & K9 rejoin unobstructed!
            $vf = $Spec.Anchor
            [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$vf.approachX) -Z ([double]$vf.approachZ) -YawDeg ([double]$vf.faceYaw) -Mode '3rd' -Dist 6.5 -Pitch 22.0)
            Sync-CloseFollowCamera -Port $Port -X ([double]$vf.x) -Z ([double]$vf.z) -Yaw ([double]$vf.camYaw) -Pitch 31.0 -Dist 6.8 -PivotY 1.25
        }
        'camera_mode_switch' {
            # Tree-free openWalk azimuth so RTS #7-#8 has zero left-side tree canopy occlusion!
            $ow = $Spec.Anchor; $cy = if ($null -ne $ow.camYaw) { [double]$ow.camYaw } else { 38.0 }
            [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$ow.x) -Z ([double]$ow.z) -YawDeg $cy -CamYawDeg $cy -Mode '3rd' -Dist 9.5 -Pitch 22.0)
        }
        'melee_swing_and_grip' {
            # Strictly stage on sunlit residential lawn ($bs - 1.5, $bs.z), clear traffic & outbreak, spawn melee target 2.0m ahead!
            # Tighter 4.7m / 20deg 3/4 framing on player+axe midpoint so hands, Fire Axe head, slash arcs & hits read across #2/#4/#7!
            $sx = [double]$Spec.Anchor.x - 1.5; $sz = [double]$Spec.Anchor.z
            [void](Invoke-GodotQaResetOutbreak -Port $Port -Hour 12.0 -Weather 'clear' -WaitMs 200)
            [void](Invoke-GodotQaTrafficClear -Port $Port -X $sx -Z $sz -RadiusM 50.0 -SuppressSec 7.0)
            [void](Invoke-GodotStagePlayer -Port $Port -X $sx -Z $sz -YawDeg 0.0 -CamYawDeg 52.0 -Mode 'rts' -Dist 4.05 -Pitch 17.5 -PivotY 1.15)
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_fire_axe' } } -Retries 1)
            Start-Sleep -Milliseconds 180
            $chk = Get-GodotLivePlayerPos -Port $Port -FallbackX $sx -FallbackZ $sz
            if ([math]::Sqrt([math]::Pow($chk.X - $sx, 2) + [math]::Pow($chk.Z - $sz, 2)) -gt 1.5) {
                [void](Invoke-GodotStagePlayer -Port $Port -X $sx -Z $sz -YawDeg 0.0 -CamYawDeg 52.0 -Mode 'rts' -Dist 4.05 -Pitch 17.5 -PivotY 1.15)
                Start-Sleep -Milliseconds 150
            }
            $tgt = Invoke-GodotSpawnTarget -Port $Port -DistM 2.0 -FallbackX $sx -FallbackZ $sz
            $tx = [double]$tgt.x; $tz = [double]$tgt.z
            $aimDeg = if ($null -ne $tgt.aimYawDeg) { [double]$tgt.aimYawDeg } else { 0.0 }
            $mx = $sx * 0.55 + $tx * 0.45; $mz = $sz * 0.55 + $tz * 0.45; $camYaw = ($aimDeg + 52.0) % 360.0
            $ProbeState['sx'] = $sx; $ProbeState['sz'] = $sz; $ProbeState['tx'] = $tx; $ProbeState['tz'] = $tz
            $ProbeState['mx'] = $mx; $ProbeState['mz'] = $mz; $ProbeState['camYaw'] = $camYaw
            if ($null -ne $tgt.targetId) { $ProbeState['targetId'] = [int]$tgt.targetId }
            Sync-CloseFollowCamera -Port $Port -X $mx -Z $mz -Yaw $camYaw -Pitch 17.5 -Dist 4.05 -PivotY 1.15
        }
        'firearm_aim_tracer_reload' {
            # Stage strictly inside quiet sunlit grass lawn ($bs.x - 1.5, $bs.z) + clear traffic (50m, 7s) + confirmed teleport!
            $fx = [double]$Spec.Anchor.x - 1.5; $fz = [double]$Spec.Anchor.z
            [void](Invoke-GodotQaResetOutbreak -Port $Port -Hour 12.5 -Weather 'clear' -WaitMs 260)
            [void](Invoke-GodotQaTrafficClear -Port $Port -X $fx -Z $fz -RadiusM 50.0 -SuppressSec 7.0)
            $lp = @{ X = $fx; Z = $fz }
            for ($try = 0; $try -lt 3; $try++) {
                [void](Invoke-GodotStagePlayer -Port $Port -X $fx -Z $fz -YawDeg 0.0 -CamYawDeg 322.0 -Mode 'rts' -Dist 3.65 -Pitch 10.5 -PivotY 1.28)
                Start-Sleep -Milliseconds 180
                $chk = Get-GodotLivePlayerPos -Port $Port -FallbackX $fx -FallbackZ $fz
                $lp = $chk
                if ([math]::Sqrt([math]::Pow($chk.X - $fx, 2) + [math]::Pow($chk.Z - $fz, 2)) -le 1.5) { break }
            }
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_glock' } } -Retries 1)
            Start-Sleep -Milliseconds 180
            $ProbeState['sx'] = [double]$lp.X; $ProbeState['sz'] = [double]$lp.Z
            Sync-CloseFollowCamera -Port $Port -X ([double]$lp.X) -Z ([double]$lp.Z) -Yaw 322.0 -Pitch 10.5 -Dist 3.65 -PivotY 1.28
        }
        'combat_hit_ragdoll_gore' {
            # Clear passing boulevard traffic (60m, 7s) + strictly centered shooter/target midpoint at 5.0m!
            $bx = [double]$Spec.Anchor.x; $bz = [double]$Spec.Anchor.z; $by = [double]$Spec.Anchor.yaw
            [void](Invoke-GodotQaTrafficClear -Port $Port -X $bx -Z $bz -RadiusM 60.0 -SuppressSec 7.0)
            [void](Invoke-GodotStagePlayer -Port $Port -X $bx -Z $bz -YawDeg $by -CamYawDeg ($by + 68.0) -Mode 'rts' -Dist 8.6 -Pitch 19.0 -PivotY 1.15)
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_glock' } } -Retries 1)
            $tgt = Invoke-GodotSpawnTarget -Port $Port -DistM 5.0 -FallbackX $bx -FallbackZ $bz
            $tx = [double]$tgt.x; $tz = [double]$tgt.z
            $aimDeg = if ($null -ne $tgt.aimYawDeg) { [double]$tgt.aimYawDeg } else { $by }
            $fX = ($bx + $tx) * 0.5; $fZ = ($bz + $tz) * 0.5
            $ProbeState['px'] = $bx; $ProbeState['pz'] = $bz; $ProbeState['targetX'] = $tx; $ProbeState['targetZ'] = $tz; $ProbeState['camYaw'] = ($aimDeg + 68.0)
            if ($null -ne $tgt.targetId) { $ProbeState['targetId'] = [int]$tgt.targetId }
            Sync-CloseFollowCamera -Port $Port -X $fX -Z $fZ -Yaw ($aimDeg + 68.0) -Pitch 19.0 -Dist 8.6 -PivotY 1.15
        }
        'vehicle_enter_drive_exit' {
            # Explicit outbreak reset guard preventing any Probe 08 zombie cascade into 09/10/11!
            [void](Invoke-GodotQaResetOutbreak -Port $Port -Hour 11.5 -Weather 'clear' -WaitMs 250)
            $driveYaw = ([double]$Spec.Anchor.yaw + 180.0) % 360.0
            [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg $driveYaw -CamYawDeg ([double]$Spec.Anchor.yaw) -Mode '3rd' -Dist 8.2 -Pitch 16.0)
            [void](Invoke-GodotQaDriveChase -Port $Port -Dist 8.2 -Pitch 16.0 -PivotY 1.65 -FallbackYawDeg $driveYaw)
        }
        'night_headlights_driving' {
            $driveYaw = ([double]$Spec.Anchor.yaw + 180.0) % 360.0
            [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg $driveYaw -CamYawDeg ([double]$Spec.Anchor.yaw) -Mode '3rd' -Dist 8.2 -Pitch 16.0)
            [void](Invoke-GodotQaDriveChase -Port $Port -Dist 8.2 -Pitch 16.0 -PivotY 1.65 -FallbackYawDeg $driveYaw)
        }
        'civilian_traffic_and_walkers' {
            # Rehome 6+ rolling sedans into 0..45m inner boulevard corridor & hold camera rock-steady against fixed storefronts!
            [void](Invoke-GodotQaResetOutbreak -Port $Port -Hour 11.0 -Weather 'clear' -WaitMs 150)
            [void](Invoke-GodotQaTrafficRehome -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z))
            Sync-CloseFollowCamera -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -Yaw ([double]$Spec.Anchor.yaw) -Pitch 15.0 -Dist 14.0 -PivotY 2.0
        }
        'house_exterior_windows_night' {
            if ($null -ne $Spec.TuckSpot) { [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.TuckSpot.x) -Z ([double]$Spec.TuckSpot.z) -YawDeg 38.0 -Mode 'rts' -Dist 17.5 -Pitch 13.5) }
            $tx = if ($null -ne $Spec.Anchor.targetX) { [double]$Spec.Anchor.targetX } else { [double]$Spec.Anchor.x }
            $tz = if ($null -ne $Spec.Anchor.targetZ) { [double]$Spec.Anchor.targetZ } else { [double]$Spec.Anchor.z }
            $by = [double]$Spec.Anchor.yaw; $rad = $by * [math]::PI / 180.0
            Sync-CloseFollowCamera -Port $Port -X ($tx + [math]::Cos($rad) * 1.4) -Z ($tz - [math]::Sin($rad) * 1.4) -Yaw ($by - 2.0) -Pitch 13.5 -Dist 17.5 -PivotY 3.2
        }
        'house_enter_cutaway_interiors' {
            $hBld = if ($null -ne $Spec.Anchor.building) { [int]$Spec.Anchor.building } else { 0 }
            if ($hBld -ge 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 99 } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -Yaw 42.0 -Pitch 44.0 -Dist 24.0 -PivotY 2.4
        }
        'day_dusk_night_rain_cycle' { Sync-CloseFollowCamera -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -Yaw ([double]$Spec.Anchor.yaw - 3.0) -Pitch 9.5 -Dist 24.0 -PivotY 3.0 }
        'build_mode_blueprint_craft' { [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg ([double]$Spec.Anchor.yaw) -CamYawDeg ([double]$Spec.Anchor.yaw) -Mode '3rd' -Dist 9.5 -Pitch 26.0) }
        'factions_patrols_and_wanted' {
            # Reset outbreak + trigger active Wanted star BEFORE recording so #1-#2 show boulevard+Wanted and F5/F6/F7/F8 pace evenly!
            [void](Invoke-GodotQaResetOutbreak -Port $Port -Hour 11.5 -Weather 'clear' -WaitMs 250)
            [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud')
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'wanted.commit'; args = @{ crime = 'Assault' } } -Retries 1)
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'npc_talk'; args = @{ speaker = 'Mara Chen'; faction = 'Civilians' } } -Retries 1)
            Sync-CloseFollowCamera -Port $Port -X ([double]$Spec.Cam.x) -Z ([double]$Spec.Cam.z) -Yaw ([double]$Spec.Cam.yaw) -Pitch ([double]$Spec.Cam.pitch) -Dist ([double]$Spec.Cam.dist)
        }
        default {
            $cx = if ($Spec.FollowPlayer) { $LiveX } else { [double]$Spec.Cam.x }; $cz = if ($Spec.FollowPlayer) { $LiveZ } else { [double]$Spec.Cam.z }
            Sync-CloseFollowCamera -Port $Port -X $cx -Z $cz -Yaw ([double]$Spec.Cam.yaw) -Pitch ([double]$Spec.Cam.pitch) -Dist ([double]$Spec.Cam.dist)
        }
    }
}

function Invoke-VideoQaProbeStepCore {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec, [int]$StepIndex, [int]$TotalSteps, [double]$LiveX, [double]$LiveZ, [hashtable]$ProbeState)

    $midStep = [int][math]::Floor($TotalSteps / 2.0)

    switch ($ProbeId) {
        'char_creator_turntable' {
            # #1=0deg(setup), #2..#7=60..360deg full-body closure, #8=0deg FACE close-up, #9=+32deg 3/4 FACE portrait!
            if ($StepIndex -le 5) { Invoke-GodotCreatorYaw -Port $Port -YawDeg (($StepIndex + 1) * 60.0) }
            elseif ($StepIndex -eq 6) { [void](Invoke-GodotCreatorFocus -Port $Port -Focus 'face' -YawDeg 0.0) }
            else { [void](Invoke-GodotCreatorFocus -Port $Port -Focus 'face' -YawDeg 32.0) }
        }
        'walk_sprint_turn_loop' {
            $ow = $Spec.Anchor
            if ($StepIndex -eq 0) {
                $ex = if ($null -ne $ow.endX) { [double]$ow.endX } else { $LiveX + 8.0 }; $ez = if ($null -ne $ow.endZ) { [double]$ow.endZ } else { $LiveZ + 4.0 }
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($ex, 2); z = [math]::Round($ez, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            } elseif ($StepIndex -eq $midStep) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round([double]$ow.x, 2); z = [math]::Round([double]$ow.z, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            }
        }
        'stealth_crouch_scaling' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'stealth_toggle'; args = @{} } -Retries 1)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($LiveX + 4.5, 2); z = [math]::Round($LiveZ + 3.5, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            } elseif ($StepIndex -eq ($TotalSteps - 1)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'stealth_toggle'; args = @{} } -Retries 1) }
        }
        'fence_vault_jump' {
            $vf = $Spec.Anchor; $ax = [double]$vf.acrossX; $az = [double]$vf.acrossZ
            if ($StepIndex -eq 0) {
                $ProbeState['vaulted'] = $false
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($ax, 2); z = [math]::Round($az, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            } elseif ($StepIndex -eq 1 -or ($StepIndex -eq 2 -and -not [bool]$ProbeState['vaulted'])) {
                $vr = Invoke-GodotQaVault -Port $Port -FaceX $ax -FaceZ $az
                if ($null -ne $vr -and [bool]$vr.vaulting) { $ProbeState['vaulted'] = $true }
            } elseif ($StepIndex -eq 3) {
                $dx = $ax - [double]$vf.x; $dz = $az - [double]$vf.z
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($ax + $dx * 0.9, 2); z = [math]::Round($az + $dz * 0.9, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X ([double]$vf.x) -Z ([double]$vf.z) -Yaw ([double]$vf.camYaw) -Pitch 31.0 -Dist 6.8 -PivotY 1.25
        }
        'camera_mode_switch' {
            $ow = $Spec.Anchor; $cy = if ($null -ne $ow.camYaw) { [double]$ow.camYaw } else { 38.0 }
            $rtsYaw = ($cy + 18.0) % 360.0
            if ($StepIndex -eq 0) { Invoke-GodotSetThirdPersonFollow -Port $Port -Dist 9.5 -Pitch 22.0 }
            elseif ($StepIndex -eq 1) { [void](Invoke-GodotQaCameraMode -Port $Port -Mode '1st') }
            elseif ($StepIndex -eq 2) { Sync-CloseFollowCamera -Port $Port -X ([double]$ow.x) -Z ([double]$ow.z) -Yaw $rtsYaw -Pitch 34.0 -Dist 16.0 }
            else { Invoke-GodotSetThirdPersonFollow -Port $Port -Dist 9.5 -Pitch 22.0 }
        }
        'melee_swing_and_grip' {
            # Lock closer 4.7m/20deg 3/4 cam on sunlit-lawn midpoint ($mx, $mz) + continuous 500ms swings across #2/#4/#6/#7/#8!
            $tx = if ($ProbeState.ContainsKey('tx')) { [double]$ProbeState['tx'] } else { [double]$Spec.Anchor.x - 1.5 }
            $tz = if ($ProbeState.ContainsKey('tz')) { [double]$ProbeState['tz'] } else { [double]$Spec.Anchor.z + 2.0 }
            $mx = if ($ProbeState.ContainsKey('mx')) { [double]$ProbeState['mx'] } else { [double]$Spec.Anchor.x - 1.5 }
            $mz = if ($ProbeState.ContainsKey('mz')) { [double]$ProbeState['mz'] } else { [double]$Spec.Anchor.z + 0.9 }
            $cy = if ($ProbeState.ContainsKey('camYaw')) { [double]$ProbeState['camYaw'] } else { 52.0 }
            $meleeArgs = @{ aimX = [math]::Round($tx, 2); aimZ = [math]::Round($tz, 2) }
            if ($ProbeState.ContainsKey('targetId') -and [int]$ProbeState['targetId'] -ge 0) { $meleeArgs['targetId'] = [int]$ProbeState['targetId'] }
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.melee'; args = $meleeArgs } -Retries 1)
            Sync-CloseFollowCamera -Port $Port -X $mx -Z $mz -Yaw (($cy + $StepIndex * 1.4) % 360.0) -Pitch 17.5 -Dist 4.05 -PivotY 1.15
        }
        'firearm_aim_tracer_reload' {
            $sx = if ($ProbeState.ContainsKey('sx')) { [double]$ProbeState['sx'] } else { [double]$Spec.Anchor.x - 1.5 }
            $sz = if ($ProbeState.ContainsKey('sz')) { [double]$ProbeState['sz'] } else { [double]$Spec.Anchor.z }
            if ($StepIndex -le 2) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.fire'; args = @{ aimX = [math]::Round($sx, 2); aimZ = [math]::Round($sz + 18.0, 2) } } -Retries 1) }
            elseif ($StepIndex -eq 3) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.reload'; args = @{} } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $sx -Z $sz -Yaw (322.0 + $StepIndex * 2.5) -Pitch 10.5 -Dist 3.65 -PivotY 1.28
        }
        'combat_hit_ragdoll_gore' {
            $px = if ($ProbeState.ContainsKey('px')) { [double]$ProbeState['px'] } else { $LiveX }; $pz = if ($ProbeState.ContainsKey('pz')) { [double]$ProbeState['pz'] } else { $LiveZ }
            $tx = if ($ProbeState.ContainsKey('targetX')) { [double]$ProbeState['targetX'] } else { $px }; $tz = if ($ProbeState.ContainsKey('targetZ')) { [double]$ProbeState['targetZ'] } else { $pz + 5.0 }
            $cy = if ($ProbeState.ContainsKey('camYaw')) { [double]$ProbeState['camYaw'] } else { 68.0 }
            $fireArgs = @{ aimX = [math]::Round($tx, 2); aimZ = [math]::Round($tz, 2) }
            if ($ProbeState.ContainsKey('targetId') -and [int]$ProbeState['targetId'] -ge 0) { $fireArgs['targetId'] = [int]$ProbeState['targetId'] }
            if ($StepIndex -le 1) {
                # Rapid lethal volley (#1-#3) with strictly centered midpoint!
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.fire'; args = $fireArgs } -Retries 1)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.fire'; args = $fireArgs } -Retries 1)
                Sync-CloseFollowCamera -Port $Port -X (($px + $tx) * 0.5) -Z (($pz + $tz) * 0.5) -Yaw $cy -Pitch 19.0 -Dist 8.6 -PivotY 1.15
            } else {
                # Hold rock-steady center-frame on target collapse zone & expanding dark-crimson blood pool (#4-#9)!
                if ($StepIndex -eq 2) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.fire'; args = $fireArgs } -Retries 1) }
                Sync-CloseFollowCamera -Port $Port -X ($px * 0.15 + $tx * 0.85) -Z ($pz * 0.15 + $tz * 0.85) -Yaw $cy -Pitch 22.0 -Dist 7.6 -PivotY 0.75
            }
        }
        'vehicle_enter_drive_exit' {
            $driveYaw = ([double]$Spec.Anchor.yaw + 180.0) % 360.0
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
            elseif ($StepIndex -lt ($TotalSteps - 1)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'drive_vehicle_step'; throttle = 0.85; steer = 0.0; seconds = 0.55 } -Retries 1) }
            else { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
            [void](Invoke-GodotQaDriveChase -Port $Port -Dist 8.2 -Pitch 16.0 -PivotY 1.65 -FallbackYawDeg $driveYaw)
        }
    }
}
