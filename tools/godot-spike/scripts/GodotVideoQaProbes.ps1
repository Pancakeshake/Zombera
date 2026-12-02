<#
.SYNOPSIS
  Video QA Probe Catalog (Probes 01..09) + Landmarks Anchor Resolver + Core Drivers (W2-L5).
  Uses live GET /qa/landmarks (tree+pole scanned house78 road-curb sightline, fencedYard, vaultFence,
  hillsideFence, boulevard >=6m, commercial, open-sea shoreline, buildSpot), POST /qa/vault,
  POST /qa/camera-mode, POST /qa/creator-yaw, POST /qa/stage-player, POST /qa/spawn-target, POST /qa/ui-screen.
  Strictly PowerShell 5.1 compatible (< 450L).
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

    $house78 = @{ x = 10088.76; z = 667.99; camX = 10098.5; camZ = 674.5; targetX = 10088.76; targetZ = 667.99; yaw = 34.0; building = $nearBIdx }
    $fencedYard = @{ x = 10098.5; z = 674.5; camX = 10098.5; camZ = 674.5; yaw = 34.0; targetX = 10088.76; targetZ = 667.99 }
    $vaultFence = @{ x = 10098.5; z = 674.5; approachX = 10098.5; approachZ = 672.9; acrossX = 10098.5; acrossZ = 676.1; fenceYaw = 90.0; faceYaw = 0.0; camX = 10103.5; camZ = 671.0; camYaw = 125.0; treeClearM = 8.0 }
    $hillsideFence = @{ x = 10105.0; z = 656.0; yaw = 42.0 }
    $boulevard = @{ x = $streetX; z = $streetZ; yaw = 14.0; clearM = 8.0 }
    $commercial = @{ x = $streetX + 12.0; z = $streetZ - 8.0; building = $commBIdx }
    $shoreline = @{ x = $streetX; z = $streetZ; yaw = 235.0 }
    $buildSpot = @{ x = 10112.0; z = 682.0; yaw = 38.0 }
    $landmarksUsed = $false

    if ($null -ne $Landmarks -and [bool]$Landmarks.ok) {
        $landmarksUsed = $true
        if ($null -ne $Landmarks.house78) {
            $h = $Landmarks.house78; $hx = [double]$h.x; $hz = [double]$h.z
            $house78 = @{
                x = $hx; z = $hz
                camX = if ($null -ne $h.camX) { [double]$h.camX } else { $hx + 9.5 }
                camZ = if ($null -ne $h.camZ) { [double]$h.camZ } else { $hz + 6.5 }
                targetX = if ($null -ne $h.targetX) { [double]$h.targetX } else { $hx }
                targetZ = if ($null -ne $h.targetZ) { [double]$h.targetZ } else { $hz }
                yaw = if ($null -ne $h.yaw) { [double]$h.yaw } else { 34.0 }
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
                x = [double]$vf.x; z = [double]$vf.z
                approachX = [double]$vf.approachX; approachZ = [double]$vf.approachZ
                acrossX = [double]$vf.acrossX; acrossZ = [double]$vf.acrossZ
                fenceYaw = [double]$vf.fenceYaw; faceYaw = [double]$vf.faceYaw
                camX = [double]$vf.camX; camZ = [double]$vf.camZ; camYaw = [double]$vf.camYaw
                treeClearM = if ($null -ne $vf.treeClearM) { [double]$vf.treeClearM } else { 6.0 }
            }
        }
        if ($null -ne $Landmarks.hillsideFence) {
            $hf = $Landmarks.hillsideFence
            $hillsideFence = @{ x = [double]$hf.x; z = [double]$hf.z; yaw = if ($null -ne $hf.yaw) { [double]$hf.yaw } else { 42.0 } }
        }
        if ($null -ne $Landmarks.boulevard) {
            $bv = $Landmarks.boulevard
            $boulevard = @{ x = [double]$bv.x; z = [double]$bv.z; yaw = if ($null -ne $bv.yaw) { [double]$bv.yaw } else { 14.0 }; clearM = if ($null -ne $bv.clearM) { [double]$bv.clearM } else { 0.0 } }
        }
        if ($null -ne $Landmarks.commercial) {
            $cm = $Landmarks.commercial
            $commercial = @{ x = [double]$cm.x; z = [double]$cm.z; building = if ($null -ne $cm.building) { [int]$cm.building } else { $commBIdx } }
        }
        if ($null -ne $Landmarks.shoreline) {
            $sh = $Landmarks.shoreline
            $shoreline = @{ x = [double]$sh.x; z = [double]$sh.z; yaw = if ($null -ne $sh.yaw) { [double]$sh.yaw } else { 235.0 } }
        }
        if ($null -ne $Landmarks.buildSpot) {
            $bs = $Landmarks.buildSpot
            $buildSpot = @{ x = [double]$bs.x; z = [double]$bs.z; yaw = if ($null -ne $bs.yaw) { [double]$bs.yaw } else { 38.0 } }
        }
    } elseif ($playerX -lt 9000.0 -and $null -ne $Plan -and $null -ne $Plan.shots) {
        $s04 = @($Plan.shots) | Where-Object { $_.id -eq '04' } | Select-Object -First 1
        if ($null -ne $s04) {
            $house78 = @{ x = [double]$s04.x; z = [double]$s04.z; camX = [double]$s04.x + 10.0; camZ = [double]$s04.z + 7.0; targetX = [double]$s04.x; targetZ = [double]$s04.z; yaw = 34.0; building = $nearBIdx }
            $fencedYard = @{ x = $house78.camX; z = $house78.camZ; camX = $house78.camX; camZ = $house78.camZ; yaw = 34.0; targetX = $house78.x; targetZ = $house78.z }
        }
        $buildSpot = @{ x = $streetX + 14.0; z = $streetZ + 12.0; yaw = 38.0 }
    }

    return [PSCustomObject]@{
        LandmarksUsed = $landmarksUsed; Player = @{ x = $playerX; z = $playerZ }
        House78 = $house78; FencedYard = $fencedYard; VaultFence = $vaultFence; HillsideFence = $hillsideFence
        Boulevard = $boulevard; Commercial = $commercial; Shoreline = $shoreline; BuildSpot = $buildSpot
    }
}

