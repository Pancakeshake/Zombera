<#
.SYNOPSIS
  Autonomous Pre-Playtest 20-Strip Video QA Sweep (AF-2 + W2-4 + W3-A6).
  Primary capture mode: Godot's in-process GodotVideoClipRecorder via POST /qa/record_clip +
  GET /qa/record_status (zero Session-0 gdigrab error 5, zero /screenshot VRAM readback stall),
  anchored on live GET /qa/landmarks sightlines (including downtown boulevard, clear front-yard
  fencedYard, and sunlit grass buildSpot) + 3rd-person follow-cam tracking + <= 1 Hz telemetry
  polling, with graceful fallback to /screenshot if /qa/record_clip is 404.
  Outputs clip.mp4, 1920x1080 3x3 timestamped contact_sheet.png (plus 4x4 16-frame
  contact_sheet_16f.png for high-cadence Probe 20), sweep-summary.json, and
  defects-template.json. Supports -SelfTest (100% ZERO-GPU). PowerShell 5.1 clean (< 500L).
#>
[CmdletBinding()]
param(
    [int]$Port = 8794,
    [string]$OutRoot = "A:\Zombera\artifacts\godot-factory\video-qa",
    [ValidateSet('all', 'core', 'character', 'combat', 'world', 'sandbox', 'interiors', 'outbreak')][string]$Suite = 'all',
    [string[]]$Probes = @(),
    [int]$ClipSeconds = 3,
    [int]$CaptureFps = 8,
    [switch]$UseScreenshotBridge,
    [switch]$SelfTest,
    [switch]$KeepFrames,
    [switch]$KeepSelfTestArtifacts
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'GodotVideoQaHelpers.ps1')
. (Join-Path $PSScriptRoot 'GodotVideoQaProbesExt.ps1')
. (Join-Path $PSScriptRoot 'GodotVideoQaProbes.ps1')
. (Join-Path $PSScriptRoot 'GodotVideoQaProbesExtra.ps1')

function New-SyntheticTestFrames {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$FrameDir, [int]$Count = 9)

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
                $g.Clear([System.Drawing.Color]::FromArgb(255, 20 + ($i * 8), 28 + ($i * 5), 38 + ($i * 4)))
                for ($gx = 0; $gx -lt 640; $gx += 64) { $g.DrawLine($gridPen, $gx, 0, $gx, 360) }
                for ($gy = 0; $gy -lt 360; $gy += 60) { $g.DrawLine($gridPen, 0, $gy, 640, $gy) }
                $cx = 54 + ($i - 1) * 62; $cy = 180 + [int]([math]::Sin($i * 0.7) * 44)
                $g.FillEllipse($accentBrush, $cx - 24, $cy - 24, 48, 48)
                $g.DrawString("SYNTHETIC QA FRAME $i / $Count", $font, $txtBrush, 24, 22)
                $bmp.Save((Join-Path $FrameDir ("frame_{0:D4}.png" -f $i)), [System.Drawing.Imaging.ImageFormat]::Png)
            } finally { $g.Dispose(); $bmp.Dispose() }
        }
    } finally { $font.Dispose(); $txtBrush.Dispose(); $accentBrush.Dispose(); $gridPen.Dispose() }
}

