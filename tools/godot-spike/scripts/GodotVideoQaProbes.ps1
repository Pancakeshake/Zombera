<#
.SYNOPSIS
  Video QA Probe Catalog (Probes 01..09) + Landmarks Anchor Resolver + Core Drivers (AF-2).
  Uses live GET /qa/landmarks (house78, fencedYard, boulevard, commercial, shoreline),
  POST /qa/ui-screen (creator/hud/build/f5..f8), and POST /qa/camera-mode (3rd/1st/rts)
  with graceful static fallbacks. Strictly PowerShell 5.1 compatible (< 450L).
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

    $house78 = @{ x = 10088.76; z = 667.99; camX = 10098.5; camZ = 674.5; yaw = 34.0; building = $nearBIdx }
    $fencedYard = @{ x = 10115.0; z = 639.0; yaw = 52.0 }
    $boulevard = @{ x = $streetX; z = $streetZ; yaw = 14.0 }
    $commercial = @{ x = $streetX + 12.0; z = $streetZ - 8.0; building = $commBIdx }
    $shoreline = @{ x = $streetX; z = $streetZ; yaw = 235.0 }
    $landmarksUsed = $false

    if ($null -ne $Landmarks -and [bool]$Landmarks.ok) {
        $landmarksUsed = $true
        if ($null -ne $Landmarks.house78) {
            $h = $Landmarks.house78
            $hx = [double]$h.x; $hz = [double]$h.z
            $cx = if ($null -ne $h.camX) { [double]$h.camX } else { $hx + 9.5 }
            $cz = if ($null -ne $h.camZ) { [double]$h.camZ } else { $hz + 6.5 }
            $hy = if ($null -ne $h.yaw) { [double]$h.yaw } else { 34.0 }
            $hb = if ($null -ne $h.building) { [int]$h.building } else { $nearBIdx }
            $house78 = @{ x = $hx; z = $hz; camX = $cx; camZ = $cz; yaw = $hy; building = $hb }
        }
        if ($null -ne $Landmarks.fencedYard) {
            $fy = $Landmarks.fencedYard
            $fencedYard = @{ x = [double]$fy.x; z = [double]$fy.z; yaw = if ($null -ne $fy.yaw) { [double]$fy.yaw } else { 52.0 } }
        }
        if ($null -ne $Landmarks.boulevard) {
            $bv = $Landmarks.boulevard
            $boulevard = @{ x = [double]$bv.x; z = [double]$bv.z; yaw = if ($null -ne $bv.yaw) { [double]$bv.yaw } else { 14.0 } }
        }
        if ($null -ne $Landmarks.commercial) {
            $cm = $Landmarks.commercial
            $commercial = @{ x = [double]$cm.x; z = [double]$cm.z; building = if ($null -ne $cm.building) { [int]$cm.building } else { $commBIdx } }
        }
        if ($null -ne $Landmarks.shoreline) {
            $sh = $Landmarks.shoreline
            $shoreline = @{ x = [double]$sh.x; z = [double]$sh.z; yaw = if ($null -ne $sh.yaw) { [double]$sh.yaw } else { 235.0 } }
        }
    } elseif ($playerX -lt 9000.0 -and $null -ne $Plan -and $null -ne $Plan.shots) {
        $s04 = @($Plan.shots) | Where-Object { $_.id -eq '04' } | Select-Object -First 1
        if ($null -ne $s04) {
            $house78 = @{ x = [double]$s04.x; z = [double]$s04.z; camX = [double]$s04.x + 8.0; camZ = [double]$s04.z + 6.0; yaw = 34.0; building = $nearBIdx }
        }
        $fencedYard = @{ x = $streetX + 6.0; z = $streetZ + 4.0; yaw = 52.0 }
    }

    return [PSCustomObject]@{
        LandmarksUsed = $landmarksUsed
        Player        = @{ x = $playerX; z = $playerZ }
        House78       = $house78
        FencedYard    = $fencedYard
        Boulevard     = $boulevard
        Commercial    = $commercial
        Shoreline     = $shoreline
    }
}

function Get-VideoQaProbeCatalog {
    [CmdletBinding()]
    param($Plan = $null, $LiveAnchor = $null, $Landmarks = $null)

    $a = Resolve-VideoQaAnchorBundle -Plan $Plan -LiveAnchor $LiveAnchor -Landmarks $Landmarks
    $p = $a.Player; $fy = $a.FencedYard
    $catalog = [ordered]@{
        'char_creator_turntable' = @{
            Index = 1; Folder = '01-char-creator-turntable'; Group = 'character'
            Day1 = $true; Move = $false; Cutaway = $false; FollowPlayer = $true
            Anchor = $p; Cam = @{ x = $p.x; z = $p.z; yaw = 0; pitch = 10; dist = 3.2 }
            Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true }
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
            Day1 = $true; Move = $true; Cutaway = $false; FollowPlayer = $false
            Anchor = $fy; Cam = @{ x = $fy.x; z = $fy.z; yaw = $fy.yaw; pitch = 19; dist = 7.5 }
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

function Invoke-VideoQaProbeStepCore {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec, [int]$StepIndex, [int]$TotalSteps, [double]$LiveX, [double]$LiveZ)

    $frac = if ($TotalSteps -gt 1) { $StepIndex / [double]($TotalSteps - 1) } else { 0.0 }
    $midStep = [int][math]::Floor($TotalSteps / 2.0)

    switch ($ProbeId) {
        'char_creator_turntable' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'creator')
            } elseif ($StepIndex -ge $midStep) {
                if ($StepIndex -eq $midStep) { [void](Invoke-GodotQaUiScreen -Port $Port -Screen 'hud') }
                $subFrac = if ($TotalSteps -gt $midStep) { ($StepIndex - $midStep) / [double]([math]::Max(1, $TotalSteps - 1 - $midStep)) } else { 0.0 }
                Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw ([math]::Round($subFrac * 300.0, 1)) -Pitch 10.0 -Dist 3.2
            }
        }
        'walk_sprint_turn_loop' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($LiveX + 7.5, 2); z = [math]::Round($LiveZ + 4.5, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            } elseif ($StepIndex -eq $midStep) {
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
            $ax = [double]$Spec.Anchor.x; $az = [double]$Spec.Anchor.z; $ayaw = [double]$Spec.Anchor.yaw
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($ax + 4.0, 2); z = [math]::Round($az + 2.0, 2); order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            } elseif ($StepIndex -eq $midStep) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.dodge'; args = @{} } -Retries 1)
            }
            Sync-CloseFollowCamera -Port $Port -X $ax -Z $az -Yaw ($ayaw + $frac * 14.0) -Pitch 19.0 -Dist 7.5
        }
        'camera_mode_switch' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotQaCameraMode -Port $Port -Mode '3rd')
                Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw 36.0 -Pitch 22.0 -Dist 9.5
            } elseif ($StepIndex -eq 1) {
                [void](Invoke-GodotQaCameraMode -Port $Port -Mode '1st')
            } elseif ($StepIndex -eq 2) {
                [void](Invoke-GodotQaCameraMode -Port $Port -Mode 'rts')
                Sync-CloseFollowCamera -Port $Port -X $LiveX -Z $LiveZ -Yaw 42.0 -Pitch 48.0 -Dist 34.0
            } else {
                [void](Invoke-GodotQaCameraMode -Port $Port -Mode '3rd')
            }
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
