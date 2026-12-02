<#
.SYNOPSIS
  Extra Video QA Probes 19 & 20 (W4-A4):
  - Probe 19 (19-house-walkthrough-and-doors, group 'interiors'): Anchored on House #78's REAL hinged
    Front Door (doorX/doorZ/doorOutX/doorOutZ): #1 3.8m outside CLOSED door -> #2 door swings open ->
    #3-#5 walk through doorway deep into furnished living room -> #6-#7 walk through interior doorway ->
    #8-#9 walk cleanly back out onto lawn + restore roof!
  - Probe 20 (20-horde-animation-smoothness, group 'outbreak'): 8 tightly staggered Stage III zombies in 2
    offset ranks via POST /qa/spawn-horde-lane (hud=$false, clear 11:30 daylight, zero aggro/HP bar clutter),
    100% stationary close low side-profile cam (dist 6.6m, pitch 11 deg, pivotY 0.85m, zero yaw/pan/follow drift)
    striding continuously left-to-right across all 16 frames of contact_sheet_16f.png + clean HUD/Stage I reset.
#>

function Merge-VideoQaProbeCatalogExtra {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)]$Catalog, $Plan = $null, $LiveAnchor = $null, $Landmarks = $null)

    $a = Resolve-VideoQaAnchorBundle -Plan $Plan -LiveAnchor $LiveAnchor -Landmarks $Landmarks
    $h = $a.House78; $bv = $a.Boulevard

    $hx = [double]$h.x; $hz = [double]$h.z
    $hyaw = if ($null -ne $h.doorYaw) { [double]$h.doorYaw } elseif ($null -ne $h.yaw) { [double]$h.yaw } else { 34.0 }
    $hRad = $hyaw * [math]::PI / 180.0
    $fx = if ($null -ne $h.doorX) { [double]$h.doorX } elseif ($null -ne $h.targetX) { [double]$h.targetX } else { $hx + [math]::Sin($hRad) * 4.2 }
    $fz = if ($null -ne $h.doorZ) { [double]$h.doorZ } elseif ($null -ne $h.targetZ) { [double]$h.targetZ } else { $hz + [math]::Cos($hRad) * 4.2 }
    $nx = if ($null -ne $h.doorOutX) { [double]$h.doorOutX } else { [math]::Sin($hRad) }
    $nz = if ($null -ne $h.doorOutZ) { [double]$h.doorOutZ } else { [math]::Cos($hRad) }
    $nLen = [math]::Sqrt($nx * $nx + $nz * $nz)
    if ($nLen -lt 0.1) { $nx = [math]::Sin($hRad); $nz = [math]::Cos($hRad) } else { $nx /= $nLen; $nz /= $nLen }
    $rx = -$nz; $rz = $nx

    $houseWalkAnchor = @{
        x = $hx; z = $hz; yaw = $hyaw
        building = if ($null -ne $h.building) { [int]$h.building } else { 78 }
        nx = [math]::Round($nx, 4); nz = [math]::Round($nz, 4); rx = [math]::Round($rx, 4); rz = [math]::Round($rz, 4)
        startX  = [math]::Round($fx + $nx * 3.4, 2); startZ  = [math]::Round($fz + $nz * 3.4, 2)
        porchX  = [math]::Round($fx + $nx * 1.20, 2); porchZ = [math]::Round($fz + $nz * 1.20, 2)
        doorX   = [math]::Round($fx + $nx * 0.40, 2); doorZ  = [math]::Round($fz + $nz * 0.40, 2)
        entryX  = [math]::Round($fx - $nx * 1.65, 2); entryZ = [math]::Round($fz - $nz * 1.65, 2)
        livingX = [math]::Round($hx + $rx * 1.15, 2); livingZ = [math]::Round($hz + $rz * 1.15, 2)
        room2X  = [math]::Round($hx - $rx * 1.15 - $nx * 0.45, 2); room2Z = [math]::Round($hz - $rz * 1.15 - $nz * 0.45, 2)
        exitX   = [math]::Round($fx + $nx * 3.6, 2); exitZ  = [math]::Round($fz + $nz * 3.6, 2)
    }

    $walkCamYaw = ($hyaw + 28.0) % 360.0
    $walkCamX = [math]::Round($houseWalkAnchor.doorX * 0.35 + $hx * 0.65, 2)
    $walkCamZ = [math]::Round($houseWalkAnchor.doorZ * 0.35 + $hz * 0.65, 2)
    $Catalog['house_walkthrough_and_doors'] = @{
        Index = 19; Folder = '19-house-walkthrough-and-doors'; Group = 'interiors'
        Day1 = $true; Move = $true; Cutaway = $true; FollowPlayer = $false; UseThirdPerson = $false
        StepCount = 6; HighCadenceFrames = 9; ClipDurationSec = 3.6
        Anchor = $houseWalkAnchor
        Cam = @{ x = $walkCamX; z = $walkCamZ; yaw = $walkCamYaw; pitch = 38; dist = 14.2 }
        Atm = @{ hour = 13.5; weather = 'clear'; horde = 0; outbreak = 0.0; hud = $true }
    }

    $bvYaw = if ($null -ne $bv.yaw) { [double]$bv.yaw } else { 14.0 }
    $hordeCamYaw = ($bvYaw + 78.0) % 360.0
    $Catalog['horde_animation_smoothness'] = @{
        Index = 20; Folder = '20-horde-animation-smoothness'; Group = 'outbreak'
        Day1 = $false; Move = $false; Cutaway = $false; FollowPlayer = $false; UseThirdPerson = $false
        StepCount = 6; HighCadenceFrames = 16; ClipDurationSec = 2.6; FrameIntervalMs = 160
        Anchor = $bv
        Cam = @{ x = $bv.x; z = $bv.z; yaw = $hordeCamYaw; pitch = 11; dist = 6.6 }
        Atm = @{ hour = 11.5; weather = 'clear'; horde = 12; outbreak = 0.56; hud = $false }
    }
    return $Catalog
}

