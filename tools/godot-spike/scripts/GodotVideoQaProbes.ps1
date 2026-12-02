<#
.SYNOPSIS
  Video QA Probe Catalog (Probes 01..09) + Suite Resolver + Core Action Drivers (VQ-4).
  Anchors character & combat probes dead-center on the live player position (close follow-cam
  dist 3.2..11.0 m, pitch 10..24 deg) and residential fence probes on spatial-84 (10115, 639).
  Strictly PowerShell 5.1 compatible (< 450L).
#>

function Resolve-VideoQaAnchorBundle {
    [CmdletBinding()]
    param($Plan, $LiveAnchor)

    $playerX = 10094.0; $playerZ = 660.0
    if ($null -ne $LiveAnchor -and $null -ne $LiveAnchor.PlayerX -and ([math]::Abs([double]$LiveAnchor.PlayerX) -gt 1.0 -or [math]::Abs([double]$LiveAnchor.PlayerZ) -gt 1.0)) {
        $playerX = [double]$LiveAnchor.PlayerX
        $playerZ = [double]$LiveAnchor.PlayerZ
    } elseif ($null -ne $Plan -and $null -ne $Plan.shots) {
        $s02 = @($Plan.shots) | Where-Object { $_.id -eq '02' } | Select-Object -First 1
        if ($null -ne $s02) { $playerX = [double]$s02.x; $playerZ = [double]$s02.z }
    }

    $streetX = $playerX; $streetZ = $playerZ
    $nearBIdx = 0
    if ($null -ne $Plan -and $null -ne $Plan.shots) {
        $s02 = @($Plan.shots) | Where-Object { $_.id -eq '02' } | Select-Object -First 1
        if ($null -ne $s02) { $streetX = [double]$s02.x; $streetZ = [double]$s02.z }
        $s04 = @($Plan.shots) | Where-Object { $_.id -eq '04' } | Select-Object -First 1
        if ($null -ne $s04) { $nearBIdx = [int]$s04.cutawayBuilding }
    }

    # Spatial-84 canonical residential coordinates: House #78 (10088.76, 667.99) & fenced yard (10115, 639).
    $house78X = 10088.76; $house78Z = 667.99
    $fenceX = 10115.0; $fenceZ = 639.0
    if ($playerX -lt 9000.0 -and $null -ne $Plan -and $null -ne $Plan.shots) {
        $s04 = @($Plan.shots) | Where-Object { $_.id -eq '04' } | Select-Object -First 1
        if ($null -ne $s04) { $house78X = [double]$s04.x; $house78Z = [double]$s04.z }
        $fenceX = $streetX + 6.0; $fenceZ = $streetZ + 4.0
    }

    return [PSCustomObject]@{
        Player = @{ x = $playerX; z = $playerZ }
        Street = @{ x = $streetX; z = $streetZ }
        House78 = @{ x = $house78X; z = $house78Z; bIdx = $nearBIdx }
        FenceYard = @{ x = $fenceX; z = $fenceZ }
    }
}

function Get-VideoQaProbeCatalog {
    [CmdletBinding()]
    param($Plan = $null, $LiveAnchor = $null)

    $a = Resolve-VideoQaAnchorBundle -Plan $Plan -LiveAnchor $LiveAnchor
    $p = $a.Player; $fy = $a.FenceYard
    $catalog = [ordered]@{
        'char_creator_turntable' = @{
            Index = 1; Folder = '01-char-creator-turntable'; Group = 'character'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 0; pitch = 10; dist = 3.2 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $false }
        }
        'walk_sprint_turn_loop' = @{
            Index = 2; Folder = '02-walk-sprint-turn-loop'; Group = 'character'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 38; pitch = 19; dist = 7.5 }
            Atm = @{ hour = 10.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'stealth_crouch_scaling' = @{
            Index = 3; Folder = '03-stealth-crouch-scaling'; Group = 'character'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 45; pitch = 18; dist = 6.5 }
            Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'fence_vault_jump' = @{
            Index = 4; Folder = '04-fence-vault-jump'; Group = 'character'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true
            Anchor = $fy; Cam = @{ x = $fy.x; z = $fy.z; yaw = 52; pitch = 20; dist = 8.0 }
            Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'camera_mode_switch' = @{
            Index = 5; Folder = '05-camera-mode-switch'; Group = 'character'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 36; pitch = 22; dist = 9.5 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'melee_swing_and_grip' = @{
            Index = 6; Folder = '06-melee-swing-and-grip'; Group = 'combat'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 65; pitch = 16; dist = 5.5 }
            Atm = @{ hour = 12.0; weather = 'clear'; horde = 0; hud = $true }
        }
        'firearm_aim_tracer_reload' = @{
            Index = 7; Folder = '07-firearm-aim-tracer-reload'; Group = 'combat'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 72; pitch = 17; dist = 6.5 }
            Atm = @{ hour = 12.5; weather = 'clear'; horde = 0; hud = $true }
        }
        'combat_hit_ragdoll_gore' = @{
            Index = 8; Folder = '08-combat-hit-ragdoll-gore'; Group = 'combat'
            Day1 = $false; Move = $false; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 80; pitch = 20; dist = 7.5 }
            Atm = @{ hour = 14.0; weather = 'overcast'; horde = 1; hud = $true }
        }
        'vehicle_enter_drive_exit' = @{
            Index = 9; Folder = '09-vehicle-enter-drive-exit'; Group = 'world'
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 32; pitch = 20; dist = 11.0 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
        }
    }

    $ext = Get-VideoQaProbeCatalogExt -Anchors $a
    foreach ($k in $ext.Keys) { $catalog[$k] = $ext[$k] }
    return $catalog
}

