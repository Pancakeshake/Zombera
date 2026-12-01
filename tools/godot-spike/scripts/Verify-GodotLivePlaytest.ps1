<#
.SYNOPSIS
  Reusable fast Tier-1 live Playtest regression gate under .gpu.lock (G6 Phase 4 Parity).
  Boots Godot 4.7.2 on 127.0.0.1:<Port>, verifies /health capabilities + /audio/status buses,
  runs POST /playtest/probe (all 5 UnityCore probes), executes all 19 live Tier-1 survival,
  RPG, RTS command, Character Creator rig, and WASD vehicle driving actions, verifies 3D world
  visuals + SFX playback + 0 runtime warnings, optionally captures real-GPU vertical-slice
  proof PNGs (-ProofDir) or UI panel PNGs (-CaptureDir), and emits JSON.
#>
[CmdletBinding()]
param(
    [string]$Worktree = "",
    [string]$ProjectDir = "",
    [int]$Port = 8794,
    [string]$CaptureDir = "",
    [string]$ProofDir = "",
    [switch]$FastPlaytest
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ProjectDir)) {
    if (-not [string]::IsNullOrWhiteSpace($Worktree)) {
        $ProjectDir = Join-Path $Worktree 'tools\godot-spike'
    } else {
        $ProjectDir = Split-Path -Parent $PSScriptRoot
    }
}

$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
$lockScript = Join-Path $PSScriptRoot 'Acquire-GodotGpuLock.ps1'
if (-not (Test-Path -LiteralPath $godot)) { throw "Godot executable not found: $godot" }
if (-not (Test-Path -LiteralPath $lockScript)) { throw "GPU lock script missing: $lockScript" }

$wallSw = [System.Diagnostics.Stopwatch]::StartNew()
$state = @{
    ok = $false
    probeMs = 0.0
    probesPassed = 0
    actionsPassed = 0
    actionsTotal = 19
    audioBusesReady = $false
    audioStatus = $null
    parityHealth = $null
    worldVisuals = $null
    driveStep = $null
    saveReloadVerified = $false
    shotsCaptured = 0
    proofShots = @()
    runtimeWarnings = 0
    lockWaitMs = 0
    execMs = 0
    error = ""
}