function Resolve-VideoQaSuiteProbesExtra {
    [CmdletBinding()]
    param([string]$Suite = 'all', [string[]]$ExplicitProbes = @(), [Parameter(Mandatory = $true)]$Catalog)

    $extraAliases = @{
        'house_walkthrough' = 'house_walkthrough_and_doors'; 'house_doors' = 'house_walkthrough_and_doors'
        'horde_smoothness'  = 'horde_animation_smoothness';  'horde_anim'  = 'horde_animation_smoothness'
    }
    if ($null -ne $ExplicitProbes -and $ExplicitProbes.Count -gt 0) {
        $mapped = @($ExplicitProbes | ForEach-Object {
            $k = $_.Trim().ToLowerInvariant()
            if ($extraAliases.ContainsKey($k)) { $extraAliases[$k] } else { $_ }
        })
        return Resolve-VideoQaSuiteProbes -Suite $Suite -ExplicitProbes $mapped -Catalog $Catalog
    }
    $sl = $Suite.ToLowerInvariant()
    if ($sl -eq 'interiors' -or $sl -eq 'outbreak') { return @($Catalog.Keys | Where-Object { $Catalog[$_].Group -eq $sl }) }
    return Resolve-VideoQaSuiteProbes -Suite $Suite -ExplicitProbes $ExplicitProbes -Catalog $Catalog
}