function Invoke-VideoQaSelfTest {
    [CmdletBinding()]
    param([switch]$KeepArtifacts)

    $ff = Find-ZomberaFfmpeg
    if (-not $ff.Found) { throw "SelfTest FAILED: ffmpeg.exe not found on PATH, CapCut, or C:\ffmpeg\bin" }

    $mockLandmarks = [PSCustomObject]@{
        ok = $true
        house78    = [PSCustomObject]@{ x = 10088.76; z = 667.99; camX = 10099.2; camZ = 676.1; yaw = 32.0; building = 78 }
        fencedYard = [PSCustomObject]@{ x = 10099.2; z = 676.1; camX = 10099.2; camZ = 676.1; yaw = 32.0; targetX = 10088.76; targetZ = 667.99 }
        boulevard  = [PSCustomObject]@{ x = 10140.0; z = 620.0; yaw = 12.0; clearM = 11.4 }
        commercial = [PSCustomObject]@{ x = 10180.0; z = 610.0; building = 14 }
        shoreline  = [PSCustomObject]@{ x = 10040.0; z = 710.0; yaw = 225.0 }
        buildSpot  = [PSCustomObject]@{ x = 10118.4; z = 694.2; yaw = 38.0 }
    }
    $catalog = Get-VideoQaProbeCatalog -Landmarks $mockLandmarks
    $catalog = Merge-VideoQaProbeCatalogExtra -Catalog $catalog -Landmarks $mockLandmarks
    if ($catalog.Count -ne 20) { throw "SelfTest FAILED: expected 20 registered video probes, got $($catalog.Count)" }
    if ($catalog['house_exterior_windows_night'].Cam.x -ne 10099.2) { throw "SelfTest FAILED: house78.camX landmark not applied" }
    if ($catalog['fence_vault_jump'].Cam.x -ne 10099.2 -or $catalog['fence_vault_jump'].Cam.dist -ne 6.5 -or $catalog['fence_vault_jump'].Cam.pitch -ne 22) { throw "SelfTest FAILED: fencedYard landmark or 6.5m/22deg framing not applied" }
    if ($catalog['build_mode_blueprint_craft'].Cam.x -ne 10118.4) { throw "SelfTest FAILED: buildSpot landmark not applied" }
    if ($catalog['outbreak_stage1_vs_stage3_horde'].Cam.dist -ne 20.0 -or $catalog['outbreak_stage1_vs_stage3_horde'].Cam.pitch -ne 28) { throw "SelfTest FAILED: probe 17 boulevard framing not 20m/28deg" }
    if ($catalog['house_enter_cutaway_interiors'].Anchor.building -ne 78 -or $catalog['house_enter_cutaway_interiors'].Commercial.building -ne 14) {
        throw "SelfTest FAILED: house78/commercial cutaway building indices not applied"
    }
    if ($catalog['house_walkthrough_and_doors'].Group -ne 'interiors' -or $catalog['house_walkthrough_and_doors'].Anchor.building -ne 78) {
        throw "SelfTest FAILED: probe 19 house_walkthrough_and_doors not configured on House #78"
    }
    if ($catalog['horde_animation_smoothness'].Group -ne 'outbreak' -or $catalog['horde_animation_smoothness'].HighCadenceFrames -ne 16 -or $catalog['horde_animation_smoothness'].Atm.horde -ne 12) {
        throw "SelfTest FAILED: probe 20 horde_animation_smoothness not configured for 16f + 12 zombies"
    }

    $suiteCounts = [ordered]@{}
    foreach ($sn in @('all', 'core', 'character', 'combat', 'world', 'sandbox', 'interiors', 'outbreak')) {
        $suiteCounts[$sn] = (Resolve-VideoQaSuiteProbesExtra -Suite $sn -Catalog $catalog).Count
    }
    if ($suiteCounts['all'] -ne 20) { throw "SelfTest FAILED: -Suite all resolved $($suiteCounts['all']) instead of 20" }

    $tag = [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $tmpRoot = Join-Path ([System.IO.Path]::GetTempPath()) "zombera-video-qa-selftest-$tag"
    $frameDir = Join-Path $tmpRoot 'frames'; $outDir = Join-Path $tmpRoot 'out'; $vidOutDir = Join-Path $tmpRoot 'from_clip'
    New-Item -ItemType Directory -Force -Path $vidOutDir | Out-Null

    try {
        New-SyntheticTestFrames -FrameDir $frameDir -Count 16
        $cleanSamples = @(
            [PSCustomObject]@{ Fps = 62.0; FrameMs = 16.1; Zombies = 0; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; ExpectPeaceful = $true; PlayerX = 10088.76; PlayerY = 20.0; PlayerZ = 667.99; TerrainY = 20.0; IsCutawayTransition = $false },
            [PSCustomObject]@{ Fps = 60.5; FrameMs = 16.5; Zombies = 0; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; ExpectPeaceful = $true; PlayerX = 10092.10; PlayerY = 20.1; PlayerZ = 669.40; TerrainY = 20.0; IsCutawayTransition = $false },
            [PSCustomObject]@{ Fps = 58.2; FrameMs = 17.2; Zombies = 0; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; ExpectPeaceful = $true; PlayerX = 10096.40; PlayerY = 19.9; PlayerZ = 670.90; TerrainY = 20.0; IsCutawayTransition = $true }
        )
        $cleanEval = Test-VideoQaTelemetryAnomalies -ProbeId 'selftest_clean' -Samples $cleanSamples -ExpectDay1Peaceful -ExpectMovement -ExpectCutaway
        if (-not $cleanEval.Passed -or $cleanEval.AnomalyCount -ne 0) { throw "SelfTest FAILED: clean telemetry raised anomalies" }

        $faultSamples = @(
            [PSCustomObject]@{ Fps = 26.0; FrameMs = 52.4; Zombies = 3; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; ExpectPeaceful = $true; PlayerX = 10088.76; PlayerY = 19.40; PlayerZ = 667.99; TerrainY = 20.0; IsCutawayTransition = $true },
            [PSCustomObject]@{ Fps = 38.0; FrameMs = 47.0; Zombies = 2; Day = 1; OutbreakPhase = 'STAGE I - INCIPIENT'; ExpectPeaceful = $true; PlayerX = 10088.86; PlayerY = 19.50; PlayerZ = 668.09; TerrainY = 20.0; IsCutawayTransition = $false }
        )
        $faultEval = Test-VideoQaTelemetryAnomalies -ProbeId 'selftest_faults' -Samples $faultSamples -ExpectDay1Peaceful -ExpectMovement -ExpectCutaway
        $expectedCodes = @('FPS_DROP', 'FRAME_HITCH', 'DAY1_HORDE_LEAK', 'GROUND_SINK', 'CUTAWAY_SLOW', 'STATIC_PLAYER')
        $missing = @($expectedCodes | Where-Object { $faultEval.AnomalyCodes -notcontains $_ })
        if ($missing.Count -gt 0) { throw "SelfTest FAILED: anomaly detector missed codes: $($missing -join ',')" }

        $media = New-VideoClipAndContactSheet -FrameDir $frameDir -OutDir $outDir -FfmpegPath $ff.Path `
            -PreferredEncoder $ff.PreferredEncoder -Fps 8 -ProbeLabel '00-selftest-synthetic' `
            -FrameTelemetry $cleanSamples -AnomalyCodes @() -ClipWidth 1280 -ContactWidth 1920
        if (-not $media.Ok -or $media.ClipBytes -le 0 -or $media.ContactSheetBytes -le 0 -or $media.ContactWidth -ne 1920) { throw "SelfTest FAILED: invalid media output" }

        $fromVid = New-ContactSheetFromVideoClip -ClipPath $media.ClipPath -OutDir $vidOutDir -FfmpegPath $ff.Path `
            -Fps 8 -ProbeLabel '00-selftest-inprocess-extract' -FrameTelemetry $cleanSamples -AnomalyCodes @() -ContactWidth 1920
        if (-not $fromVid.Ok -or $fromVid.ContactSheetBytes -le 0 -or $fromVid.ContactWidth -ne 1920) { throw "SelfTest FAILED: clip extract failed" }

        $sheet16 = New-ContactSheet16FromVideoClip -ClipPath $media.ClipPath -OutDir $vidOutDir -FfmpegPath $ff.Path `
            -ExtractFps 8.0 -ProbeLabel '20-selftest-horde-16f' -FrameTelemetry $cleanSamples -AnomalyCodes @() -ContactWidth 1920
        if (-not $sheet16.Ok -or $sheet16.Bytes -le 0 -or $sheet16.Width -ne 1920 -or $sheet16.KeyframeCount -ne 16) { throw "SelfTest FAILED: 16-frame 4x4 contact_sheet_16f.png build failed" }

        return [ordered]@{
            ok = $true; mode = 'self_test_zero_gpu'; primaryCaptureMode = 'inprocess_recorder'
            registeredProbeCount = $catalog.Count; registeredProbes = @($catalog.Values | ForEach-Object { $_.Folder })
            suiteCounts = $suiteCounts; landmarksVerified = $true; buildSpotVerified = $true; fencedYardClearVerified = $true
            ffmpegPath = $ff.Path; ffmpegSource = $ff.Source; encoderUsed = $media.EncoderUsed
            clipBytes = $media.ClipBytes; contactSheetBytes = $media.ContactSheetBytes
            contactDimensions = "$($media.ContactWidth)x$($media.ContactHeight)"; videoExtractBytes = $fromVid.ContactSheetBytes
            contactSheet16Bytes = $sheet16.Bytes; contactSheet16Dimensions = "$($sheet16.Width)x$($sheet16.Height)"
            anomalyDetector = [ordered]@{ cleanPassed = $cleanEval.Passed; faultsDetected = $faultEval.AnomalyCount; expectedFaults = $expectedCodes.Count; codes = $faultEval.AnomalyCodes }
            cleanedUp = (-not $KeepArtifacts)
        }
    } finally {
        if (-not $KeepArtifacts -and (Test-Path -LiteralPath $tmpRoot)) {
            try { Remove-Item -Recurse -Force -LiteralPath $tmpRoot -ErrorAction SilentlyContinue } catch {}
        }
    }
}

function Get-BridgeTelemetrySample {
    [CmdletBinding()]
    param([int]$Port, [switch]$IsCutawayTransition, [bool]$ExpectPeaceful = $true)

    $st = Invoke-GodotBridgeJson -Port $Port -Route '/state' -Method Get -TimeoutSec 3 -Retries 1
    $wv = Invoke-GodotBridgeJson -Port $Port -Route '/playtest/world-visuals' -Method Get -TimeoutSec 3 -Retries 1
    $px = $null; $py = $null; $pz = $null; $ty = $null
    if ($null -ne $wv) {
        if ([bool]$wv.driveActive) { $px = [double]$wv.drivePosX; $pz = [double]$wv.drivePosZ }
        elseif ($null -ne $wv.playerX -and ([math]::Abs([double]$wv.playerX) -gt 0.01 -or [math]::Abs([double]$wv.playerZ) -gt 0.01)) { $px = [double]$wv.playerX; $pz = [double]$wv.playerZ }
        elseif ($null -ne $wv.rtsTargetX -and ([math]::Abs([double]$wv.rtsTargetX) -gt 0.01 -or [math]::Abs([double]$wv.rtsTargetZ) -gt 0.01)) { $px = [double]$wv.rtsTargetX; $pz = [double]$wv.rtsTargetZ }
        if ($null -ne $wv.playerY) { $py = [double]$wv.playerY }
        if ($null -ne $wv.terrainY) { $ty = [double]$wv.terrainY }
    }
    return [PSCustomObject]@{
        Utc = (Get-Date).ToUniversalTime().ToString('o')
        Fps = if ($null -ne $st) { [double]$st.fps } else { 0.0 }
        FrameMs = if ($null -ne $st) { [double]$st.frameMs } else { 0.0 }
        DrawCalls = if ($null -ne $st) { [int]$st.drawCalls } else { 0 }
        Zombies = if ($null -ne $st) { [int]$st.zombies } else { 0 }
        Cars = if ($null -ne $st) { [int]$st.cars } else { 0 }
        Peds = if ($null -ne $st) { [int]$st.peds } else { 0 }
        Day = if ($null -ne $st) { [int]$st.day } else { 0 }
        OutbreakPhase = if ($null -ne $st) { [string]$st.outbreakPhase } else { '' }
        PlayerX = $px; PlayerY = $py; PlayerZ = $pz; TerrainY = $ty
        EquippedWeaponKey = if ($null -ne $wv -and $null -ne $wv.equippedWeaponKey) { [string]$wv.equippedWeaponKey } else { '' }
        DriveActive = if ($null -ne $wv) { [bool]$wv.driveActive } else { $false }
        ExpectPeaceful = $ExpectPeaceful; IsCutawayTransition = [bool]$IsCutawayTransition
    }
}

function Invoke-LiveProbeCaptureFallback {
    [CmdletBinding()]
    param(
        [int]$Port, [string]$ProbeId, [hashtable]$Spec, [string]$ProbeDir, [string]$FfmpegPath,
        [string]$PreferredEncoder, [int]$CaptureFps, [double]$LiveX, [double]$LiveZ, [hashtable]$ProbeState
    )
    $frameDir = Join-Path $ProbeDir '_frames'
    New-Item -ItemType Directory -Force -Path $frameDir | Out-Null
    $samples = New-Object System.Collections.Generic.List[object]
    $totalFrames = if ($null -ne $Spec.HighCadenceFrames -and [int]$Spec.HighCadenceFrames -gt 9) { [int]$Spec.HighCadenceFrames } else { 9 }
    $sleepMs = if ($null -ne $Spec.FrameIntervalMs -and [int]$Spec.FrameIntervalMs -gt 40) { [int]$Spec.FrameIntervalMs } else { 140 }
    for ($f = 0; $f -lt $totalFrames; $f++) {
        if ($Spec.Index -le 9) { Invoke-VideoQaProbeStepCore -Port $Port -ProbeId $ProbeId -Spec $Spec -StepIndex $f -TotalSteps $totalFrames -LiveX $LiveX -LiveZ $LiveZ -ProbeState $ProbeState }
        elseif ($Spec.Index -le 18) { Invoke-VideoQaProbeStepExt -Port $Port -ProbeId $ProbeId -Spec $Spec -StepIndex $f -TotalSteps $totalFrames -LiveX $LiveX -LiveZ $LiveZ -ProbeState $ProbeState }
        else { [void](Invoke-VideoQaProbeStepExtra -Port $Port -ProbeId $ProbeId -Spec $Spec -StepIndex $f -TotalSteps $totalFrames -LiveX $LiveX -LiveZ $LiveZ -ProbeState $ProbeState) }
        $isCut = (($ProbeId -eq 'house_enter_cutaway_interiors' -and ($f -eq 0 -or $f -eq 2)) -or ($ProbeId -eq 'house_walkthrough_and_doors' -and $f -eq 2))
        $isPeace = [bool]$Spec.Day1 -or ($ProbeId -eq 'outbreak_stage1_vs_stage3_horde' -and $f -eq 0)
        $midIdx = [int][math]::Floor($totalFrames / 2)
        if ($f -eq 0 -or $f -eq $midIdx -or $f -eq ($totalFrames - 1) -or $isCut) {
            $s = Get-BridgeTelemetrySample -Port $Port -IsCutawayTransition:$isCut -ExpectPeaceful:$isPeace
            $samples.Add($s)
            if ($null -ne $s.PlayerX -and $null -ne $s.PlayerZ) { $LiveX = [double]$s.PlayerX; $LiveZ = [double]$s.PlayerZ }
        }
        [void](Save-GodotBridgeFrame -Port $Port -OutPath (Join-Path $frameDir ("frame_{0:D4}.png" -f ($f + 1))))
        Start-Sleep -Milliseconds $sleepMs
    }
    $sampleArr = $samples.ToArray()
    $eval = Test-VideoQaTelemetryAnomalies -ProbeId $ProbeId -Samples $sampleArr `
        -ExpectDay1Peaceful:([bool]$Spec.Day1) -ExpectMovement:([bool]$Spec.Move) -ExpectCutaway:([bool]$Spec.Cutaway)
    $effFps = if ($totalFrames -ge 16) { 6 } else { [math]::Min(6, $CaptureFps) }
    $media = New-VideoClipAndContactSheet -FrameDir $frameDir -OutDir $ProbeDir -FfmpegPath $FfmpegPath `
        -PreferredEncoder $PreferredEncoder -Fps $effFps -ProbeLabel $Spec.Folder `
        -FrameTelemetry $sampleArr -AnomalyCodes $eval.AnomalyCodes
    $sheet16 = $null
    if ($totalFrames -ge 16) {
        $fList = @(Get-ChildItem -LiteralPath $frameDir -Filter 'frame_*.png' -File | Sort-Object Name)
        if ($fList.Count -gt 0) {
            $sheet16 = Build-ContactSheet16FromFrames -Frames $fList -OutDir $ProbeDir -FfmpegPath $FfmpegPath `
                -Fps ([double]$effFps) -ProbeLabel $Spec.Folder -FrameTelemetry $sampleArr -AnomalyCodes $eval.AnomalyCodes
        }
    }
    if (-not $KeepFrames -and (Test-Path -LiteralPath $frameDir)) { try { Remove-Item -Recurse -Force -LiteralPath $frameDir -ErrorAction SilentlyContinue } catch {} }
    return [PSCustomObject]@{ Eval = $eval; Media = $media; Sheet16 = $sheet16; Samples = $sampleArr; Mode = 'bridge_screenshot_fallback' }
}