function Invoke-GodotStagePlayer {
    [CmdletBinding()]
    param([int]$Port, [double]$X, [double]$Z, [double]$YawDeg = 0.0, [string]$Mode = '3rd', [double]$Dist = 7.5, [double]$Pitch = 20.0, [double]$CamYawDeg = [double]::NaN)
    $body = @{
        x = [math]::Round($X, 2); z = [math]::Round($Z, 2); yawDeg = [math]::Round($YawDeg, 1)
        mode = $Mode; dist = [math]::Round($Dist, 2); pitch = [math]::Round($Pitch, 1)
    }
    if (-not [double]::IsNaN($CamYawDeg)) { $body['camYawDeg'] = [math]::Round($CamYawDeg, 1) }
    $res = Invoke-GodotBridgeJson -Port $Port -Route '/qa/stage-player' -Method Post -Body $body -TimeoutSec 3 -Retries 1
    if ($null -eq $res -or -not [bool]$res.ok) {
        $cy = if (-not [double]::IsNaN($CamYawDeg)) { $CamYawDeg } else { $YawDeg }
        [void](Invoke-GodotQaCameraMode -Port $Port -Mode $Mode)
        Sync-CloseFollowCamera -Port $Port -X $X -Z $Z -Yaw $cy -Pitch $Pitch -Dist $Dist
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
    param([int]$Port, [double]$DistM = 5.5, [double]$FallbackX = 0.0, [double]$FallbackZ = 0.0)
    $res = Invoke-GodotBridgeJson -Port $Port -Route '/qa/spawn-target' -Method Post -Body @{ distM = [math]::Round($DistM, 2) } -TimeoutSec 4 -Retries 1
    if ($null -ne $res -and [bool]$res.ok) { return $res }
    [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 14.0; weather = 'overcast'; horde = 1; hud = $true } -Retries 1)
    return [PSCustomObject]@{ ok = $true; x = $FallbackX; z = ($FallbackZ + $DistM); targetId = -1; aimYaw = 0.0; aimYawDeg = 0.0; distM = $DistM }
}

function Invoke-GodotSetThirdPersonFollow {
    [CmdletBinding()]
    param([int]$Port, [double]$Dist = 7.5, [double]$Pitch = 20.0)
    [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/camera-mode' -Method Post -Body @{
        mode = '3rd'; dist = [math]::Round($Dist, 2); pitch = [math]::Round($Pitch, 1)
    } -TimeoutSec 3 -Retries 1)
}