function Invoke-VideoQaProbeSetupExtra {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec, [double]$LiveX, [double]$LiveZ, [hashtable]$ProbeState)

    if ($ProbeId -eq 'house_walkthrough_and_doors') {
        [void](Invoke-GodotQaResetOutbreak -Port $Port -Hour 13.5 -Weather 'clear' -WaitMs 120)
        $a = $Spec.Anchor; $hBld = [int]$a.building
        $faceDoorYaw = ([double]$a.yaw + 180.0) % 360.0
        $camYaw = ([double]$a.yaw + 28.0) % 360.0
        # Center on house+porch (0.35*door + 0.65*house) at Dist=14.2 / Pitch=38 / PivotY=1.50 across Setup & ALL steps 0..5 so the full 2-storey roof
        # fits uncropped in #1-#3 & #9 (ZERO optical zoom shift on #3->#4 or #8->#9!) while preserving <30ms cutaway & full #9 intact roof restore!
        $camX = [double]$a.doorX * 0.35 + [double]$a.x * 0.65; $camZ = [double]$a.doorZ * 0.35 + [double]$a.z * 0.65
        $ProbeState['camX'] = $camX; $ProbeState['camZ'] = $camZ; $ProbeState['camYaw'] = $camYaw
        # Pre-warm House #78 BuildingCutCache + lowered cutaway ArrayMesh + GLB props BEFORE recording so live cutaway hits < 30ms!
        if ($hBld -ge 0) {
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 0 } -Retries 1)
            Start-Sleep -Milliseconds 140
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 99 } -Retries 1)
            Start-Sleep -Milliseconds 140
        }
        # Stage 3.4m outside CLOSED front door (> 2.6m close radius) with ONE rock-steady oblique camera showing full house, porch, door & interior!
        [void](Invoke-GodotStagePlayer -Port $Port -X ([double]$a.startX) -Z ([double]$a.startZ) -YawDeg $faceDoorYaw -CamYawDeg $camYaw -Mode 'rts' -Dist 14.2 -Pitch 38.0 -PivotY 1.50)
        Sync-CloseFollowCamera -Port $Port -X $camX -Z $camZ -Yaw $camYaw -Pitch 38.0 -Dist 14.2 -PivotY 1.50
        Start-Sleep -Milliseconds 160
        return $true
    }

    if ($ProbeId -eq 'horde_animation_smoothness') {
        # Clear boulevard traffic (65m, 8s) + hide HUD/overhead aggro bars (hud=$false, clear 11:30 daylight) + stage player+K9 strictly downstream
        # (41m from cam target: completely offscreen & beyond 18-25m aggro/detect radius, <= 44m so StepTier0Stage3Horde marches all 8 zombies cleanly
        # left-to-right in pure broadside profile across all 16 frames with ZERO clumping, ZERO !/? icons, and steady 35-42 fps / 0 FRAME_HITCH)!
        $bv = $Spec.Anchor; $bx = [double]$bv.x; $bz = [double]$bv.z
        $bvYaw = if ($null -ne $bv.yaw) { [double]$bv.yaw } else { 14.0 }
        $fwdRad = (($bvYaw + 180.0) % 360.0) * [math]::PI / 180.0
        $fx = [math]::Sin($fwdRad); $fz = [math]::Cos($fwdRad)
        $camYaw = ($bvYaw + 78.0) % 360.0
        $fixedCamX = $bx + $fx * 3.0; $fixedCamZ = $bz + $fz * 3.0
        $lureX = $fixedCamX + $fx * 41.0; $lureZ = $fixedCamZ + $fz * 41.0
        $ProbeState['lureX'] = $lureX; $ProbeState['lureZ'] = $lureZ
        [void](Invoke-GodotQaTrafficClear -Port $Port -X $bx -Z $bz -RadiusM 65.0 -SuppressSec 8.0)
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 0; outbreak = 0.56; hud = $false } -Retries 1)
        [void](Invoke-GodotStagePlayer -Port $Port -X $lureX -Z $lureZ -YawDeg $bvYaw -CamYawDeg $camYaw -Mode 'rts' -Dist 6.6 -Pitch 11.0 -PivotY 0.85)
        $laneRes = Invoke-GodotBridgeJson -Port $Port -Route '/qa/spawn-horde-lane' -Method Post -Body @{
            x = [math]::Round($fixedCamX, 2); z = [math]::Round($fixedCamZ, 2)
            fwdX = [math]::Round($fx, 4); fwdZ = [math]::Round($fz, 4)
            lureX = [math]::Round($lureX, 2); lureZ = [math]::Round($lureZ, 2)
            count = 8; hour = 11.5; weather = 'clear'; outbreak = 0.56; hud = $false
        } -TimeoutSec 4 -Retries 1
        if ($null -eq $laneRes -or -not [bool]$laneRes.ok) {
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 8; outbreak = 0.56; hud = $false } -Retries 1)
        }
        Sync-CloseFollowCamera -Port $Port -X $fixedCamX -Z $fixedCamZ -Yaw $camYaw -Pitch 11.0 -Dist 6.6 -PivotY 0.85
        Start-Sleep -Milliseconds 220
        return $true
    }
    return $false
}

