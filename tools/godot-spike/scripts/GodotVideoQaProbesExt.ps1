<#
.SYNOPSIS
  Extended Video QA Probe Catalog & Action Drivers for Probes 10..18 (W4-A4).
  Probe 10 uses boulevard-corridor trailing chase cam; Probe 11 holds camera rock-steady down 0..45m inner
  boulevard lanes; Probe 14 frames coastal bluff on left 25% + open ocean/horizon/sky; Probe 16 exits Build
  Mode early on step 3 (#8-#9 cleanly exited); Probe 18 paces Wanted HUD -> F5 -> F6 -> F7 -> F8 evenly;
  Probe 01 cleanup restores focus="full". Strictly PowerShell 5.1 compatible (< 450L).
#>

function Get-VideoQaProbeCatalogExt {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)]$Anchors)

    $h78 = $Anchors.House78; $bv = $Anchors.Boulevard; $hf = $Anchors.HillsideFence
    $cm = $Anchors.Commercial; $sh = $Anchors.Shoreline; $bs = $Anchors.BuildSpot
    return [ordered]@{
        'night_headlights_driving' = @{
            Index = 10; Folder = '10-night-headlights-driving'; Group = 'world'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true; UseThirdPerson = $true; StepCount = 4
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 16; dist = 8.2 }
            Atm = @{ hour = 22.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'civilian_traffic_and_walkers' = @{
            Index = 11; Folder = '11-civilian-traffic-and-walkers'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 4
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 15; dist = 14.0 }
            Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'house_exterior_windows_night' = @{
            Index = 12; Folder = '12-house-exterior-windows-night'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 4
            Anchor = $h78; TuckSpot = $bs
            Cam = @{ x = $h78.camX; z = $h78.camZ; yaw = $h78.yaw; pitch = 13.5; dist = 17.5 }
            Atm = @{ hour = 22.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'house_enter_cutaway_interiors' = @{
            Index = 13; Folder = '13-house-enter-cutaway-interiors'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $true; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 4
            Anchor = $h78; Commercial = $cm
            Cam = @{ x = $h78.x; z = $h78.z; yaw = 42; pitch = 44; dist = 24.0 }
            Atm = @{ hour = 13.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'day_dusk_night_rain_cycle' = @{
            Index = 14; Folder = '14-day-dusk-night-rain-cycle'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 5
            Anchor = $sh; Cam = @{ x = $sh.x; z = $sh.z; yaw = $sh.yaw; pitch = 9.5; dist = 24.0 }
            Atm = @{ hour = 6.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'roads_fences_and_hillsides' = @{
            Index = 15; Folder = '15-roads-fences-and-hillsides'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 4
            Anchor = $bv; HillsideStop = $hf
            Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 19; dist = 20.0 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'build_mode_blueprint_craft' = @{
            Index = 16; Folder = '16-build-mode-blueprint-craft'; Group = 'sandbox'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $true; StepCount = 5
            Anchor = $bs; Cam = @{ x = $bs.x; z = $bs.z; yaw = $bs.yaw; pitch = 26; dist = 9.5 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'outbreak_stage1_vs_stage3_horde' = @{
            Index = 17; Folder = '17-outbreak-stage1-vs-stage3-horde'; Group = 'combat'
            Day1 = $false; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 5
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 28; dist = 20.0 }
            Atm = @{ hour = 13.0; weather = 'clear'; horde = 0; outbreak = 0.0; hud = $true }
        }
        'factions_patrols_and_wanted' = @{
            Index = 18; Folder = '18-factions-patrols-and-wanted'; Group = 'sandbox'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 5
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 22; dist = 18.0 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; outbreak = 0.0; hud = $true }
        }
    }
}

function Invoke-VideoQaProbeStepExt {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec, [int]$StepIndex, [int]$TotalSteps, [double]$LiveX, [double]$LiveZ, [hashtable]$ProbeState)

    $ax = [double]$Spec.Anchor.x; $az = [double]$Spec.Anchor.z
    $frac = if ($TotalSteps -gt 1) { $StepIndex / [double]($TotalSteps - 1) } else { 0.0 }

    switch ($ProbeId) {
        'night_headlights_driving' {
            $driveYaw = ([double]$Spec.Anchor.yaw + 180.0) % 360.0
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
            elseif ($StepIndex -lt ($TotalSteps - 1)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'drive_vehicle_step'; throttle = 0.85; steer = 0.0; seconds = 0.55 } -Retries 1) }
            else {
                # Keep sedan smoothly pulling toward curb with headlights STILL ON illuminating the night asphalt in #9 (exit runs in Cleanup)!
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'drive_vehicle_step'; throttle = 0.18; steer = 0.08; seconds = 0.35 } -Retries 1)
            }
            [void](Invoke-GodotQaDriveChase -Port $Port -Dist 8.2 -Pitch 16.0 -PivotY 1.65 -FallbackYawDeg $driveYaw)
        }
        'civilian_traffic_and_walkers' {
            # Hold camera rock-steady down 0..45m inner boulevard lanes so rolling sedans visibly pass fixed storefronts!
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 14.0 }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw $baseYaw -Pitch 15.0 -Dist 14.0 -PivotY 2.0
        }
        'house_exterior_windows_night' {
            $tx = if ($null -ne $Spec.Anchor.targetX) { [double]$Spec.Anchor.targetX } else { $ax }
            $tz = if ($null -ne $Spec.Anchor.targetZ) { [double]$Spec.Anchor.targetZ } else { $az }
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 34.0 }
            $rad = $baseYaw * [math]::PI / 180.0
            Sync-CloseFollowCamera -Port $Port -X ($tx + [math]::Cos($rad) * 1.4) -Z ($tz - [math]::Sin($rad) * 1.4) -Yaw ($baseYaw - 2.0 + $frac * 10.0) -Pitch 13.5 -Dist 17.5 -PivotY 3.2
        }
        'house_enter_cutaway_interiors' {
            $hBld = if ($null -ne $Spec.Anchor.building) { [int]$Spec.Anchor.building } else { 0 }
            if ($StepIndex -eq 0) { Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw 42.0 -Pitch 44.0 -Dist 24.0 -PivotY 2.4 }
            elseif ($StepIndex -eq 1 -and $hBld -ge 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 0 } -Retries 1)
                Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw 46.0 -Pitch 44.0 -Dist 20.5 -PivotY 2.0
            } elseif ($StepIndex -eq 2) { Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw 54.0 -Pitch 44.0 -Dist 20.5 -PivotY 2.0 }
            elseif ($StepIndex -ge ($TotalSteps - 1)) {
                if ($hBld -ge 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 99 } -Retries 1) }
                Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw 44.0 -Pitch 44.0 -Dist 24.0 -PivotY 2.4
            }
        }
        'day_dusk_night_rain_cycle' {
            # Coastal bluff (~25% left) + open ocean/rain ripples + crisp horizon + full sky across 06:30->13:00->18:00->22:30!
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 235.0 }
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 6.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1) }
            elseif ($StepIndex -eq 1) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 13.0; weather = 'clear'; horde = 0; hud = $true } -Retries 1) }
            elseif ($StepIndex -eq 2) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 18.0; weather = 'rain'; horde = 0; hud = $true } -Retries 1) }
            else { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 22.5; weather = 'rain'; horde = 0; hud = $true } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw - 3.0 + $frac * 6.0) -Pitch 9.5 -Dist 24.0 -PivotY 3.0
        }
        'roads_fences_and_hillsides' {
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 14.0 }
            if ($StepIndex -eq 0) { Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw - 4.0) -Pitch 19.0 -Dist 20.0 }
            else {
                $hs = if ($null -ne $Spec.HillsideStop) { $Spec.HillsideStop } else { $Spec.Anchor }
                $hy = if ($null -ne $hs.yaw) { [double]$hs.yaw } else { 42.0 }
                Sync-CloseFollowCamera -Port $Port -X ([double]$hs.x) -Z ([double]$hs.z) -Yaw ($hy - 8.0 + ($StepIndex - 1) * 9.0) -Pitch 18.0 -Dist 12.0
            }
        }
        'build_mode_blueprint_craft' {
            # Exit Build Mode cleanly at Step 3 so #8-#9 unambiguously show exited HUD (0 ghost/toolbar remaining)!
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'build')
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{
                    action = 'place_wall'; args = @{ pieceId = 'wall'; tier = 1; x = [math]::Round($ax + 3.5, 2); z = [math]::Round($az + 1.5, 2) }
                } -Retries 1)
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'craft_item'; args = @{ recipeId = 'med_bandage'; autoGrant = $true } } -Retries 1)
            } elseif ($StepIndex -eq 3) {
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud')
            }
        }
        'outbreak_stage1_vs_stage3_horde' {
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 14.0 }
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 13.0; weather = 'clear'; horde = 0; outbreak = 0.0; hud = $true } -Retries 1) }
            elseif ($StepIndex -eq 1) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 15.0; weather = 'overcast'; horde = 24; outbreak = 0.85; hud = $true } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw + $frac * 10.0) -Pitch 28.0 -Dist 20.0
        }
        'factions_patrols_and_wanted' {
            # Evenly paced across 9 frames: #1-#2 boulevard+Wanted (already active from setup), #3-#4 F5, #5 F6, #6-#7 F7, #8-#9 F8!
            if ($StepIndex -eq 0) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud') }
            elseif ($StepIndex -eq 1) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f5') }
            elseif ($StepIndex -eq 2) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f6') }
            elseif ($StepIndex -eq 3) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f7') }
            else { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f8') }
        }
    }
}

