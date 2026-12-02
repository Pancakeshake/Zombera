<#
.SYNOPSIS
  Extended Video QA Probe Catalog & Action Drivers for Probes 10..18 (VQ-4).
  Covers night headlights driving, street-level traffic/walkers along Main St sightline,
  House #78 night windows (10088.76, 667.99), cutaway interiors, day-dusk-night-rain cycle,
  coastal hillsides & fences, build/craft, Stage I vs Stage III outbreak horde, and F1-F8/wanted HUD.
  Strictly PowerShell 5.1 compatible (< 450L).
#>

function Get-VideoQaProbeCatalogExt {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)]$Anchors)

    $p = $Anchors.Player; $st = $Anchors.Street; $h78 = $Anchors.House78; $fy = $Anchors.FenceYard
    return [ordered]@{
        'night_headlights_driving' = @{
            Index = 10; Folder = '10-night-headlights-driving'; Group = 'world'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 30; pitch = 20; dist = 12.0 }
            Atm = @{ hour = 22.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'civilian_traffic_and_walkers' = @{
            Index = 11; Folder = '11-civilian-traffic-and-walkers'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $st; Cam = @{ x = $st.x; z = $st.z; yaw = 12; pitch = 16; dist = 14.0 }
            Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'house_exterior_windows_night' = @{
            Index = 12; Folder = '12-house-exterior-windows-night'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $h78; Cam = @{ x = $h78.x; z = $h78.z; yaw = 22; pitch = 14; dist = 12.0 }
            Atm = @{ hour = 22.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'house_enter_cutaway_interiors' = @{
            Index = 13; Folder = '13-house-enter-cutaway-interiors'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $true; FollowPlayer = $false
            Anchor = $h78; Cam = @{ x = $h78.x; z = $h78.z; yaw = 45; pitch = 44; dist = 15.0 }
            Atm = @{ hour = 13.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'day_dusk_night_rain_cycle' = @{
            Index = 14; Folder = '14-day-dusk-night-rain-cycle'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $st; Cam = @{ x = $st.x; z = $st.z; yaw = 240; pitch = 18; dist = 36.0 }
            Atm = @{ hour = 6.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'roads_fences_and_hillsides' = @{
            Index = 15; Folder = '15-roads-fences-and-hillsides'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $fy; Cam = @{ x = $fy.x; z = $fy.z; yaw = 28; pitch = 22; dist = 22.0 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'build_mode_blueprint_craft' = @{
            Index = 16; Folder = '16-build-mode-blueprint-craft'; Group = 'sandbox'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 42; pitch = 26; dist = 9.5 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'outbreak_stage1_vs_stage3_horde' = @{
            Index = 17; Folder = '17-outbreak-stage1-vs-stage3-horde'; Group = 'combat'
            Day1 = $false; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $st; Cam = @{ x = $st.x; z = $st.z; yaw = 95; pitch = 26; dist = 16.0 }
            Atm = @{ hour = 13.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'factions_patrols_and_wanted' = @{
            Index = 18; Folder = '18-factions-patrols-and-wanted'; Group = 'sandbox'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $st; Cam = @{ x = $st.x; z = $st.z; yaw = 40; pitch = 24; dist = 18.0 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
    }
}

function Invoke-VideoQaProbeStepExt {
    [CmdletBinding()]
    param(
        [int]$Port,
        [string]$ProbeId,
        [hashtable]$Spec,
        [int]$StepIndex,
        [int]$TotalSteps,
        [double]$LiveX,
        [double]$LiveZ
    )

    $ax = [double]$Spec.Anchor.x; $az = [double]$Spec.Anchor.z
    $frac = if ($TotalSteps -gt 1) { $StepIndex / [double]($TotalSteps - 1) } else { 0.0 }

    switch ($ProbeId) {
        'night_headlights_driving' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 22.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1)
            } elseif ($StepIndex -lt ($TotalSteps - 1)) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'drive_vehicle_step'; throttle = 0.85; steer = 0.10; seconds = 0.55 } -Retries 1)
            } else {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (30.0 + $frac * 14.0) -Pitch 20.0 -Dist 12.0
        }
        'civilian_traffic_and_walkers' {
            $yaw = [math]::Round(12.0 + ($frac * 20.0), 1)
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw $yaw -Pitch 16.0 -Dist 14.0
        }
        'house_exterior_windows_night' {
            $yaw = [math]::Round(18.0 + ($frac * 54.0), 1)
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw $yaw -Pitch 14.0 -Dist 12.0
        }
        'house_enter_cutaway_interiors' {
            $bIdx = if ($null -ne $Spec.Anchor.bIdx) { [int]$Spec.Anchor.bIdx } else { 0 }
            if ($StepIndex -eq 1 -and $bIdx -ge 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $bIdx; floor = 0 } -Retries 1)
            } elseif ($StepIndex -eq ($TotalSteps - 1) -and $bIdx -ge 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $bIdx; floor = 99 } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw (45.0 + $frac * 18.0) -Pitch 44.0 -Dist 15.0
        }
        'day_dusk_night_rain_cycle' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 6.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1)
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 13.0; weather = 'clear'; horde = 0; hud = $true } -Retries 1)
            } elseif ($StepIndex -eq 2) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 18.8; weather = 'rain'; horde = 0; hud = $true } -Retries 1)
            } else {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 22.5; weather = 'rain'; horde = 0; hud = $true } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw (240.0 + $frac * 24.0) -Pitch 18.0 -Dist 36.0
        }
        'roads_fences_and_hillsides' {
            $yaw = [math]::Round(28.0 + ($frac * 85.0), 1)
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw $yaw -Pitch 22.0 -Dist 22.0
        }
        'build_mode_blueprint_craft' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'place_wall'; args = @{ pieceId = 'wall'; tier = 1 } } -Retries 1)
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'craft_item'; args = @{ recipeId = 'med_bandage'; autoGrant = $true } } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (42.0 + $frac * 24.0) -Pitch 26.0 -Dist 9.5
        }
        'outbreak_stage1_vs_stage3_horde' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 13.0; weather = 'clear'; horde = 0; hud = $true } -Retries 1)
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 15.0; weather = 'overcast'; horde = 24; hud = $true } -Retries 1)
            } elseif ($StepIndex -eq ($TotalSteps - 1)) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw (95.0 + $frac * 22.0) -Pitch 26.0 -Dist 16.0
        }
        'factions_patrols_and_wanted' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'npc_talk'; args = @{ speaker = 'Mara Chen'; faction = 'Civilians' } } -Retries 1)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/ui-screen' -Method Post -Body @{ screen = 'f5' } -Retries 1)
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/ui-screen' -Method Post -Body @{ screen = 'f6' } -Retries 1)
            } elseif ($StepIndex -eq 2) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'wanted_escalate_clear'; args = @{ crime = 'Assault' } } -Retries 1)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/ui-screen' -Method Post -Body @{ screen = 'f7' } -Retries 1)
            } else {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/ui-screen' -Method Post -Body @{ screen = 'hud' } -Retries 1)
            }
        }
    }
}

function Invoke-VideoQaProbeCleanup {
    [CmdletBinding()]
    param(
        [int]$Port,
        [string]$ProbeId,
        [hashtable]$Spec
    )

    if ($ProbeId -in @('combat_hit_ragdoll_gore', 'outbreak_stage1_vs_stage3_horde', 'day_dusk_night_rain_cycle', 'night_headlights_driving', 'house_exterior_windows_night')) {
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1)
    }
    if ($ProbeId -eq 'house_enter_cutaway_interiors' -and $null -ne $Spec.Anchor.bIdx -and [int]$Spec.Anchor.bIdx -ge 0) {
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = [int]$Spec.Anchor.bIdx; floor = 99 } -Retries 1)
    }
    if ($ProbeId -in @('char_creator_turntable', 'factions_patrols_and_wanted')) {
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/ui-screen' -Method Post -Body @{ screen = 'hud' } -Retries 1)
    }
}