function Invoke-VideoQaProbeStepExtra {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec, [int]$StepIndex, [int]$TotalSteps, [double]$LiveX, [double]$LiveZ, [hashtable]$ProbeState)

    if ($ProbeId -eq 'house_walkthrough_and_doors') {
        $a = $Spec.Anchor; $hBld = [int]$a.building
        $camX = if ($ProbeState.ContainsKey('camX')) { [double]$ProbeState['camX'] } else { [double]$a.doorX * 0.35 + [double]$a.x * 0.65 }
        $camZ = if ($ProbeState.ContainsKey('camZ')) { [double]$ProbeState['camZ'] } else { [double]$a.doorZ * 0.35 + [double]$a.z * 0.65 }
        $camYaw = if ($ProbeState.ContainsKey('camYaw')) { [double]$ProbeState['camYaw'] } else { ([double]$a.yaw + 28.0) % 360.0 }
        if ($StepIndex -eq 0) {
            # #1-#2: Intact exterior roof (full house uncropped); walk up lawn onto porch steps toward closed front door!
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = $a.porchX; z = $a.porchZ; order = 'MoveTo'; squadIdx = 0 } -Retries 1)
        } elseif ($StepIndex -eq 1) {
            # #2-#3: Step onto doorstep -> hinged front door swings OPEN with roof intact, then trigger warm cutaway at porch threshold (~T=0.95s)!
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = $a.doorX; z = $a.doorZ; order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            Start-Sleep -Milliseconds 340
            if ($hBld -ge 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 0 } -Retries 1) }
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = $a.livingX; z = $a.livingZ; order = 'MoveTo'; squadIdx = 0 } -Retries 1)
        } elseif ($StepIndex -eq 2) {
            # #4: Continue into furnished living room (100% seamless camera across #1-#9!)
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = $a.livingX; z = $a.livingZ; order = 'MoveTo'; squadIdx = 0 } -Retries 1)
        } elseif ($StepIndex -eq 3) {
            # #5-#6: Deep furnished interior rooms + kitchen + live [E] cupboard/pantry prompts!
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = $a.room2X; z = $a.room2Z; order = 'MoveTo'; squadIdx = 0 } -Retries 1)
        } elseif ($StepIndex -eq 4) {
            # #7: Walk cleanly back through furnished doorway onto front lawn while cutaway remains open!
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = $a.exitX; z = $a.exitZ; order = 'MoveTo'; squadIdx = 0 } -Retries 1)
        } else {
            # #8-#9: Back on front lawn -> restore full intact exterior roof (floor=99 + 1.5s restore-hold) + 350ms settle so #9 is crisp!
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/playtest/action' -Method Post -Body @{ action = 'rts_move_order'; x = $a.exitX; z = $a.exitZ; order = 'MoveTo'; squadIdx = 0 } -Retries 1)
            if ($hBld -ge 0) { [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = $hBld; floor = 99 } -Retries 1) }
            Sync-CloseFollowCamera -Port $Port -X $camX -Z $camZ -Yaw $camYaw -Pitch 38.0 -Dist 14.2 -PivotY 1.50
            Start-Sleep -Milliseconds 350
            return $true
        }
        Sync-CloseFollowCamera -Port $Port -X $camX -Z $camZ -Yaw $camYaw -Pitch 38.0 -Dist 14.2 -PivotY 1.50
        return $true
    }

    if ($ProbeId -eq 'horde_animation_smoothness') {
        # Keep camera 100% STATIONARY (zero yaw/pan/follow drift, zero noise-pulse aggro!) so all 8 zombies stride cleanly left-to-right across #01-#16!
        return $true
    }
    return $false
}

