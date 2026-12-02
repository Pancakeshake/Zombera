<#
.SYNOPSIS
  Autonomous Pre-Playtest 6-Action Video QA Sweep (V2 — Token-Efficient Contact Sheets + MP4 + Telemetry Anomalies).
  Captures 6 motion probes against a running Godot playtest HTTP bridge (:8794) OR executes a 100% ZERO-GPU
  synthetic -SelfTest verifying local ffmpeg.exe, MP4 + 1920px 3x3 contact sheet generation, and anomaly detection.
  NEVER launches a Godot GPU window or acquires .gpu.lock during -SelfTest.
#>
[CmdletBinding()]
param(
    [int]$Port = 8794,
    [string]$OutRoot = "A:\Zombera\artifacts\godot-factory\video-qa",
    [string[]]$Probes = @('run_stealth', 'fence_vault', 'weapons_combat', 'vehicle_drive', 'house_enter', 'street_traffic'),
    [int]$ClipSeconds = 5,
    [int]$CaptureFps = 6,
    [switch]$UseGdiGrab,
    [switch]$SelfTest,
    [switch]$KeepFrames,
    [switch]$KeepSelfTestArtifacts
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'GodotVideoQaHelpers.ps1')

function New-SyntheticTestFrames {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$FrameDir,
        [int]$Count = 9
    )

    Add-Type -AssemblyName System.Drawing
    if (-not (Test-Path -LiteralPath $FrameDir)) { New-Item -ItemType Directory -Force -Path $FrameDir | Out-Null }
    $font = New-Object System.Drawing.Font('Consolas', 22, [System.Drawing.FontStyle]::Bold)
    $txtBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 240, 244, 248))
    $accentBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 224, 62, 54))
    $gridPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(90, 80, 96, 118), 1)
    try {
        for ($i = 1; $i -le $Count; $i++) {
            $bmp = New-Object System.Drawing.Bitmap(640, 360, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            try {
                $bg = [System.Drawing.Color]::FromArgb(255, 20 + ($i * 8), 28 + ($i * 5), 38 + ($i * 4))
                $g.Clear($bg)
                for ($gx = 0; $gx -lt 640; $gx += 64) { $g.DrawLine($gridPen, $gx, 0, $gx, 360) }
                for ($gy = 0; $gy -lt 360; $gy += 60) { $g.DrawLine($gridPen, 0, $gy, 640, $gy) }
                $cx = 54 + ($i - 1) * 62
                $cy = 180 + [int]([math]::Sin($i * 0.7) * 44)
                $g.FillEllipse($accentBrush, $cx - 24, $cy - 24, 48, 48)
                $g.DrawString("SYNTHETIC QA FRAME $i / $Count", $font, $txtBrush, 24, 22)
                $outFile = Join-Path $FrameDir ("frame_{0:D4}.png" -f $i)
                $bmp.Save($outFile, [System.Drawing.Imaging.ImageFormat]::Png)
            } finally {
                $g.Dispose(); $bmp.Dispose()
            }
        }
    } finally {
        $font.Dispose(); $txtBrush.Dispose(); $accentBrush.Dispose(); $gridPen.Dispose()
    }
}

