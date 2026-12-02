<#
.SYNOPSIS
  Extended Video QA Probe Catalog & Action Drivers for Probes 10..18 (W2-L5).
  Probe 10 tightens boulevard centerline driving cam (8.8m/23deg); Probe 12 frames House #78 along
  tree-free road-curb sightline; Probe 13 stays continuously on House #78 (intact->cutaway->restore);
  Probe 14 lands settled 22:30 midnight-navy storm across #7-#9 over open sea; Probe 15 shows road+fence+trees
  across #5-#9; Probe 17 holds Stage III horde=24 + outbreak=0.85 across #3-#9; Probe 18 shows Wanted >=1 star.
  Strictly PowerShell 5.1 compatible (< 450L).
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
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 23; dist = 8.8 }
            Atm = @{ hour = 22.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'civilian_traffic_and_walkers' = @{
            Index = 11; Folder = '11-civilian-traffic-and-walkers'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 4
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 16; dist = 14.0 }
            Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'house_exterior_windows_night' = @{
            Index = 12; Folder = '12-house-exterior-windows-night'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 4
            Anchor = $h78; TuckSpot = $bs
            Cam = @{ x = $h78.camX; z = $h78.camZ; yaw = $h78.yaw; pitch = 15; dist = 11.0 }
            Atm = @{ hour = 22.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'house_enter_cutaway_interiors' = @{
            Index = 13; Folder = '13-house-enter-cutaway-interiors'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $true; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 4
            Anchor = $h78; Commercial = $cm
            Cam = @{ x = $h78.x; z = $h78.z; yaw = 42; pitch = 42; dist = 15.0 }
            Atm = @{ hour = 13.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'day_dusk_night_rain_cycle' = @{
            Index = 14; Folder = '14-day-dusk-night-rain-cycle'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false; StepCount = 5
            Anchor = $sh; Cam = @{ x = $sh.x; z = $sh.z; yaw = $sh.yaw; pitch = 26; dist = 28.0 }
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
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $true; StepCount = 4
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
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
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
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
            elseif ($StepIndex -lt ($TotalSteps - 1)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'drive_vehicle_step'; throttle = 0.85; steer = 0.0; seconds = 0.55 } -Retries 1) }
            else { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
        }
        'civilian_traffic_and_walkers' {
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 14.0 }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw - 5.0 + $frac * 10.0) -Pitch 16.0 -Dist 14.0
        }
        'house_exterior_windows_night' {
            # Aim directly at House #78's road-facing facade along the verified tree-free road/curb sightline!
            $tx = if ($null -ne $Spec.Anchor.targetX) { [double]$Spec.Anchor.targetX } else { $ax }
            $tz = if ($null -ne $Spec.Anchor.targetZ) { [double]$Spec.Anchor.targetZ } else { $az }
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 34.0 }
            Sync-CloseFollowCamera -Port $Port -X $tx -Z $tz -Yaw ($baseYaw - 5.0 + $frac * 10.0) -Pitch 15.0 -Dist 11.0
        }
        'house_enter_cutaway_interiors' {
            # Continuously focused on House #78 ONLY: #1-#2 intact -> #3-#6 cutaway rooms & NPCs -> #7-#9 clean roof restore!
            $hBld = if ($null -ne $Spec.Anchor.building) { [int]$Spec.Anchor.building } else { 0 }
            if ($StepIndex -eq 0) {
                Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw 42.0 -Pitch 42.0 -Dist 15.0
            } elseif ($StepIndex -eq 1 -and $hBld -ge 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 0 } -Retries 1)
                Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw 46.0 -Pitch 44.0 -Dist 14.5
            } elseif ($StepIndex -eq 2) {
                Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw 54.0 -Pitch 44.0 -Dist 14.5
            } elseif ($StepIndex -ge ($TotalSteps - 1)) {
                if ($hBld -ge 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 99 } -Retries 1) }
                Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw 44.0 -Pitch 42.0 -Dist 15.0
            }
        }
        'day_dusk_night_rain_cycle' {
            # Step 0 (0.0s): 06:30 clear -> Step 1 (0.6s): 13:00 clear -> Step 2 (1.2s): 18:00 rain -> Steps 3-4 (1.8s..3.0s): settled 22:30 rain!
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 235.0 }
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 6.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1) }
            elseif ($StepIndex -eq 1) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 13.0; weather = 'clear'; horde = 0; hud = $true } -Retries 1) }
            elseif ($StepIndex -eq 2) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 18.0; weather = 'rain'; horde = 0; hud = $true } -Retries 1) }
            else { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 22.5; weather = 'rain'; horde = 0; hud = $true } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw - 6.0 + $frac * 12.0) -Pitch 26.0 -Dist 28.0
        }
        'roads_fences_and_hillsides' {
            # Stop 1 (Step 0, #1-#4): open downtown boulevard + distant hills; Stop 2 (Steps 1..3, #5-#9): road + timber fence + dappled trees!
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 14.0 }
            if ($StepIndex -eq 0) {
                Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw - 4.0) -Pitch 19.0 -Dist 20.0
            } else {
                $hs = if ($null -ne $Spec.HillsideStop) { $Spec.HillsideStop } else { $Spec.Anchor }
                $hy = if ($null -ne $hs.yaw) { [double]$hs.yaw } else { 42.0 }
                Sync-CloseFollowCamera -Port $Port -X ([double]$hs.x) -Z ([double]$hs.z) -Yaw ($hy - 8.0 + ($StepIndex - 1) * 9.0) -Pitch 18.0 -Dist 12.0
            }
        }
        'build_mode_blueprint_craft' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'build')
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{
                    action = 'place_wall'; args = @{ pieceId = 'wall'; tier = 1; x = [math]::Round($ax + 3.5, 2); z = [math]::Round($az + 1.5, 2) }
                } -Retries 1)
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'craft_item'; args = @{ recipeId = 'med_bandage'; autoGrant = $true } } -Retries 1)
            } elseif ($StepIndex -eq ($TotalSteps - 1)) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud') }
        }
        'outbreak_stage1_vs_stage3_horde' {
            # Step 0 (#1-#2): Stage I peaceful; Step 1..4 (#3-#9): sustained Stage III/IV horde=24 + outbreak=0.85! Cleanup resets after clip!
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 14.0 }
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 13.0; weather = 'clear'; horde = 0; outbreak = 0.0; hud = $true } -Retries 1)
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 15.0; weather = 'overcast'; horde = 24; outbreak = 0.85; hud = $true } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw + $frac * 10.0) -Pitch 28.0 -Dist 20.0
        }
        'factions_patrols_and_wanted' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud')
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'wanted.commit'; args = @{ crime = 'Assault' } } -Retries 1)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'npc_talk'; args = @{ speaker = 'Mara Chen'; faction = 'Civilians' } } -Retries 1)
            } elseif ($StepIndex -eq 1) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f5') }
            elseif ($StepIndex -eq 2) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f6') }
            elseif ($StepIndex -eq 3) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f7') }
            else { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f8') }
        }
    }
}

function Invoke-VideoQaProbeCleanup {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec)

    if ($ProbeId -in @('combat_hit_ragdoll_gore', 'outbreak_stage1_vs_stage3_horde', 'day_dusk_night_rain_cycle', 'night_headlights_driving', 'house_exterior_windows_night')) {
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 0; outbreak = 0.0; hud = $true } -Retries 1)
    }
    if ($ProbeId -eq 'house_enter_cutaway_interiors') {
        if ($null -ne $Spec.Anchor.building -and [int]$Spec.Anchor.building -ge 0) {
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = [int]$Spec.Anchor.building; floor = 99 } -Retries 1)
        }
    }
    if ($ProbeId -eq 'factions_patrols_and_wanted') {
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'wanted.clear'; args = @{} } -Retries 1)
    }
    if ($ProbeId -eq 'camera_mode_switch') { Invoke-GodotSetThirdPersonFollow -Port $Port -Dist 9.5 -Pitch 22.0 }
    if ($ProbeId -in @('char_creator_turntable', 'build_mode_blueprint_craft', 'factions_patrols_and_wanted')) {
        [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud')
    }
}