function Invoke-VideoQaProbeCleanupExtra {
    [CmdletBinding()]
    param([int]$Port, [string]$ProbeId, [hashtable]$Spec)

    if ($ProbeId -eq 'house_walkthrough_and_doors') {
        if ($null -ne $Spec.Anchor.building -and [int]$Spec.Anchor.building -ge 0) {
            [void](Invoke-GodotBridgeJson -Port $Port -Route '/qa/cutaway' -Method Post -Body @{ building = [int]$Spec.Anchor.building; floor = 99 } -Retries 1)
        }
        [void](Invoke-GodotQaResetOutbreak -Port $Port -Hour 11.5 -Weather 'clear' -WaitMs 150)
    }
    if ($ProbeId -eq 'horde_animation_smoothness') {
        [void](Invoke-GodotQaResetOutbreak -Port $Port -Hour 11.5 -Weather 'clear' -WaitMs 250)
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = 11.5; weather = 'clear'; horde = 0; outbreak = 0.0; hud = $true } -Retries 1)
    }
}

function New-TimestampedContactOverlay4x4 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$RawGridPath, [Parameter(Mandatory = $true)][string]$OutPath,
        [Parameter(Mandatory = $true)][string]$ProbeLabel, [string[]]$CellLabels = @(), [string[]]$AnomalyCodes = @()
    )
    Add-Type -AssemblyName System.Drawing
    $rawBytes = [System.IO.File]::ReadAllBytes($RawGridPath)
    $ms = New-Object System.IO.MemoryStream(, $rawBytes)
    $src = [System.Drawing.Image]::FromStream($ms)
    $bmp = $null; $g = $null
    try {
        $w = $src.Width; $h = $src.Height
        $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
        $g.DrawImage($src, 0, 0, $w, $h)

        $gridPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(195, 22, 26, 32), 2)
        $cellW = [int]($w / 4); $cellH = [int]($h / 4)
        for ($c = 1; $c -le 3; $c++) { $g.DrawLine($gridPen, $cellW * $c, 0, $cellW * $c, $h); $g.DrawLine($gridPen, 0, $cellH * $c, $w, $cellH * $c) }

        $badgeBg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(205, 12, 15, 20))
        $txtBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 238, 242, 248))
        $font = New-Object System.Drawing.Font('Consolas', 11, [System.Drawing.FontStyle]::Bold)
        $hdrFont = New-Object System.Drawing.Font('Consolas', 13, [System.Drawing.FontStyle]::Bold)

        for ($idx = 0; $idx -lt 16; $idx++) {
            $col = $idx % 4; $row = [int][math]::Floor($idx / 4)
            $label = if ($idx -lt $CellLabels.Count -and -not [string]::IsNullOrWhiteSpace($CellLabels[$idx])) { $CellLabels[$idx] } else { ("#{0:D2}" -f ($idx + 1)) }
            $tx = $col * $cellW + 6; $ty = $row * $cellH + $cellH - 26
            $sz = $g.MeasureString($label, $font)
            $g.FillRectangle($badgeBg, $tx - 3, $ty - 2, [int]$sz.Width + 8, 22)
            $g.DrawString($label, $font, $txtBrush, $tx, $ty)
        }

        $hasAnom = $AnomalyCodes.Count -gt 0
        $bannerCol = if ($hasAnom) { [System.Drawing.Color]::FromArgb(215, 165, 26, 26) } else { [System.Drawing.Color]::FromArgb(205, 18, 86, 48) }
        $bannerBrush = New-Object System.Drawing.SolidBrush($bannerCol)
        $anomText = if ($hasAnom) { "FLAGS: $($AnomalyCodes -join ', ')" } else { 'FLAGS: NONE (CLEAN)' }
        $hdrText = "ZOMBERA VIDEO QA 16F (4x4) | $ProbeLabel | $anomText"
        $hSz = $g.MeasureString($hdrText, $hdrFont)
        $g.FillRectangle($bannerBrush, 8, 6, [math]::Min($w - 16, [int]$hSz.Width + 16), 26)
        $g.DrawString($hdrText, $hdrFont, $txtBrush, 14, 9)
        $bmp.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $gridPen.Dispose(); $badgeBg.Dispose(); $txtBrush.Dispose(); $bannerBrush.Dispose(); $font.Dispose(); $hdrFont.Dispose()
    } finally {
        if ($null -ne $g) { $g.Dispose() }; if ($null -ne $bmp) { $bmp.Dispose() }
        if ($null -ne $src) { $src.Dispose() }; $ms.Dispose()
    }
}