function Invoke-VideoQaSelfTest {
    [CmdletBinding()]
    param([switch]$KeepArtifacts)

    $ff = Find-ZomberaFfmpeg
    if (-not $ff.Found) {
        throw "SelfTest FAILED: ffmpeg.exe not found on PATH, CapCut, or C:\ffmpeg\bin"
    }

    $tag = [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $tmpRoot = Join-Path ([System.IO.Path]::GetTempPath()) "zombera-video-qa-selftest-$tag"
    $frameDir = Join-Path $tmpRoot 'frames'
    $outDir = Join-Path $tmpRoot 'out'

    try {
        New-SyntheticTestFrames -FrameDir $frameDir -Count 9
        $cleanSamples = @(
            [PSCustomObject]@{ Fps = 62.0; FrameMs = 16.1; Zombies = 0; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; PlayerX = 100.0; PlayerY = 20.0; PlayerZ = 200.0; TerrainY = 20.0; IsCutawayTransition = $false },
            [PSCustomObject]@{ Fps = 60.5; FrameMs = 16.5; Zombies = 0; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; PlayerX = 103.2; PlayerY = 20.1; PlayerZ = 201.4; TerrainY = 20.0; IsCutawayTransition = $false },
            [PSCustomObject]@{ Fps = 58.2; FrameMs = 17.2; Zombies = 0; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; PlayerX = 107.8; PlayerY = 19.9; PlayerZ = 202.9; TerrainY = 20.0; IsCutawayTransition = $true }
        )
        $cleanEval = Test-VideoQaTelemetryAnomalies -ProbeId 'selftest_clean' -Samples $cleanSamples -ExpectDay1Peaceful -ExpectMovement -ExpectCutaway
        if (-not $cleanEval.Passed -or $cleanEval.AnomalyCount -ne 0) {
            throw "SelfTest FAILED: clean telemetry raised unexpected anomalies: $($cleanEval.AnomalyCodes -join ',')"
        }

        $faultSamples = @(
            [PSCustomObject]@{ Fps = 26.0; FrameMs = 52.4; Zombies = 3; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; PlayerX = 100.0; PlayerY = 19.40; PlayerZ = 200.0; TerrainY = 20.0; IsCutawayTransition = $true },
            [PSCustomObject]@{ Fps = 38.0; FrameMs = 47.0; Zombies = 2; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; PlayerX = 100.1; PlayerY = 19.50; PlayerZ = 200.1; TerrainY = 20.0; IsCutawayTransition = $false }
        )
        $faultEval = Test-VideoQaTelemetryAnomalies -ProbeId 'selftest_faults' -Samples $faultSamples -ExpectDay1Peaceful -ExpectMovement -ExpectCutaway
        $expectedCodes = @('FPS_DROP', 'FRAME_HITCH', 'DAY1_HORDE_LEAK', 'GROUND_SINK', 'CUTAWAY_SLOW', 'STATIC_PLAYER')
        $missing = @($expectedCodes | Where-Object { $faultEval.AnomalyCodes -notcontains $_ })
        if ($missing.Count -gt 0) {
            throw "SelfTest FAILED: anomaly detector missed codes: $($missing -join ',')"
        }

        $media = New-VideoClipAndContactSheet -FrameDir $frameDir -OutDir $outDir -FfmpegPath $ff.Path `
            -PreferredEncoder $ff.PreferredEncoder -Fps 8 -ProbeLabel '00-selftest-synthetic' `
            -FrameTelemetry $cleanSamples -AnomalyCodes @() -ClipWidth 1280 -ContactWidth 1920
        if (-not $media.Ok -or $media.ClipBytes -le 0 -or $media.ContactSheetBytes -le 0 -or $media.ContactWidth -ne 1920) {
            throw "SelfTest FAILED: invalid media output ($($media | ConvertTo-Json -Compress))"
        }

        $result = [ordered]@{
            ok                 = $true
            mode               = 'self_test_zero_gpu'
            ffmpegPath         = $ff.Path
            ffmpegSource       = $ff.Source
            encoderUsed        = $media.EncoderUsed
            availableEncoders  = $ff.Encoders
            clipBytes          = $media.ClipBytes
            contactSheetBytes  = $media.ContactSheetBytes
            contactDimensions  = "$($media.ContactWidth)x$($media.ContactHeight)"
            frameCount         = $media.FrameCount
            keyframeCount      = $media.KeyframeCount
            anomalyDetector    = [ordered]@{
                cleanPassed    = $cleanEval.Passed
                faultsDetected = $faultEval.AnomalyCount
                expectedFaults = $expectedCodes.Count
                codes          = $faultEval.AnomalyCodes
            }
            cleanedUp          = (-not $KeepArtifacts)
        }
        return $result
    } finally {
        if (-not $KeepArtifacts -and (Test-Path -LiteralPath $tmpRoot)) {
            try { Remove-Item -Recurse -Force -LiteralPath $tmpRoot -ErrorAction SilentlyContinue } catch {}
        }
    }
}

function Get-BridgeTelemetrySample {
    [CmdletBinding()]
    param(
        [int]$Port,
        [switch]$IsCutawayTransition
    )

    $st = Invoke-GodotBridgeJson -Port $Port -Route '/state' -Method Get -TimeoutSec 3 -Retries 1
    $wv = Invoke-GodotBridgeJson -Port $Port -Route '/playtest/world-visuals' -Method Get -TimeoutSec 3 -Retries 1

    $px = $null; $pz = $null
    if ($null -ne $wv) {
        if ([bool]$wv.driveActive) {
            $px = [double]$wv.drivePosX; $pz = [double]$wv.drivePosZ
        } elseif ($null -ne $wv.rtsTargetX -and ([math]::Abs([double]$wv.rtsTargetX) -gt 0.01 -or [math]::Abs([double]$wv.rtsTargetZ) -gt 0.01)) {
            $px = [double]$wv.rtsTargetX; $pz = [double]$wv.rtsTargetZ
        }
    }

    return [PSCustomObject]@{
        Utc                 = (Get-Date).ToUniversalTime().ToString('o')
        Fps                 = if ($null -ne $st) { [double]$st.fps } else { 0.0 }
        FrameMs             = if ($null -ne $st) { [double]$st.frameMs } else { 0.0 }
        DrawCalls           = if ($null -ne $st) { [int]$st.drawCalls } else { 0 }
        Zombies             = if ($null -ne $st) { [int]$st.zombies } else { 0 }
        Cars                = if ($null -ne $st) { [int]$st.cars } else { 0 }
        Peds                = if ($null -ne $st) { [int]$st.peds } else { 0 }
        Day                 = if ($null -ne $st) { [int]$st.day } else { 0 }
        OutbreakPhase       = if ($null -ne $st) { [string]$st.outbreakPhase } else { '' }
        PlayerX             = $px
        PlayerY             = $null
        PlayerZ             = $pz
        TerrainY            = $null
        DriveActive         = if ($null -ne $wv) { [bool]$wv.driveActive } else { $false }
        DriveSpeedKmh       = if ($null -ne $wv) { [double]$wv.driveSpeedKmh } else { 0.0 }
        IsCutawayTransition = [bool]$IsCutawayTransition
    }
}

function Get-ProbeDefinitions {
    [CmdletBinding()]
    param($Plan)

    $street = @{ x = 3720.0; z = 3310.0 }
    $near = @{ x = 3728.0; z = 3316.0; bIdx = 0 }
    if ($null -ne $Plan -and $null -ne $Plan.shots) {
        $s02 = @($Plan.shots) | Where-Object { $_.id -eq '02' } | Select-Object -First 1
        if ($null -ne $s02) { $street = @{ x = [double]$s02.x; z = [double]$s02.z } }
        $s04 = @($Plan.shots) | Where-Object { $_.id -eq '04' } | Select-Object -First 1
        if ($null -ne $s04) { $near = @{ x = [double]$s04.x; z = [double]$s04.z; bIdx = [int]$s04.cutawayBuilding } }
    }

    return [ordered]@{
        run_stealth    = @{ Folder = '01-run-stealth';    Day1 = $true;  Move = $true;  Cutaway = $false; Anchor = $street; Cam = @{ x = $street.x; z = $street.z; yaw = 42; pitch = 28; dist = 16 }; Atm = @{ hour = 10.5; weather = 'clear'; horde = 0; hud = $true } }
        fence_vault    = @{ Folder = '02-fence-vault';    Day1 = $true;  Move = $true;  Cutaway = $false; Anchor = $near;   Cam = @{ x = $near.x;   z = $near.z;   yaw = 58; pitch = 24; dist = 15 }; Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true } }
        weapons_combat = @{ Folder = '03-weapons-combat'; Day1 = $false; Move = $false; Cutaway = $false; Anchor = $street; Cam = @{ x = $street.x; z = $street.z; yaw = 110; pitch = 24; dist = 14 }; Atm = @{ hour = 14.0; weather = 'overcast'; horde = 0; hud = $true } }
        vehicle_drive  = @{ Folder = '04-vehicle-drive';  Day1 = $true;  Move = $true;  Cutaway = $false; Anchor = $street; Cam = @{ x = $street.x; z = $street.z; yaw = 35; pitch = 26; dist = 20 }; Atm = @{ hour = 11.5; weather = 'clear'; horde = 0; hud = $true } }
        house_enter    = @{ Folder = '05-house-enter';    Day1 = $true;  Move = $false; Cutaway = $true;  Anchor = $near;   Cam = @{ x = $near.x;   z = $near.z;   yaw = 45; pitch = 56; dist = 22 }; Atm = @{ hour = 12.0; weather = 'clear'; horde = 0; hud = $true } }
        street_traffic = @{ Folder = '06-street-traffic'; Day1 = $true;  Move = $false; Cutaway = $false; Anchor = $street; Cam = @{ x = $street.x; z = $street.z; yaw = 24; pitch = 20; dist = 26 }; Atm = @{ hour = 11.0; weather = 'clear'; horde = 0; hud = $true } }
    }
}

