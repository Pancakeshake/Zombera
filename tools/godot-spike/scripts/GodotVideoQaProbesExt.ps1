<#
.SYNOPSIS
  Extended Video QA Probe Catalog & Action Drivers for Probes 10..18 (AF-2).
  Uses GET /qa/landmarks sightlines (house78.camX/camZ, house78.building + commercial.building,
  shoreline, boulevard) and POST /qa/ui-screen (build, f5..f8, hud) so every strip has clear
  unobstructed framing and exercises real UI modes. Strictly PowerShell 5.1 compatible (< 450L).
#>

function Get-VideoQaProbeCatalogExt {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)]$Anchors)

    $p = $Anchors.Player; $h78 = $Anchors.House78; $bv = $Anchors.Boulevard
    $cm = $Anchors.Commercial; $sh = $Anchors.Shoreline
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
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 16; dist = 14.0 }
            Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'house_exterior_windows_night' = @{
            Index = 12; Folder = '12-house-exterior-windows-night'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $h78; Cam = @{ x = $h78.camX; z = $h78.camZ; yaw = $h78.yaw; pitch = 16; dist = 12.0 }
            Atm = @{ hour = 22.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'house_enter_cutaway_interiors' = @{
            Index = 13; Folder = '13-house-enter-cutaway-interiors'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $true; FollowPlayer = $false
            Anchor = $h78; Commercial = $cm
            Cam = @{ x = $h78.x; z = $h78.z; yaw = 45; pitch = 44; dist = 15.0 }
            Atm = @{ hour = 13.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'day_dusk_night_rain_cycle' = @{
            Index = 14; Folder = '14-day-dusk-night-rain-cycle'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $sh; Cam = @{ x = $sh.x; z = $sh.z; yaw = $sh.yaw; pitch = 16; dist = 34.0 }
            Atm = @{ hour = 6.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'roads_fences_and_hillsides' = @{
            Index = 15; Folder = '15-roads-fences-and-hillsides'; Group = 'world'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 20; dist = 20.0 }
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
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = ($bv.yaw + 70); pitch = 26; dist = 16.0 }
            Atm = @{ hour = 13.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'factions_patrols_and_wanted' = @{
            Index = 18; Folder = '18-factions-patrols-and-wanted'; Group = 'sandbox'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $false
            Anchor = $bv; Cam = @{ x = $bv.x; z = $bv.z; yaw = $bv.yaw; pitch = 22; dist = 18.0 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
    }
}

function Invoke-VideoQaProbeStepExt {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec, [int]$StepIndex, [int]$TotalSteps, [double]$LiveX, [double]$LiveZ)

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
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 14.0 }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw + $frac * 18.0) -Pitch 16.0 -Dist 14.0
        }
        'house_exterior_windows_night' {
            $cx = if ($null -ne $Spec.Anchor.camX) { [double]$Spec.Anchor.camX } else { $ax + 9.5 }
            $cz = if ($null -ne $Spec.Anchor.camZ) { [double]$Spec.Anchor.camZ } else { $az + 6.5 }
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 34.0 }
            Sync-CloseFollowCamera -Port $Port -X $cx -Z $cz -Yaw ($baseYaw - 10.0 + $frac * 24.0) -Pitch 16.0 -Dist 12.0
        }
        'house_enter_cutaway_interiors' {
            $hBld = if ($null -ne $Spec.Anchor.building) { [int]$Spec.Anchor.building } else { 0 }
            $cBld = if ($null -ne $Spec.Commercial -and $null -ne $Spec.Commercial.building) { [int]$Spec.Commercial.building } else { -1 }
            if ($StepIndex -eq 0 -and $hBld -ge 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 0 } -Retries 1)
                Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw 45.0 -Pitch 44.0 -Dist 15.0
            } elseif ($StepIndex -eq 2 -and $cBld -ge 0 -and $cBld -ne $hBld) {
                if ($hBld -ge 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 99 } -Retries 1) }
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $cBld; floor = 0 } -Retries 1)
                Sync-CloseFollowCamera -Port $Port -X ([double]$Spec.Commercial.x) -Z ([double]$Spec.Commercial.z) -Yaw 35.0 -Pitch 44.0 -Dist 18.0
            } elseif ($StepIndex -eq ($TotalSteps - 1)) {
                if ($hBld -ge 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 99 } -Retries 1) }
                if ($cBld -ge 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $cBld; floor = 99 } -Retries 1) }
            }
        }
        'day_dusk_night_rain_cycle' {
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 235.0 }
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 6.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1) }
            elseif ($StepIndex -eq 1) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 13.0; weather = 'clear'; horde = 0; hud = $true } -Retries 1) }
            elseif ($StepIndex -eq 2) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 18.8; weather = 'rain'; horde = 0; hud = $true } -Retries 1) }
            else { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 22.5; weather = 'rain'; horde = 0; hud = $true } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw + $frac * 20.0) -Pitch 16.0 -Dist 34.0
        }
        'roads_fences_and_hillsides' {
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw } else { 14.0 }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw - 15.0 + $frac * 65.0) -Pitch 20.0 -Dist 20.0
        }
        'build_mode_blueprint_craft' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'build')
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'place_wall'; args = @{ pieceId = 'wall'; tier = 1 } } -Retries 1)
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'craft_item'; args = @{ recipeId = 'med_bandage'; autoGrant = $true } } -Retries 1)
            } elseif ($StepIndex -eq ($TotalSteps - 1)) {
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud')
            }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (42.0 + $frac * 24.0) -Pitch 26.0 -Dist 9.5
        }
        'outbreak_stage1_vs_stage3_horde' {
            $baseYaw = if ($null -ne $Spec.Anchor.yaw) { [double]$Spec.Anchor.yaw + 70.0 } else { 95.0 }
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 13.0; weather = 'clear'; horde = 0; hud = $true } -Retries 1) }
            elseif ($StepIndex -eq 1) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 15.0; weather = 'overcast'; horde = 24; hud = $true } -Retries 1) }
            elseif ($StepIndex -eq ($TotalSteps - 1)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($baseYaw + $frac * 20.0) -Pitch 26.0 -Dist 16.0
        }
        'factions_patrols_and_wanted' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'npc_talk'; args = @{ speaker = 'Mara Chen'; faction = 'Civilians' } } -Retries 1)
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f5')
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f6')
            } elseif ($StepIndex -eq 2) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'wanted_escalate_clear'; args = @{ crime = 'Assault' } } -Retries 1)
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f7')
            } else {
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'f8')
            }
        }
    }
}

function Invoke-VideoQaProbeCleanup {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec)

    if ($ProbeId -in @('combat_hit_ragdoll_gore', 'outbreak_stage1_vs_stage3_horde', 'day_dusk_night_rain_cycle', 'night_headlights_driving', 'house_exterior_windows_night')) {
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1)
    }
    if ($ProbeId -eq 'house_enter_cutaway_interiors') {
        if ($null -ne $Spec.Anchor.building -and [int]$Spec.Anchor.building -ge 0) {
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = [int]$Spec.Anchor.building; floor = 99 } -Retries 1)
        }
        if ($null -ne $Spec.Commercial -and $null -ne $Spec.Commercial.building -and [int]$Spec.Commercial.building -ge 0) {
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = [int]$Spec.Commercial.building; floor = 99 } -Retries 1)
        }
    }
    if ($ProbeId -eq 'camera_mode_switch') {
        [void](Invoke-GodotQaCameraMode -Port $Port -Mode '3rd')
    }
    if ($ProbeId -in @('char_creator_turntable', 'build_mode_blueprint_craft', 'factions_patrols_and_wanted')) {
        [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud')
    }
}