function Build-ContactSheet16FromFrames {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][System.IO.FileInfo[]]$Frames, [Parameter(Mandatory = $true)][string]$OutDir,
        [Parameter(Mandatory = $true)][string]$FfmpegPath, [double]$Fps = 10.0, [string]$ProbeLabel = 'probe',
        [object[]]$FrameTelemetry = @(), [string[]]$AnomalyCodes = @(), [int]$ContactWidth = 1920
    )
    $contactPath = Join-Path $OutDir 'contact_sheet_16f.png'
    $kfTemp = Join-Path $OutDir '_kf16_tmp'
    if (Test-Path -LiteralPath $kfTemp) { Remove-Item -Recurse -Force -LiteralPath $kfTemp }
    New-Item -ItemType Directory -Force -Path $kfTemp | Out-Null
    $cellLabels = New-Object System.Collections.Generic.List[string]
    try {
        for ($k = 0; $k -lt 16; $k++) {
            $srcIdx = if ($Frames.Count -le 1) { 0 } else { [math]::Max(0, [math]::Min($Frames.Count - 1, [int][math]::Round(($k * ($Frames.Count - 1)) / 15.0))) }
            Copy-Item -LiteralPath $Frames[$srcIdx].FullName -Destination (Join-Path $kfTemp ("kf_{0:D2}.png" -f ($k + 1))) -Force
            $tSec = if ($Fps -gt 0) { [math]::Round($srcIdx / $Fps, 2) } else { [math]::Round($k * 0.16, 2) }
            $fpsTag = ''
            if ($FrameTelemetry.Count -gt 0) {
                $tIdx = [math]::Min($FrameTelemetry.Count - 1, [int][math]::Round(($k * ($FrameTelemetry.Count - 1)) / 15.0))
                if ($null -ne $FrameTelemetry[$tIdx] -and $null -ne $FrameTelemetry[$tIdx].Fps -and [double]$FrameTelemetry[$tIdx].Fps -gt 0) {
                    $fpsTag = " | $([math]::Round([double]$FrameTelemetry[$tIdx].Fps, 0))fps"
                }
            }
            $cellLabels.Add(("#{0:D2} T+{1:0.00}s{2}" -f ($k + 1), $tSec, $fpsTag))
        }
        $tileW = [int][math]::Floor($ContactWidth / 4); $tileH = [int][math]::Round($tileW * 9.0 / 16.0)
        $rawGrid = Join-Path $kfTemp 'grid16_raw.png'
        $gridVf = "scale=${tileW}:${tileH}:force_original_aspect_ratio=decrease,pad=${tileW}:${tileH}:(ow-iw)/2:(oh-ih)/2:color=0x111418,tile=4x4"
        $gridRun = Invoke-ZomberaFfmpeg -FfmpegPath $FfmpegPath -Arguments @('-y', '-hide_banner', '-loglevel', 'error', '-i', (Join-Path $kfTemp 'kf_%02d.png'), '-vf', $gridVf, '-frames:v', '1', $rawGrid)
        if ($gridRun.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $rawGrid)) { throw "ffmpeg failed to tile 4x4 16f contact sheet: $($gridRun.Output)" }
        New-TimestampedContactOverlay4x4 -RawGridPath $rawGrid -OutPath $contactPath -ProbeLabel $ProbeLabel -CellLabels $cellLabels.ToArray() -AnomalyCodes $AnomalyCodes
    } finally {
        try { if (Test-Path -LiteralPath $kfTemp) { Remove-Item -Recurse -Force -LiteralPath $kfTemp -ErrorAction SilentlyContinue } } catch {}
    }
    $sheetBytes = [System.IO.File]::ReadAllBytes($contactPath)
    Add-Type -AssemblyName System.Drawing
    $msChk = New-Object System.IO.MemoryStream(, $sheetBytes); $imgProbe = [System.Drawing.Image]::FromStream($msChk)
    $sheetW = $imgProbe.Width; $sheetH = $imgProbe.Height
    $imgProbe.Dispose(); $msChk.Dispose()
    return [PSCustomObject]@{ Ok = ($sheetBytes.Length -gt 0); Path = $contactPath; Bytes = $sheetBytes.Length; Width = $sheetW; Height = $sheetH; KeyframeCount = 16 }
}