function Resolve-VideoQaSuiteProbes {
    [CmdletBinding()]
    param(
        [string]$Suite = 'all',
        [string[]]$ExplicitProbes = @(),
        [Parameter(Mandatory = $true)]$Catalog
    )

    $aliases = @{
        'run_stealth'    = 'walk_sprint_turn_loop'
        'fence_vault'    = 'fence_vault_jump'
        'weapons_combat' = 'melee_swing_and_grip'
        'vehicle_drive'  = 'vehicle_enter_drive_exit'
        'house_enter'    = 'house_enter_cutaway_interiors'
        'street_traffic' = 'civilian_traffic_and_walkers'
    }

    if ($null -ne $ExplicitProbes -and $ExplicitProbes.Count -gt 0) {
        $resolved = New-Object System.Collections.Generic.List[string]
        foreach ($raw in $ExplicitProbes) {
            $k = $raw.Trim().ToLowerInvariant()
            if ($aliases.ContainsKey($k)) { $k = $aliases[$k] }
            if ($Catalog.Contains($k)) {
                $resolved.Add($k); continue
            }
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
    param(
        [int]$Port,
        [double]$X,
        [double]$Z,
        [double]$Yaw,
        [double]$Pitch,
        [double]$Dist
    )

    [void](Invoke-GodotBridgeJson -Port $Port -Route '/camera' -Method Post -Body @{
        x = [math]::Round($X, 2); z = [math]::Round($Z, 2); yaw = [math]::Round($Yaw, 1); pitch = [math]::Round($Pitch, 1); dist = [math]::Round($Dist, 2)
    } -TimeoutSec 3 -Retries 1)
}

function Invoke-VideoQaProbeStepCore {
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

    $frac = if ($TotalSteps -gt 1) { $StepIndex / [double]($TotalSteps - 1) } else { 0.0 }
    switch ($ProbeId) {
        'char_creator_turntable' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/ui-screen' -Method Post -Body @{ screen = 'hud' } -Retries 1)
            }
            $orbitYaw = [math]::Round($frac * 340.0, 1)
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw $orbitYaw -Pitch 10.0 -Dist 3.2
        }
        'walk_sprint_turn_loop' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($LiveX + 7.5, 2); z = [math]::Round($LiveZ + 4.5, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            } elseif ($StepIndex -eq [int]($TotalSteps / 2)) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($LiveX + 12.0, 2); z = [math]::Round($LiveZ - 3.5, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (38.0 + $frac * 28.0) -Pitch 19.0 -Dist 7.5
        }
        'stealth_crouch_scaling' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'stealth_toggle'; args = @{} } -Retries 1)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($LiveX + 5.5, 2); z = [math]::Round($LiveZ + 3.0, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            } elseif ($StepIndex -eq ($TotalSteps - 1)) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'stealth_toggle'; args = @{} } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (45.0 + $frac * 20.0) -Pitch 18.0 -Dist 6.5
        }
        'fence_vault_jump' {
            $ax = [double]$Spec.Anchor.x; $az = [double]$Spec.Anchor.z
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($ax + 6.5, 2); z = [math]::Round($az + 2.5, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            } elseif ($StepIndex -eq [int]($TotalSteps / 2)) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.dodge'; args = @{} } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (52.0 + $frac * 18.0) -Pitch 20.0 -Dist 8.0
        }
        'camera_mode_switch' {
            if ($StepIndex -eq 0) { Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw 36.0 -Pitch 22.0 -Dist 9.5 }
            elseif ($StepIndex -eq [int]($TotalSteps / 3)) { Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw 36.0 -Pitch 5.0 -Dist 2.0 }
            elseif ($StepIndex -eq [int]((2 * $TotalSteps) / 3)) { Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw 42.0 -Pitch 48.0 -Dist 34.0 }
            else { Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw 36.0 -Pitch 22.0 -Dist 9.5 }
        }
        'melee_swing_and_grip' {
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_fire_axe' } } -Retries 1) }
            elseif ($StepIndex -ge 1) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.melee'; args = @{} } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (65.0 + $frac * 24.0) -Pitch 16.0 -Dist 5.5
        }
        'firearm_aim_tracer_reload' {
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_glock' } } -Retries 1) }
            elseif ($StepIndex -eq 1 -or $StepIndex -eq 2) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.fire'; args = @{} } -Retries 1) }
            elseif ($StepIndex -eq ($TotalSteps - 1)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.reload'; args = @{} } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (72.0 + $frac * 18.0) -Pitch 17.0 -Dist 6.5
        }
        'combat_hit_ragdoll_gore' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 14.0; weather = 'overcast'; horde = 1; hud = $true } -Retries 1)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_glock' } } -Retries 1)
            } elseif ($StepIndex -lt ($TotalSteps - 1)) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat_attack'; args = @{} } -Retries 1)
            } else {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (80.0 + $frac * 20.0) -Pitch 20.0 -Dist 7.5
        }
        'vehicle_enter_drive_exit' {
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
            elseif ($StepIndex -lt ($TotalSteps - 1)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'drive_vehicle_step'; throttle = 0.85; steer = 0.16; seconds = 0.55 } -Retries 1) }
            else { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw (32.0 + $frac * 16.0) -Pitch 20.0 -Dist 11.0
        }
    }
}