$verifyAction = {
    $state.lockWaitMs = [int]$wallSw.ElapsedMilliseconds
    $execSw = [System.Diagnostics.Stopwatch]::StartNew()
    $base = "http://127.0.0.1:$Port"
    $proc = $null
    $tempLogs = [string]::IsNullOrWhiteSpace($CaptureDir)
    $logRoot = if ($tempLogs) { [System.IO.Path]::GetTempPath() } else { $CaptureDir }
    if (-not (Test-Path -LiteralPath $logRoot)) { New-Item -ItemType Directory -Force -Path $logRoot | Out-Null }
    $logTag = "playtest-$Port-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
    $outLog = Join-Path $logRoot "$logTag.out.log"
    $errLog = Join-Path $logRoot "$logTag.err.log"

    try {
        $args = @(
            '--rendering-driver', 'd3d12', '--windowed', '--resolution', '1920x1080',
            '--path', $ProjectDir, '--', '--skip-menu', '--bridge-port', "$Port"
        )
        if ($FastPlaytest) { $args += '--fast-playtest' }
        $proc = Start-Process -FilePath $godot -ArgumentList $args -PassThru -NoNewWindow `
            -RedirectStandardOutput $outLog -RedirectStandardError $errLog

        # Poll /health up to 150s (full wb-par-seed-1 + 206 GLBs cold boot takes ~60s)
        $health = $null
        $deadline = (Get-Date).AddSeconds(150)
        while ((Get-Date) -lt $deadline) {
            if ($proc.HasExited) { throw "Godot exited prematurely with code $($proc.ExitCode)" }
            try {
                $health = Invoke-RestMethod -Uri "$base/health" -Method Get -TimeoutSec 2
                if ($null -ne $health -and $health.ok) { break }
            } catch {
                Start-Sleep -Milliseconds 250
            }
        }
        if ($null -eq $health -or -not $health.ok) { throw "Timed out waiting for $base/health" }

        $caps = @($health.capabilities)
        if (($caps -notcontains 'playtest/probe') -or ($caps -notcontains 'playtest/action') -or ($caps -notcontains 'audio/status')) {
            throw "Bridge /health missing required capabilities (got: $($caps -join ','))"
        }

        # Run full_suite UnityCore probe (all 5 real UnityCore systems)
        $probe = Invoke-RestMethod -Uri "$base/playtest/probe" -Method Post -ContentType 'application/json' -Body '{"probe":"full_suite"}' -TimeoutSec 10
        if ($null -eq $probe -or -not $probe.ok) {
            throw "POST /playtest/probe full_suite failed: $($probe.summary)"
        }
        $state.probeMs = [math]::Round([double]$probe.elapsedMs, 2)
        $state.probesPassed = 5

        $initState = Invoke-RestMethod -Uri "$base/playtest/state" -Method Get -TimeoutSec 5
        $initPieces = @($initState.base.placedPieces).Count
        $initPower = @($initState.base.powerNodes).Count
        $initNearby = @($initState.inventory.nearbyLoot).Count
        $initCrafted = [int]$initState.crafting.craftedCount
        $initWeapon = [string]$initState.combat.equippedWeaponId

        # Execute all 19 live Tier-1 survival, RPG, RTS, Creator Rig, persistence & driving actions
        $actionSpecs = @(
            @{ Name = 'place_wall';            Body = '{"action":"place_wall","args":{"pieceId":"wall","tier":1}}' },
            @{ Name = 'place_generator';       Body = '{"action":"place_generator","args":{"kind":"generator"}}' },
            @{ Name = 'plant_crop';            Body = '{"action":"plant_crop","args":{"cropId":"potato","plotId":2}}' },
            @{ Name = 'ignite_fire';           Body = '{"action":"ignite_fire","args":{"fuel":3}}' },
            @{ Name = 'combat_attack';         Body = '{"action":"combat_attack","args":{}}' },
            @{ Name = 'vehicle_toggle';        Body = '{"action":"vehicle_toggle","args":{}}' },
            @{ Name = 'heal_wound';            Body = '{"action":"heal_wound","args":{"kind":"bandage","part":"LeftLeg"}}' },
            @{ Name = 'craft_item';            Body = '{"action":"craft_item","args":{"recipeId":"med_bandage","autoGrant":true}}' },
            @{ Name = 'loot_container';        Body = '{"action":"loot_container","args":{}}' },
            @{ Name = 'extinguish_fire';       Body = '{"action":"extinguish_fire","args":{}}' },
            @{ Name = 'equip_weapon';          Body = '{"action":"equip_weapon","args":{}}' },
            @{ Name = 'npc_talk';              Body = '{"action":"npc_talk","args":{"speaker":"Mara Chen","faction":"Civilians"}}' },
            @{ Name = 'trade_buy_sell';        Body = '{"action":"trade_buy_sell","args":{"itemId":"med_bandage","qty":1}}' },
            @{ Name = 'wanted_escalate_clear'; Body = '{"action":"wanted_escalate_clear","args":{"crime":"Assault"}}' },
            @{ Name = 'squad_order_formation'; Body = '{"action":"squad_order_formation","args":{"order":"Hold"}}' },
            @{ Name = 'rts_move_order';        Body = '{"action":"rts_move_order","x":3724.5,"z":3312.0,"order":"MoveTo","squadIdx":0}' },
            @{ Name = 'apply_creator_profile'; Body = '{"action":"apply_creator_profile","name":"Elena Vance","gender":"Female","outfit":"Tactical Vest","skinTint":"#c6926c","hairTint":"#52331f","clothingTint":"#752e2e"}' },
            @{ Name = 'save_and_reload';       Body = '{"action":"save_and_reload","args":{"slot":"save_g6_verify"}}' },
            @{ Name = 'drive_vehicle_step';    Body = '{"action":"drive_vehicle_step","throttle":1.0,"steer":0.25,"seconds":0.6}' }
        )

        $results = @{}
        foreach ($spec in $actionSpecs) {
            $res = Invoke-RestMethod -Uri "$base/playtest/action" -Method Post -ContentType 'application/json' -Body $spec.Body -TimeoutSec 8
            if ($null -eq $res -or -not $res.ok) {
                throw "Tier-1 action '$($spec.Name)' failed: $($res.summary)"
            }
            $results[$spec.Name] = $res
            $state.actionsPassed++
        }

        # Concrete post-action assertions across all 19 Tier-1 systems
        if (@($results['place_wall'].state.base.placedPieces).Count -le $initPieces) { throw "place_wall did not increment placedPieces" }
        if (@($results['place_generator'].state.base.powerNodes).Count -le $initPower) { throw "place_generator did not add power node" }
        $plot2 = @($results['plant_crop'].state.base.farmPlots) | Where-Object { $_.plotId -eq 2 } | Select-Object -First 1
        if ($null -eq $plot2 -or $plot2.stage -eq 'Empty') { throw "plant_crop did not plant plot 2" }
        if (@(@($results['ignite_fire'].state.base.fires) | Where-Object { $_.lit }).Count -lt 1) { throw "ignite_fire did not ignite fire" }
        if ([int]$results['craft_item'].state.crafting.craftedCount -le $initCrafted) { throw "craft_item did not increment craftedCount" }
        if (@($results['loot_container'].state.inventory.nearbyLoot).Count -ge $initNearby) { throw "loot_container did not transfer item from nearby container" }
        if (@(@($results['extinguish_fire'].state.base.fires) | Where-Object { $_.lit }).Count -ne 0) { throw "extinguish_fire left lit fire(s)" }
        $newWeapon = [string]$results['equip_weapon'].state.combat.equippedWeaponId
        if ($newWeapon -eq $initWeapon -or [string]::IsNullOrWhiteSpace($newWeapon)) { throw "equip_weapon did not switch weapon" }

        $npcDetail = $results['npc_talk'].detail
        if ($null -eq $npcDetail -or [string]::IsNullOrWhiteSpace([string]$npcDetail.line) -or [int]$npcDetail.afterStanding -le [int]$npcDetail.beforeStanding) {
            throw "npc_talk did not return live dialogue line & rapport gain"
        }
        $trDetail = $results['trade_buy_sell'].detail
        if ($null -eq $trDetail -or [int]$trDetail.afterBuyCash -ge [int]$trDetail.beforeCash -or [int]$trDetail.afterSellCash -le [int]$trDetail.afterBuyCash) {
            throw "trade_buy_sell did not prove cash buy/sell delta"
        }
        $wDetail = $results['wanted_escalate_clear'].detail
        if ($null -eq $wDetail -or [int]$wDetail.escalatedStars -le 0 -or [int]$wDetail.clearedStars -ne 0) {
            throw "wanted_escalate_clear did not escalate & clear stars"
        }
        $sqDetail = $results['squad_order_formation'].detail
        if ($null -eq $sqDetail -or [int]$sqDetail.squadCount -lt 1 -or [string]$sqDetail.squadOrder -ne 'Hold') {
            throw "squad_order_formation did not apply live squad command"
        }
        $rtsDetail = $results['rts_move_order'].detail
        if ($null -eq $rtsDetail -or -not $rtsDetail.markerActive -or [string]$rtsDetail.order -ne 'MoveTo' -or [math]::Abs([double]$rtsDetail.targetX - 3724.5) -gt 0.2) {
            throw "rts_move_order did not activate RTS ground marker & move target"
        }
        $crDetail = $results['apply_creator_profile'].detail
        if ($null -eq $crDetail -or [string]$crDetail.name -ne 'Elena Vance' -or [string]$crDetail.gender -ne 'Female' -or [string]$crDetail.clothingTintHex -ne '#752e2e') {
            throw "apply_creator_profile did not apply live rig profile"
        }
        $srDetail = $results['save_and_reload'].detail
        if ($null -eq $srDetail -or -not $srDetail.piecesRestored -or -not $srDetail.powerRestored -or -not $srDetail.cropsRestored -or -not $srDetail.inventoryRestored -or -not $srDetail.healthRestored -or -not $srDetail.formationsRestored -or -not $srDetail.appearanceRestored) {
            throw "save_and_reload did not verify all 7 restoration categories"
        }
        $state.saveReloadVerified = $true

        $drvDetail = $results['drive_vehicle_step'].detail
        if ($null -eq $drvDetail -or [double]$drvDetail.distanceMovedM -le 2.5 -or [double]$drvDetail.groundDeltaM -gt 0.15) {
            throw "drive_vehicle_step failed displacement/grounding: $($drvDetail | ConvertTo-Json -Compress)"
        }
        $state.driveStep = $drvDetail

        # Verify Godot AudioServer buses, spatial 3D soundscape & played SFX cues via GET /audio/status
        $audio = Invoke-RestMethod -Uri "$base/audio/status" -Method Get -TimeoutSec 5
        if ($null -eq $audio -or -not $audio.ok -or -not $audio.audioBusesReady -or [int]$audio.playedSfxCount -lt 19 -or [int]$audio.registeredCues -lt 11 -or [int]$audio.spatialPlayers -le 0 -or [string]::IsNullOrWhiteSpace([string]$audio.activeWeatherAmbience) -or -not $audio.engineActive -or [double]$audio.enginePitchScale -lt 0.75) {
            throw "Audio bridge check failed: $($audio | ConvertTo-Json -Compress)"
        }
        $state.audioBusesReady = [bool]$audio.audioBusesReady
        $state.audioStatus = [ordered]@{
            audioBusesReady = [bool]$audio.audioBusesReady
            driver = [string]$audio.driver
            busCount = [int]$audio.busCount
            registeredCues = [int]$audio.registeredCues
            playedSfxCount = [int]$audio.playedSfxCount
            lastCue = [string]$audio.lastCue
            spatialPlayers = [int]$audio.spatialPlayers
            playedSpatialCount = [int]$audio.playedSpatialCount
            activeWeatherAmbience = [string]$audio.activeWeatherAmbience
            engineActive = [bool]$audio.engineActive
            enginePitchScale = [double]$audio.enginePitchScale
        }

        # Verify live G1-G60 parity subsystems via GET /parity/health (EXP-051)
        $ph = Invoke-RestMethod -Uri "$base/parity/health" -Method Get -TimeoutSec 5
        $phOk = ($null -ne $ph -and [bool]$ph.ok -and [string]$ph.engine -eq 'godot-4.7.2' `
            -and $null -ne $ph.stealthAudio -and [int]$ph.stealthAudio.audioClipsTotal -ge 10000 -and [int]$ph.stealthAudio.audioCuesPlayed -ge 19 `
            -and $null -ne $ph.mobility -and [bool]$ph.mobility.drivingVehicle `
            -and $null -ne $ph.squadAndThreats -and [bool]$ph.squadAndThreats.rtsMarkerActive `
            -and $null -ne $ph.assetsAndParity -and [int]$ph.assetsAndParity.boughtGlbs -ge 30 `
            -and [int]$ph.assetsAndParity.urbanPackGlbs -ge 60 -and [int]$ph.assetsAndParity.propPackGlbs -ge 60 `
            -and [int]$ph.assetsAndParity.shadersLoaded -ge 5 -and [int]$ph.assetsAndParity.warFxTextures -ge 30 `
            -and [int]$ph.assetsAndParity.dojoPresets -ge 5 -and [bool]$ph.assetsAndParity.fireVefectsBound -and [bool]$ph.assetsAndParity.ballisticsWarFxBound)
        if (-not $phOk) {
            throw "GET /parity/health G1-G60 invariant check failed: $($ph | ConvertTo-Json -Depth 4 -Compress)"
        }
        $state.parityHealth = [ordered]@{
            ok = [bool]$ph.ok
            engine = [string]$ph.engine
            fps = [double]$ph.fps
            drivingVehicle = [bool]$ph.mobility.drivingVehicle
            stance = [string]$ph.stealthAudio.stance
            audioClipsTotal = [int]$ph.stealthAudio.audioClipsTotal
            audioCuesPlayed = [int]$ph.stealthAudio.audioCuesPlayed
            powerGridActive = [bool]$ph.worldUtilities.powerGridActive
            waterGridActive = [bool]$ph.worldUtilities.waterGridActive
            squadSize = [int]$ph.squadAndThreats.squadSize
            rtsMarkerActive = [bool]$ph.squadAndThreats.rtsMarkerActive
            boughtGlbs = [int]$ph.assetsAndParity.boughtGlbs
            urbanPackGlbs = [int]$ph.assetsAndParity.urbanPackGlbs
            propPackGlbs = [int]$ph.assetsAndParity.propPackGlbs
            shadersLoaded = [int]$ph.assetsAndParity.shadersLoaded
            warFxTextures = [int]$ph.assetsAndParity.warFxTextures
            fireVefectsBound = [bool]$ph.assetsAndParity.fireVefectsBound
            ballisticsWarFxBound = [bool]$ph.assetsAndParity.ballisticsWarFxBound
            dojoPresets = [int]$ph.assetsAndParity.dojoPresets
        }

        # Verify 3D world visuals + RTS ground marker + restored Character Creator rig + driven vehicle
        $vis = Invoke-RestMethod -Uri "$base/playtest/world-visuals" -Method Get -TimeoutSec 5
        if ($null -eq $vis -or -not $vis.ok) { throw "GET /playtest/world-visuals failed" }
        if ([int]$vis.pieces -lt 1 -or [int]$vis.powerNodes -lt 2 -or [int]$vis.powerLines -lt 1 -or [int]$vis.farmPlots -lt 1 -or [int]$vis.fires -lt 1 -or [int]$vis.litFires -ne 0 -or -not $vis.containerOpen -or -not $vis.rtsMarkerActive -or [string]$vis.activeProfileName -ne 'Elena Vance' -or -not $vis.driveActive) {
            throw "3D world visuals out of sync: $($vis | ConvertTo-Json -Compress)"
        }
        $state.worldVisuals = $vis

        # Optional G6 vertical-slice proof shots
        if (-not [string]::IsNullOrWhiteSpace($ProofDir)) {
            if (-not (Test-Path -LiteralPath $ProofDir)) { New-Item -ItemType Directory -Force -Path $ProofDir | Out-Null }
            $p0 = @($results['place_wall'].state.base.placedPieces)[0]
            $camX = if ($null -ne $p0) { [double]$p0.x } else { [double]$drvDetail.endX }
            $camZ = if ($null -ne $p0) { [double]$p0.z + 1.0 } else { [double]$drvDetail.endZ }

            # Place a powered lamp pole near the base generator so live overhead power lines span in frame
            $lampX = [math]::Round($camX - 5.0, 1)
            $lampZ = [math]::Round($camZ - 1.5, 1)
            Invoke-RestMethod -Uri "$base/playtest/action" -Method Post -ContentType 'application/json' -Body "{`"action`":`"power.add`",`"args`":{`"kind`":`"lamp`",`"x`":$lampX,`"z`":$lampZ}}" -TimeoutSec 5 | Out-Null

            # Place RTS move ring cleanly in view next to wall, generator+power line, farm plots, open crate & vehicle
            $ringX = [math]::Round($camX - 2.0, 1)
            $ringZ = [math]::Round($camZ - 1.2, 1)
            Invoke-RestMethod -Uri "$base/playtest/action" -Method Post -ContentType 'application/json' -Body "{`"action`":`"rts_move_order`",`"x`":$ringX,`"z`":$ringZ,`"order`":`"MoveTo`",`"squadIdx`":0}" -TimeoutSec 5 | Out-Null
            Invoke-RestMethod -Uri "$base/ui-screen" -Method Post -ContentType 'application/json' -Body '{"screen":"hud"}' -TimeoutSec 5 | Out-Null
            Invoke-RestMethod -Uri "$base/camera" -Method Post -ContentType 'application/json' -Body "{`"x`":$camX,`"z`":$camZ,`"yaw`":32,`"pitch`":35,`"dist`":22}" -TimeoutSec 5 | Out-Null
            Start-Sleep -Milliseconds 340
            $shot1 = Join-Path $ProofDir '01-rts-base-survival-live.png'
            Invoke-WebRequest -UseBasicParsing -Uri "$base/screenshot" -OutFile $shot1 -TimeoutSec 5 | Out-Null
            if (-not (Test-Path -LiteralPath $shot1) -or (Get-Item -LiteralPath $shot1).Length -le 0) { throw "Empty proof shot 1" }
            $state.proofShots += $shot1
            $state.shotsCaptured++

            # Switch warm to Character Creator with Elena Vance Female rig & outfit preview
            Invoke-RestMethod -Uri "$base/ui-screen" -Method Post -ContentType 'application/json' -Body '{"screen":"creator"}' -TimeoutSec 5 | Out-Null
            Start-Sleep -Milliseconds 420
            $shot2 = Join-Path $ProofDir '02-character-creator-female-live.png'
            Invoke-WebRequest -UseBasicParsing -Uri "$base/screenshot" -OutFile $shot2 -TimeoutSec 5 | Out-Null
            if (-not (Test-Path -LiteralPath $shot2) -or (Get-Item -LiteralPath $shot2).Length -le 0) { throw "Empty proof shot 2" }
            $state.proofShots += $shot2
            $state.shotsCaptured++
        }

        # Optional UI panel proof captures over warm /ui-screen + /screenshot
        if (-not [string]::IsNullOrWhiteSpace($CaptureDir)) {
            $shots = @(
                @{ Key = 'f1'; File = 'live-f1.png' },
                @{ Key = 'f2'; File = 'live-f2.png' },
                @{ Key = 'f3'; File = 'live-f3.png' },
                @{ Key = 'f5'; File = 'live-f5.png' },
                @{ Key = 'trade'; File = 'live-trade.png' },
                @{ Key = 'hud'; File = 'live-hud.png' }
            )
            foreach ($s in $shots) {
                $swBody = '{"screen":"' + $s.Key + '"}'
                $swRes = Invoke-RestMethod -Uri "$base/ui-screen" -Method Post -ContentType 'application/json' -Body $swBody -TimeoutSec 5
                if ($null -eq $swRes -or -not $swRes.ok) { throw "POST /ui-screen failed for $($s.Key)" }
                Start-Sleep -Milliseconds 180
                $outPng = Join-Path $CaptureDir $s.File
                Invoke-WebRequest -UseBasicParsing -Uri "$base/screenshot" -OutFile $outPng -TimeoutSec 5 | Out-Null
                if (-not (Test-Path -LiteralPath $outPng) -or (Get-Item -LiteralPath $outPng).Length -le 0) {
                    throw "Empty screenshot captured for $($s.File)"
                }
                $state.shotsCaptured++
            }
        }

        $state.ok = $true
    } finally {
        if ($null -ne $proc -and -not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            try { $proc.WaitForExit(3000) | Out-Null } catch {}
        }
        $logText = ''
        if (Test-Path -LiteralPath $outLog) { $logText += (Get-Content -LiteralPath $outLog -Raw -ErrorAction SilentlyContinue) + "`n" }
        if (Test-Path -LiteralPath $errLog) { $logText += (Get-Content -LiteralPath $errLog -Raw -ErrorAction SilentlyContinue) }
        $state.runtimeWarnings = ([regex]::Matches($logText, 'WARNING:|ERROR:')).Count
        if ($state.ok -and $state.runtimeWarnings -gt 0) {
            $state.ok = $false
            $state.error = "Detected $($state.runtimeWarnings) Godot runtime warning(s)/error(s)"
        }
        if ($tempLogs) {
            Remove-Item -LiteralPath $outLog -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $errLog -Force -ErrorAction SilentlyContinue
        }
        $execSw.Stop()
        $state.execMs = [int]$execSw.ElapsedMilliseconds
    }
}.GetNewClosure()