function Invoke-LiveVideoQaSweep {
    [CmdletBinding()]
    param()

    $ff = Find-ZomberaFfmpeg
    if (-not $ff.Found) { throw "ffmpeg.exe not found on PATH, CapCut, or C:\ffmpeg\bin" }
    $health = Invoke-GodotBridgeJson -Port $Port -Route '/health' -Method Get -TimeoutSec 4 -Retries 3 -ThrowOnError
    if ($null -eq $health -or -not $health.ok) { throw "Godot bridge on 127.0.0.1:$Port did not return ok=true" }

    $plan = Invoke-GodotBridgeJson -Port $Port -Route '/qa/plan' -Method Get -TimeoutSec 6 -Retries 2
    $landmarks = Invoke-GodotBridgeJson -Port $Port -Route '/qa/landmarks' -Method Get -TimeoutSec 4 -Retries 1
    $landmarksUsed = ($null -ne $landmarks -and [bool]$landmarks.ok)
    $initSample = Get-BridgeTelemetrySample -Port $Port
    $catalog = Get-VideoQaProbeCatalog -Plan $plan -LiveAnchor $initSample -Landmarks $landmarks
    $catalog = Merge-VideoQaProbeCatalogExtra -Catalog $catalog -Plan $plan -LiveAnchor $initSample -Landmarks $landmarks
    $selectedIds = Resolve-VideoQaSuiteProbesExtra -Suite $Suite -ExplicitProbes $Probes -Catalog $catalog
    if ($selectedIds.Count -eq 0) { throw "No valid probes matched Suite='$Suite' Probes='$($Probes -join ',')'" }

    $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
    $runDir = Join-Path $OutRoot "sweep-$stamp"
    New-Item -ItemType Directory -Force -Path $runDir | Out-Null
    $probeReports = New-Object System.Collections.Generic.List[object]

    foreach ($pidKey in $selectedIds) {
        $spec = $catalog[$pidKey]
        $probeDir = Join-Path $runDir $spec.Folder
        New-Item -ItemType Directory -Force -Path $probeDir | Out-Null

        $preSample = Get-BridgeTelemetrySample -Port $Port
        $liveX = if ($null -ne $preSample.PlayerX) { [double]$preSample.PlayerX } else { [double]$spec.Anchor.x }
        $liveZ = if ($null -ne $preSample.PlayerZ) { [double]$preSample.PlayerZ } else { [double]$spec.Anchor.z }
        $probeState = @{}
        if (-not (Invoke-VideoQaProbeSetupExtra -Port $Port -ProbeId $pidKey -Spec $spec -LiveX $liveX -LiveZ $liveZ -ProbeState $probeState)) {
            Invoke-VideoQaProbeSetup -Port $Port -ProbeId $pidKey -Spec $spec -LiveX $liveX -LiveZ $liveZ -ProbeState $probeState
        }
        Start-Sleep -Milliseconds 160
        $postSetup = Get-BridgeTelemetrySample -Port $Port
        if ($null -ne $postSetup.PlayerX -and $null -ne $postSetup.PlayerZ) { $liveX = [double]$postSetup.PlayerX; $liveZ = [double]$postSetup.PlayerZ }

        $stepCount = if ($null -ne $spec.StepCount -and [int]$spec.StepCount -gt 0) { [int]$spec.StepCount } else { [math]::Max(4, $ClipSeconds + 1) }
        $effClipSec = if ($null -ne $spec.ClipDurationSec -and [double]$spec.ClipDurationSec -gt 0) { [double]$spec.ClipDurationSec } else { [double]$ClipSeconds }
        $want16 = ($null -ne $spec.HighCadenceFrames -and [int]$spec.HighCadenceFrames -ge 16)
        $resultObj = $null
        if (-not $UseScreenshotBridge) {
            $started = Start-GodotInProcessClip -Port $Port -DurationSec $effClipSec -OutDir $probeDir -ProbeId $pidKey
            if ($started) {
                $samples = New-Object System.Collections.Generic.List[object]
                $stepMs = [int][math]::Max(340, [math]::Round(($effClipSec * 1000.0) / [double]$stepCount))
                $pollSw = [System.Diagnostics.Stopwatch]::StartNew()
                for ($sIdx = 0; $sIdx -lt $stepCount; $sIdx++) {
                    $tSw = [System.Diagnostics.Stopwatch]::StartNew()
                    if ($spec.Index -le 9) { Invoke-VideoQaProbeStepCore -Port $Port -ProbeId $pidKey -Spec $spec -StepIndex $sIdx -TotalSteps $stepCount -LiveX $liveX -LiveZ $liveZ -ProbeState $probeState }
                    elseif ($spec.Index -le 18) { Invoke-VideoQaProbeStepExt -Port $Port -ProbeId $pidKey -Spec $spec -StepIndex $sIdx -TotalSteps $stepCount -LiveX $liveX -LiveZ $liveZ -ProbeState $probeState }
                    else { [void](Invoke-VideoQaProbeStepExtra -Port $Port -ProbeId $pidKey -Spec $spec -StepIndex $sIdx -TotalSteps $stepCount -LiveX $liveX -LiveZ $liveZ -ProbeState $probeState) }
                    $isCut = (($pidKey -eq 'house_enter_cutaway_interiors' -and ($sIdx -eq 0 -or $sIdx -eq 2)) -or ($pidKey -eq 'house_walkthrough_and_doors' -and $sIdx -eq 1))
                    $isPeace = [bool]$spec.Day1 -or ($pidKey -eq 'outbreak_stage1_vs_stage3_horde' -and $sIdx -eq 0)
                    if ($sIdx -eq 0 -or $sIdx -eq ($stepCount - 1) -or $isCut -or $pollSw.ElapsedMilliseconds -ge 900) {
                        $smp = Get-BridgeTelemetrySample -Port $Port -IsCutawayTransition:$isCut -ExpectPeaceful:$isPeace
                        $samples.Add($smp); $pollSw.Restart()
                        if ($null -ne $smp.PlayerX -and $null -ne $smp.PlayerZ) { $liveX = [double]$smp.PlayerX; $liveZ = [double]$smp.PlayerZ }
                    }
                    $tSw.Stop()
                    $rem = $stepMs - [int]$tSw.ElapsedMilliseconds
                    if ($rem -gt 15) { Start-Sleep -Milliseconds $rem }
                }
                $recDone = Wait-GodotInProcessClipDone -Port $Port -TimeoutSec 25
                $sampleArr = $samples.ToArray()
                $eval = Test-VideoQaTelemetryAnomalies -ProbeId $pidKey -Samples $sampleArr `
                    -ExpectDay1Peaceful:([bool]$spec.Day1) -ExpectMovement:([bool]$spec.Move) -ExpectCutaway:([bool]$spec.Cutaway)
                $clipFile = if ($null -ne $recDone.Status -and -not [string]::IsNullOrWhiteSpace([string]$recDone.Status.clipPath)) { [string]$recDone.Status.clipPath } else { Join-Path $probeDir 'clip.mp4' }
                $sheetFile = if ($null -ne $recDone.Status -and -not [string]::IsNullOrWhiteSpace([string]$recDone.Status.contactSheetPath)) { [string]$recDone.Status.contactSheetPath } else { Join-Path $probeDir 'contact_sheet.png' }
                $media = New-ContactSheetFromVideoClip -ClipPath $clipFile -OutDir $probeDir -FfmpegPath $ff.Path `
                    -Fps $CaptureFps -ProbeLabel $spec.Folder -FrameTelemetry $sampleArr -AnomalyCodes $eval.AnomalyCodes
                if (-not $media.Ok -and (Test-Path -LiteralPath $sheetFile)) {
                    $stamped = Join-Path $probeDir 'contact_sheet.png'
                    New-TimestampedContactOverlay -RawGridPath $sheetFile -OutPath $stamped -ProbeLabel $spec.Folder -AnomalyCodes $eval.AnomalyCodes
                    $cLen = if (Test-Path -LiteralPath $clipFile) { (Get-Item -LiteralPath $clipFile).Length } else { 0 }
                    $media = [PSCustomObject]@{ Ok = $true; ClipPath = $clipFile; ClipBytes = $cLen; ContactSheetPath = $stamped; ContactSheetBytes = (Get-Item -LiteralPath $stamped).Length; FrameCount = 9 }
                }
                $sheet16 = $null
                if ($want16 -and (Test-Path -LiteralPath $clipFile)) {
                    $sheet16 = New-ContactSheet16FromVideoClip -ClipPath $clipFile -OutDir $probeDir -FfmpegPath $ff.Path `
                        -ExtractFps 10.0 -ProbeLabel $spec.Folder -FrameTelemetry $sampleArr -AnomalyCodes $eval.AnomalyCodes
                }
                if ($media.Ok) { $resultObj = [PSCustomObject]@{ Eval = $eval; Media = $media; Sheet16 = $sheet16; Samples = $sampleArr; Mode = 'inprocess_recorder' } }
            }
        }

        if ($null -eq $resultObj) {
            $resultObj = Invoke-LiveProbeCaptureFallback -Port $Port -ProbeId $pidKey -Spec $spec -ProbeDir $probeDir `
                -FfmpegPath $ff.Path -PreferredEncoder $ff.PreferredEncoder -CaptureFps $CaptureFps -LiveX $liveX -LiveZ $liveZ -ProbeState $probeState
        }

        Invoke-VideoQaProbeCleanup -Port $Port -ProbeId $pidKey -Spec $spec
        Invoke-VideoQaProbeCleanupExtra -Port $Port -ProbeId $pidKey -Spec $spec
        $telemetryPath = Join-Path $probeDir 'telemetry.json'
        ([ordered]@{ probeId = $pidKey; folder = $spec.Folder; captureMode = $resultObj.Mode; metrics = $resultObj.Eval.Metrics; anomalies = $resultObj.Eval.Anomalies; samples = $resultObj.Samples } | ConvertTo-Json -Depth 6) | Set-Content -LiteralPath $telemetryPath -Encoding UTF8

        $s16Path = if ($null -ne $resultObj.Sheet16 -and [bool]$resultObj.Sheet16.Ok) { [string]$resultObj.Sheet16.Path } else { '' }
        $s16Bytes = if ($null -ne $resultObj.Sheet16 -and [bool]$resultObj.Sheet16.Ok) { [int]$resultObj.Sheet16.Bytes } else { 0 }
        $probeReports.Add([PSCustomObject][ordered]@{
            index = $spec.Index; probeId = $pidKey; folder = $spec.Folder; group = $spec.Group
            captureMode = $resultObj.Mode; passed = $resultObj.Eval.Passed
            contactSheetPath = $resultObj.Media.ContactSheetPath; contactSheet16Path = $s16Path; clipPath = $resultObj.Media.ClipPath
            telemetryPath = $telemetryPath; clipBytes = $resultObj.Media.ClipBytes
            contactBytes = $resultObj.Media.ContactSheetBytes; contact16Bytes = $s16Bytes; frameCount = $resultObj.Media.FrameCount
            anomalyCount = $resultObj.Eval.AnomalyCount; anomalyCodes = $resultObj.Eval.AnomalyCodes
            anomalies = $resultObj.Eval.Anomalies; metrics = $resultObj.Eval.Metrics
        })
    }

    $reportArr = $probeReports.ToArray()
    $totalAnom = 0; $inProcCount = 0
    foreach ($pr in $reportArr) { $totalAnom += [int]$pr.anomalyCount; if ($pr.captureMode -eq 'inprocess_recorder') { $inProcCount++ } }
    $effMode = if ($inProcCount -eq $reportArr.Length -and $inProcCount -gt 0) { 'inprocess_recorder' } elseif ($inProcCount -gt 0) { 'mixed_inprocess_and_fallback' } else { 'bridge_screenshot_fallback' }
    $defectsTemplatePath = Join-Path $runDir 'defects-template.json'
    $defectsTemplate = [ordered]@{
        utc = (Get-Date).ToUniversalTime().ToString('o'); runDir = $runDir; captureMode = $effMode; landmarksUsed = $landmarksUsed
        probes = @($reportArr | ForEach-Object { [ordered]@{ index = $_.index; probeId = $_.probeId; folder = $_.folder; contactSheetPath = $_.contactSheetPath; clipPath = $_.clipPath; telemetryAnomalies = $_.anomalyCodes; status = 'pending_review'; visualDefects = @() } })
    }
    Set-Content -LiteralPath $defectsTemplatePath -Value ($defectsTemplate | ConvertTo-Json -Depth 6) -Encoding UTF8

    $bvClearM = if ($landmarksUsed -and $null -ne $landmarks.boulevard -and $null -ne $landmarks.boulevard.clearM) { [double]$landmarks.boulevard.clearM } else { -1.0 }
    $summary = [ordered]@{
        ok = $true; suite = $Suite; captureMode = $effMode; landmarksUsed = $landmarksUsed; boulevardClearM = $bvClearM
        utc = (Get-Date).ToUniversalTime().ToString('o'); port = $Port; runDir = $runDir
        defectsTemplatePath = $defectsTemplatePath; ffmpegPath = $ff.Path; encoderUsed = $ff.PreferredEncoder
        probesRun = $reportArr.Length; totalAnomalies = $totalAnom
        contactSheets = @($reportArr | ForEach-Object { $_.contactSheetPath })
        recommendedClipsToInspect = @($reportArr | Where-Object { $_.anomalyCount -gt 0 } | ForEach-Object { $_.clipPath })
        probes = $reportArr
    }
    $json = $summary | ConvertTo-Json -Depth 8
    Set-Content -LiteralPath (Join-Path $runDir 'sweep-summary.json') -Value $json -Encoding UTF8
    Set-Content -LiteralPath (Join-Path $OutRoot 'latest-sweep-summary.json') -Value $json -Encoding UTF8
    return $summary
}

$output = if ($SelfTest) { Invoke-VideoQaSelfTest -KeepArtifacts:$KeepSelfTestArtifacts } else { Invoke-LiveVideoQaSweep }
$output | ConvertTo-Json -Depth 8