function Invoke-ProbeTickAction {
    [CmdletBinding()]
    param(
        [int]$Port,
        [string]$ProbeId,
        [hashtable]$Spec,
        [int]$StepIndex,
        [int]$TotalSteps
    )

    $ax = [double]$Spec.Anchor.x
    $az = [double]$Spec.Anchor.z
    $frac = if ($TotalSteps -gt 1) { $StepIndex / [double]($TotalSteps - 1) } else { 0.0 }
    switch ($ProbeId) {
        'run_stealth' {
            if ($StepIndex -eq 0 -or $StepIndex -eq [int]($TotalSteps / 2)) {
                $tx = [math]::Round($ax + 6.0 + ($frac * 12.0), 2)
                $tz = [math]::Round($az + 4.0 + ($frac * 8.0), 2)
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = $tx; z = $tz; order = 'MoveTo'; squadIdx = 0 })
            }
        }
        'fence_vault' {
            if ($StepIndex -eq 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = [math]::Round($ax + 7.5, 2); z = [math]::Round($az + 3.5, 2); order = 'MoveTo'; squadIdx = 0 })
            } elseif ($StepIndex -eq [int]($TotalSteps / 2)) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.dodge'; args = @{} })
            }
        }
        'weapons_combat' {
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_glock' } }) }
            elseif ($StepIndex -eq 2) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat_attack'; args = @{} }) }
            elseif ($StepIndex -eq [int]($TotalSteps / 2)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'equip_weapon'; args = @{ itemId = 'weapon_fire_axe' } }) }
            elseif ($StepIndex -eq [int]($TotalSteps / 2) + 2) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'combat.melee'; args = @{} }) }
        }
        'vehicle_drive' {
            if ($StepIndex -eq 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} }) }
            elseif ($StepIndex -lt ($TotalSteps - 1)) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'drive_vehicle_step'; throttle = 0.85; steer = 0.14; seconds = 0.45 }) }
            else { [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'vehicle_toggle'; args = @{} }) }
        }
        'house_enter' {
            if ($StepIndex -eq 2 -and $Spec.Anchor.bIdx -ge 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $Spec.Anchor.bIdx; floor = 0 })
            } elseif ($StepIndex -eq ($TotalSteps - 1) -and $Spec.Anchor.bIdx -ge 0) {
                [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $Spec.Anchor.bIdx; floor = 99 })
            }
        }
        'street_traffic' {
            $yaw = [math]::Round(24.0 + ($frac * 32.0), 1)
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/camera' -Method Post -Body @{ x = $ax; z = $az; yaw = $yaw; pitch = 20; dist = 26 })
        }
    }
}