function Get-VideoQaProbeCatalog {
    [CmdletBinding()]
    param($Plan = $null, $LiveAnchor = $null, $Landmarks = $null)

    $a = Resolve-VideoQaAnchorBundle -Plan $Plan -LiveAnchor $LiveAnchor -Landmarks $Landmarks
    $p = $a.Player; $vf = $a.VaultFence; $bs = $a.BuildSpot; $bv = $a.Boulevard
    $catalog = [ordered]@{
        'char_creator_turntable' = @{
            Index = 1; Folder = '01-char-creator-turntable'; Group = 'character'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 6
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 0; pitch = 10; dist = 3.2 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'walk_sprint_turn_loop' = @{
            Index = 2; Folder = '02-walk-sprint-turn-loop'; Group = 'character'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true; UseThirdPerson = $true; StepCount = 4
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 38; pitch = 20; dist = 7.5 }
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
            Anchor = $bs; Cam = @{ x = $bs.x; z = $bs.z; yaw = $bs.yaw; pitch = 22; dist = 9.5 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'melee_swing_and_grip' = @{
            Index = 6; Folder = '06-melee-swing-and-grip'; Group = 'combat'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 4
            Anchor = $bs; Cam = @{ x = $bs.x; z = $bs.z; yaw = 326; pitch = 14; dist = 3.8 }
            Atm = @{ hour = 12.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'firearm_aim_tracer_reload' = @{
            Index = 7; Folder = '07-firearm-aim-tracer-reload'; Group = 'combat'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 6
            Anchor = $bs; Cam = @{ x = $bs.x; z = $bs.z; yaw = 326; pitch = 11; dist = 3.2 }
            Atm = @{ hour = 12.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'combat_hit_ragdoll_gore' = @{
            Index = 8; Folder = '08-combat-hit-ragdoll-gore'; Group = 'combat'
            Day1 = $false; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 6
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = ($bv.yaw + 62.0); pitch = 16; dist = 6.2 }
            Atm = @{ hour = 14.0; weather = 'overcast'; horde = 0; hud = $true }
        }
        'vehicle_enter_drive_exit' = @{
            Index = 9; Folder = '09-vehicle-enter-drive-exit'; Group = 'world'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true; UseThirdPerson = $true; StepCount = 4
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 23; dist = 8.8 }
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
    $aliases = @{
        'run_stealth' = 'walk_sprint_turn_loop'; 'fence_vault' = 'fence_vault_jump'
        'weapons_combat' = 'melee_swing_and_grip'; 'vehicle_drive' = 'vehicle_enter_drive_exit'
        'house_enter' = 'house_enter_cutaway_interiors'; 'street_traffic' = 'civilian_traffic_and_walkers'
    }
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
    param([int]$Port, [double]$X, [double]$Z, [double]$Yaw, [double]$Pitch, [double]$Dist)
    [void](Invoke-GodotBridgeJson -Port $Port -Route '/camera' -Method Post -Body @{
        x = [math]::Round($X, 2); z = [math]::Round($Z, 2); yaw = [math]::Round($Yaw, 1); pitch = [math]::Round($Pitch, 1); dist = [math]::Round($Dist, 2)
    } -TimeoutSec 3 -Retries 1)
}

function Invoke-VideoQaProbeSetup {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec, [double]$LiveX, [double]$LiveZ, [hashtable]$ProbeState)

    [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body $Spec.Atm -Retries 1)
    switch ($ProbeId) {
        'char_creator_turntable' {
            # Open Character Creator BEFORE recording starts so ALL 9 frames showcase the full 360-deg turntable!
            [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'creator')
            Invoke-GodotCreatorYaw -Port $Port -YawDeg 0.0
        }
        'walk_sprint_turn_loop' { Invoke-GodotSetThirdPersonFollow -Port $Port -Dist 7.5 -Pitch 20.0 }
        'stealth_crouch_scaling' {
            [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg 28.0 -Mode '3rd' -Dist 6.5 -Pitch 20.0)
        }
        'fence_vault_jump' {
            $vf = $Spec.Anchor
            [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$vf.approachX) -Z ([double]$vf.approachZ) -YawDeg ([double]$vf.faceYaw) -Mode '3rd' -Dist 6.5 -Pitch 22.0)
            Sync-CloseFollowCamera -Port $Port -X ([double]$vf.x) -Z ([double]$vf.z) -Yaw ([double]$vf.camYaw) -Pitch 22.0 -Dist 6.5
        }
        'camera_mode_switch' { [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg ([double]$Spec.Anchor.yaw) -Mode '3rd' -Dist 9.5 -Pitch 22.0) }
        'melee_swing_and_grip' {
            # Unlocked RTS weapon-side front-3/4 close-up on tree+pole-free buildSpot!
            [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg 0.0 -CamYawDeg 326.0 -Mode 'rts' -Dist 3.8 -Pitch 14.0)
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_fire_axe' } } -Retries 1)
        }
        'firearm_aim_tracer_reload' {
            # Unlocked RTS weapon-side front-3/4 close-up showing lit face, 3D Glock, muzzle starburst, tracer & reload!
            [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg 0.0 -CamYawDeg 326.0 -Mode 'rts' -Dist 3.2 -Pitch 11.0)
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_glock' } } -Retries 1)
        }
        'combat_hit_ragdoll_gore' {
            # Open wide boulevard + pinned target 5.5m dead-ahead + unlocked side-3/4 camera framing shooter, zombie & asphalt!
            $bx = [double]$Spec.Anchor.x; $bz = [double]$Spec.Anchor.z; $by = [double]$Spec.Anchor.yaw
            [void](Invoke-GodotStagePlayer -Port $Port -X $bx -Z $bz -YawDeg $by -CamYawDeg ($by + 62.0) -Mode 'rts' -Dist 6.2 -Pitch 16.0)
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_glock' } } -Retries 1)
            $tgt = Invoke-GodotSpawnTarget -Port $Port -DistM 5.5 -FallbackX $bx -FallbackZ $bz
            $tx = [double]$tgt.x; $tz = [double]$tgt.z
            $aimDeg = if ($null -ne $tgt.aimYawDeg) { [double]$tgt.aimYawDeg } else { $by }
            $midX = ($bx + $tx) * 0.5; $midZ = ($bz + $tz) * 0.5
            $ProbeState['targetX'] = $tx; $ProbeState['targetZ'] = $tz; $ProbeState['midX'] = $midX; $ProbeState['midZ'] = $midZ; $ProbeState['camYaw'] = ($aimDeg + 62.0)
            if ($null -ne $tgt.targetId) { $ProbeState['targetId'] = [int]$tgt.targetId }
            Sync-CloseFollowCamera -Port $Port -X $midX -Z $midZ -Yaw ($aimDeg + 62.0) -Pitch 16.0 -Dist 6.2
        }
        'vehicle_enter_drive_exit' { [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg ([double]$Spec.Anchor.yaw) -Mode '3rd' -Dist 8.8 -Pitch 23.0) }
        'night_headlights_driving' { [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg ([double]$Spec.Anchor.yaw) -Mode '3rd' -Dist 8.8 -Pitch 23.0) }
        'house_exterior_windows_night' {
            # Tuck player/K9 cleanly to buildSpot; aim camera straight at House #78 road-facing facade along tree-free sightline!
            if ($null -ne $Spec.TuckSpot) { [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.TuckSpot.x) -Z ([double]$Spec.TuckSpot.z) -YawDeg 38.0 -Mode 'rts' -Dist 11.0 -Pitch 15.0) }
            $tx = if ($null -ne $Spec.Anchor.targetX) { [double]$Spec.Anchor.targetX } else { [double]$Spec.Anchor.x }
            $tz = if ($null -ne $Spec.Anchor.targetZ) { [double]$Spec.Anchor.targetZ } else { [double]$Spec.Anchor.z }
            Sync-CloseFollowCamera -Port $Port -X $tx -Z $tz -Yaw ([double]$Spec.Anchor.yaw - 5.0) -Pitch 15.0 -Dist 11.0
        }
        'house_enter_cutaway_interiors' {
            $hBld = if ($null -ne $Spec.Anchor.building) { [int]$Spec.Anchor.building } else { 0 }
            if ($hBld -ge 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 99 } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -Yaw 42.0 -Pitch 42.0 -Dist 15.0
        }
        'build_mode_blueprint_craft' { [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$Spec.Anchor.x) -Z ([double]$Spec.Anchor.z) -YawDeg ([double]$Spec.Anchor.yaw) -Mode '3rd' -Dist 9.5 -Pitch 26.0) }
        default {
            $cx = if ($Spec.FollowPlayer) { $LiveX } else { [double]$Spec.Cam.x }
            $cz = if ($Spec.FollowPlayer) { $LiveZ } else { [double]$Spec.Cam.z }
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
            # Keep Character Creator open across ALL frames, full 360-deg revolution (0->60->120->180->240->300 deg)!
            $yawStep = ($StepIndex * 60.0) % 360.0
            Invoke-GodotCreatorYaw -Port $Port -YawDeg $yawStep
        }
        'walk_sprint_turn_loop' {
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($LiveX + 7.5, 2); z = [math]::Round($LiveZ + 4.5, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1) }
            elseif ($StepIndex -eq $midStep) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($LiveX + 12.0, 2); z = [math]::Round($LiveZ - 3.5, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1) }
        }
        'stealth_crouch_scaling' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'stealth_toggle'; args = @{} } -Retries 1)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($LiveX + 4.5, 2); z = [math]::Round($LiveZ + 3.5, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            } elseif ($StepIndex -eq ($TotalSteps - 1)) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'stealth_toggle'; args = @{} } -Retries 1)
            }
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
            Sync-CloseFollowCamera -Port $Port -X ([double]$vf.x) -Z ([double]$vf.z) -Yaw ([double]$vf.camYaw) -Pitch 22.0 -Dist 6.5
        }
        'camera_mode_switch' {
            if ($StepIndex -eq 0) { Invoke-GodotSetThirdPersonFollow -Port $Port -Dist 9.5 -Pitch 22.0 }
            elseif ($StepIndex -eq 1) { [void](Invoke-GodotQaCameraMode -Port $Port -Mode '1st') }
            elseif ($StepIndex -eq 2) { [void](Invoke-GodotQaCameraMode -Port $Port -Mode 'rts') }
            else { Invoke-GodotSetThirdPersonFollow -Port $Port -Dist 9.5 -Pitch 22.0 }
        }
        'melee_swing_and_grip' {
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.melee'; args = @{ aimX = [math]::Round($LiveX, 2); aimZ = [math]::Round($LiveZ + 3.0, 2) } } -Retries 1)
            $cy = 326.0 + $StepIndex * 6.0
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw $cy -Pitch 14.0 -Dist 3.8
        }
        'firearm_aim_tracer_reload' {
            # Unlocked weapon-side front-3/4 close-up: 3 aimed Glock shots (#1-#5) -> real KI_Gun_Reload (#6-#9)!
            if ($StepIndex -le 2) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.fire'; args = @{ aimX = [math]::Round($LiveX, 2); aimZ = [math]::Round($LiveZ + 18.0, 2) } } -Retries 1)
            } elseif ($StepIndex -eq 3) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.reload'; args = @{} } -Retries 1)
            }
            $cy = 326.0 + $StepIndex * 4.0
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw $cy -Pitch 11.0 -Dist 3.2
        }
        'combat_hit_ragdoll_gore' {
            $tx = if ($ProbeState.ContainsKey('targetX')) { [double]$ProbeState['targetX'] } else { $LiveX }
            $tz = if ($ProbeState.ContainsKey('targetZ')) { [double]$ProbeState['targetZ'] } else { $LiveZ + 5.5 }
            $mx = if ($ProbeState.ContainsKey('midX')) { [double]$ProbeState['midX'] } else { ($LiveX + $tx) * 0.5 }
            $mz = if ($ProbeState.ContainsKey('midZ')) { [double]$ProbeState['midZ'] } else { ($LiveZ + $tz) * 0.5 }
            $cy = if ($ProbeState.ContainsKey('camYaw')) { [double]$ProbeState['camYaw'] } else { 62.0 }
            $fireArgs = @{ aimX = [math]::Round($tx, 2); aimZ = [math]::Round($tz, 2) }
            if ($ProbeState.ContainsKey('targetId') -and [int]$ProbeState['targetId'] -ge 0) { $fireArgs['targetId'] = [int]$ProbeState['targetId'] }
            if ($StepIndex -le 4) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.fire'; args = $fireArgs } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $mx -Z $mz -Yaw ($cy + $StepIndex * 2.5) -Pitch 16.0 -Dist 6.2
        }
        'vehicle_enter_drive_exit' {
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
            elseif ($StepIndex -lt ($TotalSteps - 1)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'drive_vehicle_step'; throttle = 0.85; steer = 0.0; seconds = 0.55 } -Retries 1) }
            else { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
        }
    }
}