function New-ContactSheet16FromVideoClip {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$ClipPath, [Parameter(Mandatory = $true)][string]$OutDir,
        [Parameter(Mandatory = $true)][string]$FfmpegPath, [double]$ExtractFps = 10.0, [string]$ProbeLabel = 'probe',
        [object[]]$FrameTelemetry = @(), [string[]]$AnomalyCodes = @(), [int]$ContactWidth = 1920
    )
    if (-not (Test-Path -LiteralPath $ClipPath) -or (Get-Item -LiteralPath $ClipPath).Length -lt 512) { return [PSCustomObject]@{ Ok = $false; Bytes = 0; Path = '' } }
    $extDir = Join-Path $OutDir '_vid16_frames'
    if (Test-Path -LiteralPath $extDir) { Remove-Item -Recurse -Force -LiteralPath $extDir }
    New-Item -ItemType Directory -Force -Path $extDir | Out-Null
    try {
        $fpsArg = "fps=$([math]::Round($ExtractFps, 2))"
        $extRun = Invoke-ZomberaFfmpeg -FfmpegPath $FfmpegPath -Arguments @('-y', '-hide_banner', '-loglevel', 'error', '-i', $ClipPath, '-vf', $fpsArg, (Join-Path $extDir 'frame_%04d.png'))
        $frames = @(Get-ChildItem -LiteralPath $extDir -Filter 'frame_*.png' -File | Sort-Object Name)
        if ($extRun.ExitCode -ne 0 -or $frames.Count -eq 0) { return [PSCustomObject]@{ Ok = $false; Bytes = 0; Path = '' } }
        return Build-ContactSheet16FromFrames -Frames $frames -OutDir $OutDir -FfmpegPath $FfmpegPath `
            -Fps $ExtractFps -ProbeLabel $ProbeLabel -FrameTelemetry $FrameTelemetry -AnomalyCodes $AnomalyCodes -ContactWidth $ContactWidth
    } finally {
        try { if (Test-Path -LiteralPath $extDir) { Remove-Item -Recurse -Force -LiteralPath $extDir -ErrorAction SilentlyContinue } } catch {}
    }
}