function Invoke-LiveVideoQaSweep {
    [CmdletBinding()]
    param()

    $ff = Find-ZomberaFfmpeg
    if (-not $ff.Found) { throw "ffmpeg.exe not found on PATH, CapCut, or C:\ffmpeg\bin" }

    $health = Invoke-GodotBridgeJson -Port $Port -Route '/health' -Method Get -TimeoutSec 4 -Retries 3 -ThrowOnError
    if ($null -eq $health -or -not $health.ok) { throw "Godot bridge on 127.0.0.1:$Port did not return ok=true" }

    $plan = Invoke-GodotBridgeJson -Port $Port -Route '/qa/plan' -Method Get -TimeoutSec 6 -Retries 2
    $defs = Get-ProbeDefinitions -Plan $plan
    $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
    $runDir = Join-Path $OutRoot "sweep-$stamp"
    New-Item -ItemType Directory -Force -Path $runDir | Out-Null

    $totalFrames = [math]::Max(9, $ClipSeconds * $CaptureFps)
    $intervalMs = [int][math]::Max(40, [math]::Round(1000.0 / [math]::Max(1, $CaptureFps)))
    $probeReports = New-Object System.Collections.Generic.List[object]

    foreach ($pidKey in $Probes) {
        if (-not $defs.Contains($pidKey)) { continue }
        $spec = $defs[$pidKey]
        $probeDir = Join-Path $runDir $spec.Folder
        $frameDir = Join-Path $probeDir '_frames'
        New-Item -ItemType Directory -Force -Path $frameDir | Out-Null

        [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body $spec.Atm)
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/camera' -Method Post -Body $spec.Cam)
        Start-Sleep -Milliseconds 180

        $gdiProc = $null
        $gdiClip = Join-Path $probeDir 'clip_gdi.mp4'
        if ($UseGdiGrab) {
            $encArgs = Get-FfmpegVideoEncoderArgs -Encoder $ff.PreferredEncoder
            $gdiArgs = @('-y', '-hide_banner', '-loglevel', 'error', '-f', 'gdigrab', '-framerate', "$CaptureFps", '-t', "$ClipSeconds", '-i', 'desktop', '-vf', 'scale=1280:-2') + $encArgs + @('-an', $gdiClip)
            $gdiProc = Start-Process -FilePath $ff.Path -ArgumentList $gdiArgs -PassThru -NoNewWindow
        }

        $samples = New-Object System.Collections.Generic.List[object]
        $capturedCount = 0
        for ($f = 0; $f -lt $totalFrames; $f++) {
            $stepSw = [System.Diagnostics.Stopwatch]::StartNew()
            Invoke-ProbeTickAction -Port $Port -ProbeId $pidKey -Spec $spec -StepIndex $f -TotalSteps $totalFrames
            $isCutStep = ($pidKey -eq 'house_enter' -and $f -eq 2)
            $sample = Get-BridgeTelemetrySample -Port $Port -IsCutawayTransition:$isCutStep
            $samples.Add($sample)
            $frameFile = Join-Path $frameDir ("frame_{0:D4}.png" -f ($capturedCount + 1))
            $cap = Save-GodotBridgeFrame -Port $Port -OutPath $frameFile
            if ($cap.Ok) { $capturedCount++ }
            $stepSw.Stop()
            $waitMs = $intervalMs - [int]$stepSw.ElapsedMilliseconds
            if ($waitMs -gt 5) { Start-Sleep -Milliseconds $waitMs }
        }
        if ($null -ne $gdiProc -and -not $gdiProc.HasExited) { [void]$gdiProc.WaitForExit(8000) }

        $sampleArr = $samples.ToArray()
        $eval = Test-VideoQaTelemetryAnomalies -ProbeId $pidKey -Samples $sampleArr `
            -ExpectDay1Peaceful:([bool]$spec.Day1) -ExpectMovement:([bool]$spec.Move) -ExpectCutaway:([bool]$spec.Cutaway)
        $media = New-VideoClipAndContactSheet -FrameDir $frameDir -OutDir $probeDir -FfmpegPath $ff.Path `
            -PreferredEncoder $ff.PreferredEncoder -Fps $CaptureFps -ProbeLabel $spec.Folder `
            -FrameTelemetry $sampleArr -AnomalyCodes $eval.AnomalyCodes
        if ($UseGdiGrab -and (Test-Path -LiteralPath $gdiClip) -and (Get-Item -LiteralPath $gdiClip).Length -gt 0) {
            Move-Item -Force -LiteralPath $gdiClip -Destination $media.ClipPath
        }

        $telemetryPath = Join-Path $probeDir 'telemetry.json'
        ([ordered]@{ probeId = $pidKey; folder = $spec.Folder; metrics = $eval.Metrics; anomalies = $eval.Anomalies; samples = $sampleArr } | ConvertTo-Json -Depth 6) | Set-Content -LiteralPath $telemetryPath -Encoding UTF8
        if (-not $KeepFrames -and (Test-Path -LiteralPath $frameDir)) { try { Remove-Item -Recurse -Force -LiteralPath $frameDir -ErrorAction SilentlyContinue } catch {} }

        $probeReports.Add([PSCustomObject][ordered]@{
            probeId          = $pidKey
            folder           = $spec.Folder
            passed           = $eval.Passed
            contactSheetPath = $media.ContactSheetPath
            clipPath         = $media.ClipPath
            telemetryPath    = $telemetryPath
            clipBytes        = $media.ClipBytes
            contactBytes     = $media.ContactSheetBytes
            frameCount       = $media.FrameCount
            anomalyCount     = $eval.AnomalyCount
            anomalyCodes     = $eval.AnomalyCodes
            anomalies        = $eval.Anomalies
            metrics          = $eval.Metrics
        })
    }

    $reportArr = $probeReports.ToArray()
    $totalAnom = 0
    foreach ($pr in $reportArr) { $totalAnom += [int]$pr.anomalyCount }
    $flaggedClips = @($reportArr | Where-Object { $_.anomalyCount -gt 0 } | ForEach-Object { $_.clipPath })
    $summary = [ordered]@{
        ok                         = $true
        mode                       = if ($UseGdiGrab) { 'live_gdigrab' } else { 'live_bridge_screenshot' }
        utc                        = (Get-Date).ToUniversalTime().ToString('o')
        port                       = $Port
        runDir                     = $runDir
        ffmpegPath                 = $ff.Path
        encoderUsed                = $ff.PreferredEncoder
        probesRun                  = $reportArr.Length
        totalAnomalies             = $totalAnom
        contactSheets              = @($reportArr | ForEach-Object { $_.contactSheetPath })
        recommendedClipsToInspect  = $flaggedClips
        probes                     = $reportArr
    }

    $summaryPath = Join-Path $runDir 'sweep-summary.json'
    $latestPath = Join-Path $OutRoot 'latest-sweep-summary.json'
    $json = $summary | ConvertTo-Json -Depth 8
    Set-Content -LiteralPath $summaryPath -Value $json -Encoding UTF8
    Set-Content -LiteralPath $latestPath -Value $json -Encoding UTF8
    return $summary
}

$output = if ($SelfTest) {
    Invoke-VideoQaSelfTest -KeepArtifacts:$KeepSelfTestArtifacts
} else {
    Invoke-LiveVideoQaSweep
}
$output | ConvertTo-Json -Depth 8