function Invoke-VideoQaProbeCleanup {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec)

    if ($ProbeId -in @('melee_swing_and_grip', 'combat_hit_ragdoll_gore', 'outbreak_stage1_vs_stage3_horde')) {
        [void](Invoke-GodotQaResetOutbreak -Port $Port -Hour 11.5 -Weather 'clear' -WaitMs 300)
    } elseif ($ProbeId -in @('day_dusk_night_rain_cycle', 'night_headlights_driving', 'house_exterior_windows_night')) {
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 0; outbreak = 0.0; hud = $true } -Retries 1)
    }
    if ($ProbeId -eq 'night_headlights_driving') {
        $wv = Invoke-GodotBridgeJson -Port $Port -Route '/playtest/world-visuals' -Method Get -TimeoutSec 3 -Retries 1
        if ($null -ne $wv -and [bool]$wv.driveActive) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
    }
    if ($ProbeId -in @('vehicle_enter_drive_exit', 'night_headlights_driving')) { Invoke-GodotSetThirdPersonFollow -Port $Port -Dist 8.5 -Pitch 20.0 }
    if ($ProbeId -eq 'house_enter_cutaway_interiors') {
        if ($null -ne $Spec.Anchor.building -and [int]$Spec.Anchor.building -ge 0) {
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = [int]$Spec.Anchor.building; floor = 99 } -Retries 1)
        }
    }
    if ($ProbeId -eq 'char_creator_turntable') { [void](Invoke-GodotCreatorFocus -Port $Port -Focus 'full' -YawDeg 0.0) }
    if ($ProbeId -eq 'factions_patrols_and_wanted') { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'wanted.clear'; args = @{} } -Retries 1) }
    if ($ProbeId -eq 'camera_mode_switch') { Invoke-GodotSetThirdPersonFollow -Port $Port -Dist 9.5 -Pitch 22.0 }
    if ($ProbeId -in @('char_creator_turntable', 'build_mode_blueprint_craft', 'factions_patrols_and_wanted')) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud') }
}
