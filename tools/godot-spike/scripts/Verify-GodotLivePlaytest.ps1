<#
.SYNOPSIS
  Reusable fast Tier-1 live Playtest regression gate under .gpu.lock (G6 Phase 3 Parity).
  Boots Godot 4.7.2 on 127.0.0.1:<Port>, verifies /health capabilities + /audio/status buses,
  runs POST /playtest/probe (all 5 UnityCore probes), executes all 18 live Tier-1 survival,
  RPG, RTS command, and Character Creator rig actions, verifies 3D world visuals + RTS ground
  marker + live UMA appearance persistence + SFX playback, checks runtime logs for WARNING:/ERROR:,
  optionally captures live proof PNGs, and emits JSON.
#>
[CmdletBinding()]
param(
    [string]$Worktree = "",
    [string]$ProjectDir = "",
    [int]$Port = 8794,
    [string]$CaptureDir = ""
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
    actionsTotal = 18
    audioBusesReady = $false
    audioStatus = $null
    worldVisuals = $null
    saveReloadVerified = $false
    shotsCaptured = 0
    runtimeWarnings = 0
    error = ""
}

$verifyAction = {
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

        # Execute all 18 live Tier-1 survival, RPG, RTS move, Creator Rig, and persistence actions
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
            @{ Name = 'save_and_reload';       Body = '{"action":"save_and_reload","args":{"slot":"save_g6_verify"}}' }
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

        # Concrete post-action assertions across all 18 Tier-1 systems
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
            throw "save_and_reload did not verify all 7 restoration categories (including CharacterAppearanceProfile)"
        }
        $state.saveReloadVerified = $true

        # Verify Godot AudioServer buses & played SFX cues via GET /audio/status
        $audio = Invoke-RestMethod -Uri "$base/audio/status" -Method Get -TimeoutSec 5
        if ($null -eq $audio -or -not $audio.ok -or -not $audio.audioBusesReady -or [int]$audio.playedSfxCount -lt 18 -or [int]$audio.registeredCues -lt 9) {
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
        }

        # Verify 3D world visuals + RTS ground marker + restored Character Creator rig in Godot's scene tree
        $vis = Invoke-RestMethod -Uri "$base/playtest/world-visuals" -Method Get -TimeoutSec 5
        if ($null -eq $vis -or -not $vis.ok) { throw "GET /playtest/world-visuals failed" }
        if ([int]$vis.pieces -lt 1 -or [int]$vis.powerNodes -lt 2 -or [int]$vis.powerLines -lt 1 -or [int]$vis.farmPlots -lt 1 -or [int]$vis.fires -lt 1 -or [int]$vis.litFires -ne 0 -or -not $vis.containerOpen -or -not $vis.rtsMarkerActive -or [string]$vis.activeProfileName -ne 'Elena Vance') {
            throw "3D world visuals out of sync: $($vis | ConvertTo-Json -Compress)"
        }
        $state.worldVisuals = $vis

        # Optional live proof captures over warm /ui-screen + /screenshot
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
    saveReloadVerified = $state.saveReloadVerified
    worldVisuals = $state.worldVisuals
    shotsCaptured = $state.shotsCaptured
    runtimeWarnings = $state.runtimeWarnings
    wallMs = [int]$wallSw.ElapsedMilliseconds
}
if (-not $state.ok -and -not [string]::IsNullOrWhiteSpace($state.error)) {
    $outObj.error = $state.error
}

$outObj | ConvertTo-Json -Depth 4 -Compress
if (-not $state.ok) { exit 1 }