try {
    & $lockScript -Owner "verify-playtest-$Port" -Action $verifyAction -TimeoutSeconds 180
} catch {
    $state.ok = $false
    $state.error = $_.Exception.Message
}

$wallSw.Stop()
$outObj = [ordered]@{
    ok = $state.ok
    probeMs = $state.probeMs
    probesPassed = $state.probesPassed
    actionsPassed = $state.actionsPassed
    actionsTotal = $state.actionsTotal
    audioBusesReady = $state.audioBusesReady
    audioStatus = $state.audioStatus
    parityHealth = $state.parityHealth
    saveReloadVerified = $state.saveReloadVerified
    driveStep = $state.driveStep
    worldVisuals = $state.worldVisuals
    shotsCaptured = $state.shotsCaptured
    proofShots = $state.proofShots
    runtimeWarnings = $state.runtimeWarnings
    fastPlaytest = [bool]$FastPlaytest
    lockWaitMs = $state.lockWaitMs
    execMs = $state.execMs
    wallMs = if ($state.execMs -gt 0) { $state.execMs } else { [int]$wallSw.ElapsedMilliseconds }
    totalWallMs = [int]$wallSw.ElapsedMilliseconds
}
if (-not $state.ok -and -not [string]::IsNullOrWhiteSpace($state.error)) {
    $outObj.error = $state.error
}

$outObj | ConvertTo-Json -Depth 4 -Compress
if (-not $state.ok) { exit 1 }
