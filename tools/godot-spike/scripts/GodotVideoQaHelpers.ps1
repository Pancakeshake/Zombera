<#
.SYNOPSIS
  Shared helpers for autonomous Video QA sweeps (V2/VQ-4/AF-2):
  in-process GodotVideoClipRecorder HTTP driver (/qa/record_clip, /qa/record_status),
  UI/camera helpers (/qa/ui-screen, /qa/camera-mode), ffmpeg auto-discovery,
  1920x1080 3x3 timestamped contact-sheet builder, and 6-flag telemetry anomaly detector.
  Strictly PowerShell 5.1 compatible (< 450L).
#>

$script:ZomberaEncoderCache = @{}

function Invoke-ZomberaFfmpeg {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$FfmpegPath, [Parameter(Mandatory = $true)][string[]]$Arguments)
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $output = (& $FfmpegPath @Arguments 2>&1 | Out-String)
        return [PSCustomObject]@{ ExitCode = [int]$LASTEXITCODE; Output = $output.Trim() }
    } finally { $ErrorActionPreference = $prev }
}

function Get-ZomberaFfmpegEncoders {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$FfmpegPath)
    if ($script:ZomberaEncoderCache.ContainsKey($FfmpegPath)) { return $script:ZomberaEncoderCache[$FfmpegPath] }
    $run = Invoke-ZomberaFfmpeg -FfmpegPath $FfmpegPath -Arguments @('-hide_banner', '-encoders')
    $avail = New-Object System.Collections.Generic.List[string]
    foreach ($enc in @('libx264', 'h264_mf', 'h264_nvenc', 'h264_amf', 'h264_qsv', 'mpeg4')) {
        if ($run.Output -match ("(?m)^\s*V\S*\s+" + [regex]::Escape($enc) + "\b")) { $avail.Add($enc) }
    }
    $pref = if ($avail.Count -gt 0) { $avail[0] } else { 'mpeg4' }
    $res = [PSCustomObject]@{ Preferred = $pref; Available = $avail.ToArray() }
    $script:ZomberaEncoderCache[$FfmpegPath] = $res
    return $res
}

function Find-ZomberaFfmpeg {
    [CmdletBinding()]
    param()
    $candidates = New-Object System.Collections.Generic.List[object]
    $cmd = Get-Command ffmpeg -ErrorAction SilentlyContinue
    if ($null -ne $cmd -and -not [string]::IsNullOrWhiteSpace($cmd.Source) -and (Test-Path -LiteralPath $cmd.Source)) {
        $candidates.Add([PSCustomObject]@{ Path = $cmd.Source; Source = 'PATH'; SortVer = [version]'999.0.0.0'; DirName = '' })
    }
    $capCutRoot = Join-Path $env:LOCALAPPDATA 'CapCut'
    if (Test-Path -LiteralPath $capCutRoot) {
        $capCutBins = Get-ChildItem -LiteralPath $capCutRoot -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $exe = Join-Path $_.FullName 'ffmpeg.exe'
            if (Test-Path -LiteralPath $exe) {
                $ver = [version]'0.0.0.0'; [void][version]::TryParse($_.Name, [ref]$ver)
                [PSCustomObject]@{ Path = $exe; Source = "CapCut/$($_.Name)"; SortVer = $ver; DirName = $_.Name }
            }
        } | Sort-Object -Property SortVer, DirName -Descending
        foreach ($item in $capCutBins) { $candidates.Add($item) }
    }
    foreach ($sp in @('C:\ffmpeg\bin\ffmpeg.exe', 'C:\Program Files\ffmpeg\bin\ffmpeg.exe', (Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Links\ffmpeg.exe'))) {
        if (-not [string]::IsNullOrWhiteSpace($sp) -and (Test-Path -LiteralPath $sp)) {
            $candidates.Add([PSCustomObject]@{ Path = $sp; Source = 'Static'; SortVer = [version]'0.0.0.0'; DirName = '' })
        }
    }
    if ($candidates.Count -eq 0) { return [PSCustomObject]@{ Found = $false; Path = ''; Source = ''; PreferredEncoder = ''; Encoders = @() } }
    $chosen = $candidates[0]; $encInfo = Get-ZomberaFfmpegEncoders -FfmpegPath $chosen.Path
    return [PSCustomObject]@{ Found = $true; Path = $chosen.Path; Source = $chosen.Source; PreferredEncoder = $encInfo.Preferred; Encoders = $encInfo.Available }
}

function Get-FfmpegVideoEncoderArgs {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$Encoder)
    switch ($Encoder) {
        'libx264'    { return @('-c:v', 'libx264', '-crf', '24', '-preset', 'ultrafast', '-pix_fmt', 'yuv420p') }
        'h264_mf'    { return @('-c:v', 'h264_mf', '-b:v', '2200k', '-pix_fmt', 'yuv420p') }
        'h264_nvenc' { return @('-c:v', 'h264_nvenc', '-cq', '24', '-preset', 'p1', '-pix_fmt', 'yuv420p') }
        'h264_amf'   { return @('-c:v', 'h264_amf', '-b:v', '2200k', '-pix_fmt', 'yuv420p') }
        'h264_qsv'   { return @('-c:v', 'h264_qsv', '-b:v', '2200k', '-pix_fmt', 'yuv420p') }
        default      { return @('-c:v', 'mpeg4', '-q:v', '5', '-pix_fmt', 'yuv420p') }
    }
}

function Invoke-GodotBridgeJson {
    [CmdletBinding()]
    param(
        [int]$Port = 8794, [Parameter(Mandatory = $true)][string]$Route,
        [ValidateSet('Get', 'Post')][string]$Method = 'Get', $Body = $null,
        [int]$TimeoutSec = 6, [int]$Retries = 3, [switch]$ThrowOnError
    )
    $normRoute = if ($Route.StartsWith('/')) { $Route } else { '/' + $Route }
    $uri = "http://127.0.0.1:$Port$normRoute"
    $jsonBody = if ($Method -ne 'Post') { $null } elseif ($null -eq $Body) { '{}' } elseif ($Body -is [string]) { $Body } else { $Body | ConvertTo-Json -Depth 8 -Compress }
    $lastErr = $null
    for ($attempt = 1; $attempt -le $Retries; $attempt++) {
        try {
            if ($Method -eq 'Post') { return Invoke-RestMethod -Uri $uri -Method Post -ContentType 'application/json' -Body $jsonBody -TimeoutSec $TimeoutSec }
            return Invoke-RestMethod -Uri $uri -Method Get -TimeoutSec $TimeoutSec
        } catch {
            $lastErr = $_
            if ($attempt -lt $Retries) { Start-Sleep -Milliseconds (120 * $attempt) }
        }
    }
    if ($ThrowOnError) { throw "HTTP $Method $uri failed after $Retries attempts: $($lastErr.Exception.Message)" }
    return $null
}

function Invoke-GodotQaUiScreen {
    [CmdletBinding()]
    param([int]$Port = 8794, [Parameter(Mandatory = $true)][string]$Screen)
    $res = Invoke-GodotBridgeJson -Port $Port -Route '/qa/ui-screen' -Method Post -Body @{ screen = $Screen } -TimeoutSec 3 -Retries 1
    if ($null -ne $res -and [bool]$res.ok) { return $res }
    return Invoke-GodotBridgeJson -Port $Port -Route '/ui-screen' -Method Post -Body @{ screen = $Screen } -TimeoutSec 3 -Retries 1
}

function Invoke-GodotQaCameraMode {
    [CmdletBinding()]
    param([int]$Port = 8794, [ValidateSet('3rd', '1st', 'rts')][string]$Mode)
    return Invoke-GodotBridgeJson -Port $Port -Route '/qa/camera-mode' -Method Post -Body @{ mode = $Mode } -TimeoutSec 3 -Retries 1
}

function Invoke-GodotQaVault {
    [CmdletBinding()]
    param([int]$Port = 8794, [Nullable[double]]$FaceX = $null, [Nullable[double]]$FaceZ = $null)
    $body = @{}
    if ($null -ne $FaceX -and $null -ne $FaceZ) {
        $body['faceX'] = [math]::Round([double]$FaceX, 2)
        $body['faceZ'] = [math]::Round([double]$FaceZ, 2)
    }
    return Invoke-GodotBridgeJson -Port $Port -Route '/qa/vault' -Method Post -Body $body -TimeoutSec 3 -Retries 1
}

function Invoke-GodotQaDriveChase {
    [CmdletBinding()]
    param([int]$Port = 8794, [double]$Dist = 8.2, [double]$Pitch = 16.0, [double]$PivotY = 1.65, [double]$FallbackYawDeg = [double]::NaN)
    $body = @{ dist = [math]::Round($Dist, 2); pitch = [math]::Round($Pitch, 1); pivotY = [math]::Round($PivotY, 2) }
    if (-not [double]::IsNaN($FallbackYawDeg)) { $body['fallbackYawDeg'] = [math]::Round($FallbackYawDeg, 1) }
    return Invoke-GodotBridgeJson -Port $Port -Route '/qa/drive-chase' -Method Post -Body $body -TimeoutSec 3 -Retries 1
}

function Invoke-GodotQaResetOutbreak {
    [CmdletBinding()]
    param([int]$Port = 8794, [double]$Hour = 11.5, [string]$Weather = 'clear', [int]$WaitMs = 250)
    $res = Invoke-GodotBridgeJson -Port $Port -Route '/qa/reset-outbreak' -Method Post -Body @{ hour = $Hour; weather = $Weather; stage = 1; horde = 0 } -TimeoutSec 3 -Retries 1
    if ($null -eq $res -or -not [bool]$res.ok) {
        [void](Invoke-GodotBridgeJson -Port $Port -Route '/atmosphere' -Method Post -Body @{ hour = $Hour; weather = $Weather; horde = 0; outbreak = 0.0; hud = $true } -Retries 1)
    }
    if ($WaitMs -gt 0) { Start-Sleep -Milliseconds $WaitMs }
    return $res
}

function Invoke-GodotCreatorFocus {
    [CmdletBinding()]
    param([int]$Port = 8794, [ValidateSet('full', 'face')][string]$Focus = 'full', [double]$YawDeg = [double]::NaN)
    $body = @{ focus = $Focus }
    if (-not [double]::IsNaN($YawDeg)) { $body['yawDeg'] = [math]::Round($YawDeg, 1) }
    return Invoke-GodotBridgeJson -Port $Port -Route '/qa/creator-focus' -Method Post -Body $body -TimeoutSec 3 -Retries 1
}

function Invoke-GodotQaTrafficRehome {
    [CmdletBinding()]
    param([int]$Port = 8794, [double]$X, [double]$Z)
    return Invoke-GodotBridgeJson -Port $Port -Route '/qa/traffic-rehome' -Method Post -Body @{ x = [math]::Round($X, 2); z = [math]::Round($Z, 2) } -TimeoutSec 3 -Retries 1
}

function Invoke-GodotQaTrafficClear {
    [CmdletBinding()]
    param([int]$Port = 8794, [double]$X, [double]$Z, [double]$RadiusM = 60.0, [double]$SuppressSec = 7.0)
    return Invoke-GodotBridgeJson -Port $Port -Route '/qa/traffic-clear' -Method Post -Body @{
        x = [math]::Round($X, 2); z = [math]::Round($Z, 2); radiusM = [math]::Round($RadiusM, 1); suppressSec = [math]::Round($SuppressSec, 1)
    } -TimeoutSec 3 -Retries 1
}

function Get-GodotLivePlayerPos {
    [CmdletBinding()]
    param([int]$Port = 8794, [double]$FallbackX = 0.0, [double]$FallbackZ = 0.0)
    $wv = Invoke-GodotBridgeJson -Port $Port -Route '/playtest/world-visuals' -Method Get -TimeoutSec 3 -Retries 1
    if ($null -ne $wv -and $null -ne $wv.playerX -and $null -ne $wv.playerZ -and ([math]::Abs([double]$wv.playerX) -gt 0.01 -or [math]::Abs([double]$wv.playerZ) -gt 0.01)) {
        return [PSCustomObject]@{ Ok = $true; X = [double]$wv.playerX; Z = [double]$wv.playerZ }
    }
    return [PSCustomObject]@{ Ok = $false; X = $FallbackX; Z = $FallbackZ }
}

function Start-GodotInProcessClip {
    [CmdletBinding()]
    param(
        [int]$Port = 8794, [double]$DurationSec = 3.0,
        [Parameter(Mandatory = $true)][string]$OutDir, [Parameter(Mandatory = $true)][string]$ProbeId
    )
    $res = Invoke-GodotBridgeJson -Port $Port -Route '/qa/record_clip' -Method Post -Body @{
        durationSec = [math]::Round($DurationSec, 2); outDir = $OutDir; probeId = $ProbeId
    } -TimeoutSec 4 -Retries 1
    return ($null -ne $res -and [bool]$res.ok -and [bool]$res.started)
}

function Wait-GodotInProcessClipDone {
    [CmdletBinding()]
    param([int]$Port = 8794, [int]$TimeoutSec = 25)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    $last = $null
    while ((Get-Date) -lt $deadline) {
        $st = Invoke-GodotBridgeJson -Port $Port -Route '/qa/record_status' -Method Get -TimeoutSec 3 -Retries 1
        if ($null -ne $st -and [bool]$st.ok) {
            $last = $st
            if ([bool]$st.done -or ((-not [bool]$st.recording) -and (-not [bool]$st.encoding))) {
                return [PSCustomObject]@{ Ok = [bool]$st.done; Status = $st; TimedOut = $false }
            }
        }
        Start-Sleep -Milliseconds 250
    }
    return [PSCustomObject]@{ Ok = $false; Status = $last; TimedOut = $true }
}

function Save-GodotBridgeFrame {
    [CmdletBinding()]
    param([int]$Port = 8794, [Parameter(Mandatory = $true)][string]$OutPath, [int]$Retries = 2)
    $uri = "http://127.0.0.1:$Port/screenshot"
    $parent = Split-Path -Parent $OutPath
    if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    for ($attempt = 1; $attempt -le $Retries; $attempt++) {
        $wc = New-Object System.Net.WebClient
        try {
            $bytes = $wc.DownloadData($uri)
            if ($null -ne $bytes -and $bytes.Length -gt 64) {
                [System.IO.File]::WriteAllBytes($OutPath, $bytes); $sw.Stop()
                return [PSCustomObject]@{ Ok = $true; Path = $OutPath; Bytes = $bytes.Length; ElapsedMs = [int]$sw.ElapsedMilliseconds }
            }
        } catch { if ($attempt -lt $Retries) { Start-Sleep -Milliseconds 100 } }
        finally { $wc.Dispose() }
    }
    $sw.Stop()
    return [PSCustomObject]@{ Ok = $false; Path = $OutPath; Bytes = 0; ElapsedMs = [int]$sw.ElapsedMilliseconds }
}

function New-TimestampedContactOverlay {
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

        $gridPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(190, 22, 26, 32), 2)
        $cellW = [int]($w / 3); $cellH = [int]($h / 3)
        $g.DrawLine($gridPen, $cellW, 0, $cellW, $h); $g.DrawLine($gridPen, $cellW * 2, 0, $cellW * 2, $h)
        $g.DrawLine($gridPen, 0, $cellH, $w, $cellH); $g.DrawLine($gridPen, 0, $cellH * 2, $w, $cellH * 2)

        $badgeBg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(205, 12, 15, 20))
        $txtBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 238, 242, 248))
        $font = New-Object System.Drawing.Font('Consolas', 13, [System.Drawing.FontStyle]::Bold)
        $hdrFont = New-Object System.Drawing.Font('Consolas', 14, [System.Drawing.FontStyle]::Bold)

        for ($idx = 0; $idx -lt 9; $idx++) {
            $col = $idx % 3; $row = [int][math]::Floor($idx / 3)
            $label = if ($idx -lt $CellLabels.Count -and -not [string]::IsNullOrWhiteSpace($CellLabels[$idx])) { $CellLabels[$idx] } else { "#$($idx + 1)" }
            $tx = $col * $cellW + 8; $ty = $row * $cellH + $cellH - 34
            $sz = $g.MeasureString($label, $font)
            $g.FillRectangle($badgeBg, $tx - 4, $ty - 2, [int]$sz.Width + 10, 26)
            $g.DrawString($label, $font, $txtBrush, $tx, $ty)
        }

        $hasAnom = $AnomalyCodes.Count -gt 0
        $bannerCol = if ($hasAnom) { [System.Drawing.Color]::FromArgb(215, 165, 26, 26) } else { [System.Drawing.Color]::FromArgb(205, 18, 86, 48) }
        $bannerBrush = New-Object System.Drawing.SolidBrush($bannerCol)
        $anomText = if ($hasAnom) { "FLAGS: $($AnomalyCodes -join ', ')" } else { 'FLAGS: NONE (CLEAN)' }
        $hdrText = "ZOMBERA VIDEO QA | $ProbeLabel | $anomText"
        $hSz = $g.MeasureString($hdrText, $hdrFont)
        $g.FillRectangle($bannerBrush, 8, 8, [math]::Min($w - 16, [int]$hSz.Width + 18), 30)
        $g.DrawString($hdrText, $hdrFont, $txtBrush, 16, 12)
        $bmp.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $gridPen.Dispose(); $badgeBg.Dispose(); $txtBrush.Dispose(); $bannerBrush.Dispose(); $font.Dispose(); $hdrFont.Dispose()
    } finally {
        if ($null -ne $g) { $g.Dispose() }; if ($null -ne $bmp) { $bmp.Dispose() }
        if ($null -ne $src) { $src.Dispose() }; $ms.Dispose()
    }
}

function Build-ContactSheetFromFrames {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][System.IO.FileInfo[]]$Frames, [Parameter(Mandatory = $true)][string]$OutDir,
        [Parameter(Mandatory = $true)][string]$FfmpegPath, [int]$Fps = 8, [string]$ProbeLabel = 'probe',
        [object[]]$FrameTelemetry = @(), [string[]]$AnomalyCodes = @(), [int]$ContactWidth = 1920
    )
    $contactPath = Join-Path $OutDir 'contact_sheet.png'
    $kfTemp = Join-Path $OutDir '_kf_tmp'
    if (Test-Path -LiteralPath $kfTemp) { Remove-Item -Recurse -Force -LiteralPath $kfTemp }
    New-Item -ItemType Directory -Force -Path $kfTemp | Out-Null
    $cellLabels = New-Object System.Collections.Generic.List[string]
    try {
        for ($k = 0; $k -lt 9; $k++) {
            $srcIdx = if ($Frames.Count -le 1) { 0 } else { [math]::Max(0, [math]::Min($Frames.Count - 1, [int][math]::Round(($k * ($Frames.Count - 1)) / 8.0))) }
            Copy-Item -LiteralPath $Frames[$srcIdx].FullName -Destination (Join-Path $kfTemp ("kf_{0:D2}.png" -f ($k + 1))) -Force
            $tSec = if ($Fps -gt 0) { [math]::Round($srcIdx / [double]$Fps, 1) } else { 0.0 }
            $fpsTag = ''
            if ($FrameTelemetry.Count -gt 0) {
                $tIdx = [math]::Min($FrameTelemetry.Count - 1, [int][math]::Round(($k * ($FrameTelemetry.Count - 1)) / 8.0))
                if ($null -ne $FrameTelemetry[$tIdx] -and $null -ne $FrameTelemetry[$tIdx].Fps -and [double]$FrameTelemetry[$tIdx].Fps -gt 0) {
                    $fpsTag = " | $([math]::Round([double]$FrameTelemetry[$tIdx].Fps, 0))fps"
                }
            }
            $cellLabels.Add("#$($k + 1) T+$($tSec)s$fpsTag")
        }
        $tileW = [int][math]::Floor($ContactWidth / 3); $tileH = [int][math]::Round($tileW * 9.0 / 16.0)
        $rawGrid = Join-Path $kfTemp 'grid_raw.png'
        $gridVf = "scale=${tileW}:${tileH}:force_original_aspect_ratio=decrease,pad=${tileW}:${tileH}:(ow-iw)/2:(oh-ih)/2:color=0x111418,tile=3x3"
        $gridRun = Invoke-ZomberaFfmpeg -FfmpegPath $FfmpegPath -Arguments @('-y', '-hide_banner', '-loglevel', 'error', '-i', (Join-Path $kfTemp 'kf_%02d.png'), '-vf', $gridVf, '-frames:v', '1', $rawGrid)
        if ($gridRun.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $rawGrid)) { throw "ffmpeg failed to tile 3x3 contact sheet: $($gridRun.Output)" }
        New-TimestampedContactOverlay -RawGridPath $rawGrid -OutPath $contactPath -ProbeLabel $ProbeLabel -CellLabels $cellLabels.ToArray() -AnomalyCodes $AnomalyCodes
    } finally {
        try { if (Test-Path -LiteralPath $kfTemp) { Remove-Item -Recurse -Force -LiteralPath $kfTemp -ErrorAction SilentlyContinue } } catch {}
    }
    $sheetBytes = [System.IO.File]::ReadAllBytes($contactPath)
    Add-Type -AssemblyName System.Drawing
    $msChk = New-Object System.IO.MemoryStream(, $sheetBytes); $imgProbe = [System.Drawing.Image]::FromStream($msChk)
    $sheetW = $imgProbe.Width; $sheetH = $imgProbe.Height
    $imgProbe.Dispose(); $msChk.Dispose()
    return [PSCustomObject]@{ Path = $contactPath; Bytes = $sheetBytes.Length; Width = $sheetW; Height = $sheetH }
}

function New-VideoClipAndContactSheet {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$FrameDir, [Parameter(Mandatory = $true)][string]$OutDir,
        [Parameter(Mandatory = $true)][string]$FfmpegPath, [string]$PreferredEncoder = 'libx264',
        [int]$Fps = 8, [string]$ProbeLabel = 'probe', [object[]]$FrameTelemetry = @(),
        [string[]]$AnomalyCodes = @(), [int]$ClipWidth = 1280, [int]$ContactWidth = 1920
    )
    if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }
    $frames = @(Get-ChildItem -LiteralPath $FrameDir -Filter 'frame_*.png' -File | Sort-Object Name)
    if ($frames.Count -eq 0) { throw "No frame_*.png files found in $FrameDir" }
    $clipPath = Join-Path $OutDir 'clip.mp4'
    $encTryList = @($PreferredEncoder); if ($encTryList -notcontains 'mpeg4') { $encTryList += 'mpeg4' }
    $usedEncoder = ''; $lastErr = ''
    foreach ($enc in $encTryList) {
        $clipArgs = @('-y', '-hide_banner', '-loglevel', 'error', '-framerate', "$Fps", '-i', (Join-Path $FrameDir 'frame_%04d.png'), '-vf', "scale=${ClipWidth}:-2:flags=lanczos") + (Get-FfmpegVideoEncoderArgs -Encoder $enc) + @('-an', '-movflags', '+faststart', $clipPath)
        $run = Invoke-ZomberaFfmpeg -FfmpegPath $FfmpegPath -Arguments $clipArgs
        if ($run.ExitCode -eq 0 -and (Test-Path -LiteralPath $clipPath) -and (Get-Item -LiteralPath $clipPath).Length -gt 0) { $usedEncoder = $enc; break }
        $lastErr = $run.Output
    }
    if ([string]::IsNullOrEmpty($usedEncoder)) { throw "ffmpeg failed to encode clip.mp4: $lastErr" }
    $sheet = Build-ContactSheetFromFrames -Frames $frames -OutDir $OutDir -FfmpegPath $FfmpegPath `
        -Fps $Fps -ProbeLabel $ProbeLabel -FrameTelemetry $FrameTelemetry -AnomalyCodes $AnomalyCodes -ContactWidth $ContactWidth
    $clipLen = (Get-Item -LiteralPath $clipPath).Length
    return [PSCustomObject]@{
        Ok = ($clipLen -gt 0 -and $sheet.Bytes -gt 0); ClipPath = $clipPath; ClipBytes = $clipLen
        ContactSheetPath = $sheet.Path; ContactSheetBytes = $sheet.Bytes
        ContactWidth = $sheet.Width; ContactHeight = $sheet.Height; EncoderUsed = $usedEncoder; FrameCount = $frames.Count; KeyframeCount = 9
    }
}

function New-ContactSheetFromVideoClip {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$ClipPath, [Parameter(Mandatory = $true)][string]$OutDir,
        [Parameter(Mandatory = $true)][string]$FfmpegPath, [int]$Fps = 8, [string]$ProbeLabel = 'probe',
        [object[]]$FrameTelemetry = @(), [string[]]$AnomalyCodes = @(), [int]$ContactWidth = 1920
    )
    if (-not (Test-Path -LiteralPath $ClipPath) -or (Get-Item -LiteralPath $ClipPath).Length -lt 512) { return [PSCustomObject]@{ Ok = $false; FrameCount = 0 } }
    $extDir = Join-Path $OutDir '_vid_frames'
    if (Test-Path -LiteralPath $extDir) { Remove-Item -Recurse -Force -LiteralPath $extDir }
    New-Item -ItemType Directory -Force -Path $extDir | Out-Null
    try {
        $extRun = Invoke-ZomberaFfmpeg -FfmpegPath $FfmpegPath -Arguments @('-y', '-hide_banner', '-loglevel', 'error', '-i', $ClipPath, '-vf', "fps=$Fps", (Join-Path $extDir 'frame_%04d.png'))
        $frames = @(Get-ChildItem -LiteralPath $extDir -Filter 'frame_*.png' -File | Sort-Object Name)
        if ($extRun.ExitCode -ne 0 -or $frames.Count -eq 0) { return [PSCustomObject]@{ Ok = $false; FrameCount = 0 } }
        $sheet = Build-ContactSheetFromFrames -Frames $frames -OutDir $OutDir -FfmpegPath $FfmpegPath `
            -Fps $Fps -ProbeLabel $ProbeLabel -FrameTelemetry $FrameTelemetry -AnomalyCodes $AnomalyCodes -ContactWidth $ContactWidth
        $clipLen = (Get-Item -LiteralPath $ClipPath).Length
        return [PSCustomObject]@{
            Ok = ($clipLen -gt 0 -and $sheet.Bytes -gt 0); ClipPath = $ClipPath; ClipBytes = $clipLen
            ContactSheetPath = $sheet.Path; ContactSheetBytes = $sheet.Bytes
            ContactWidth = $sheet.Width; ContactHeight = $sheet.Height; FrameCount = $frames.Count; KeyframeCount = 9
        }
    } finally {
        try { if (Test-Path -LiteralPath $extDir) { Remove-Item -Recurse -Force -LiteralPath $extDir -ErrorAction SilentlyContinue } } catch {}
    }
}

function Test-VideoQaTelemetryAnomalies {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$ProbeId, [object[]]$Samples = @(),
        [switch]$ExpectDay1Peaceful, [switch]$ExpectMovement, [switch]$ExpectCutaway, [double]$CutawayTransitionMs = 0.0
    )
    $anomalies = New-Object System.Collections.Generic.List[object]
    $fpsSum = 0.0; $fpsCount = 0; $minFps = [double]::PositiveInfinity
    $maxFrameMs = 0.0; $maxZombies = 0; $maxPeacefulZombies = 0; $maxGroundSink = 0.0; $maxCutawayMs = $CutawayTransitionMs; $day1Seen = $false
    $posPts = New-Object System.Collections.Generic.List[object]

    foreach ($s in $Samples) {
        if ($null -eq $s) { continue }
        if ($null -ne $s.Fps -and [double]$s.Fps -gt 0) { $fv = [double]$s.Fps; $fpsSum += $fv; $fpsCount++; if ($fv -lt $minFps) { $minFps = $fv } }
        if ($null -ne $s.FrameMs -and [double]$s.FrameMs -gt $maxFrameMs) { $maxFrameMs = [double]$s.FrameMs }
        if ($null -ne $s.Zombies -and [int]$s.Zombies -gt $maxZombies) { $maxZombies = [int]$s.Zombies }
        $isPeace = ($null -eq $s.ExpectPeaceful) -or [bool]$s.ExpectPeaceful
        if ($isPeace -and $null -ne $s.Zombies -and [int]$s.Zombies -gt $maxPeacefulZombies) { $maxPeacefulZombies = [int]$s.Zombies }
        $phaseStr = if ($null -ne $s.OutbreakPhase) { [string]$s.OutbreakPhase } else { '' }
        $dayVal = if ($null -ne $s.Day) { [int]$s.Day } else { 0 }
        if ($isPeace -and ($dayVal -eq 1 -or $phaseStr -match 'INCIPIENT|STAGE\s*I\b')) { $day1Seen = $true }
        if ($null -ne $s.PlayerY -and $null -ne $s.TerrainY) { $sink = [double]$s.TerrainY - [double]$s.PlayerY; if ($sink -gt $maxGroundSink) { $maxGroundSink = $sink } }
        if ($null -ne $s.IsCutawayTransition -and [bool]$s.IsCutawayTransition -and $null -ne $s.FrameMs -and [double]$s.FrameMs -gt $maxCutawayMs) { $maxCutawayMs = [double]$s.FrameMs }
        if ($null -ne $s.PlayerX -and $null -ne $s.PlayerZ) { $posPts.Add([PSCustomObject]@{ X = [double]$s.PlayerX; Z = [double]$s.PlayerZ }) }
    }

    $avgFps = if ($fpsCount -gt 0) { [math]::Round($fpsSum / $fpsCount, 1) } else { 0.0 }
    $minFpsOut = if ($fpsCount -gt 0) { [math]::Round($minFps, 1) } else { 0.0 }
    $dispM = 0.0
    if ($posPts.Count -ge 2) {
        $p0 = $posPts[0]
        foreach ($pt in $posPts) { $d = [math]::Sqrt([math]::Pow($pt.X - $p0.X, 2) + [math]::Pow($pt.Z - $p0.Z, 2)); if ($d -gt $dispM) { $dispM = $d } }
    }
    $dispM = [math]::Round($dispM, 2)

    if ($fpsCount -gt 0 -and ($avgFps -lt 45.0 -or $minFpsOut -lt 30.0)) { $anomalies.Add([PSCustomObject]@{ code = 'FPS_DROP'; severity = 'HIGH'; value = "avg=$avgFps,min=$minFpsOut"; threshold = 'avg>=45,min>=30'; message = "FPS dropped below budget (avg $avgFps fps, min $minFpsOut fps)" }) }
    if ($maxFrameMs -gt 45.0) { $anomalies.Add([PSCustomObject]@{ code = 'FRAME_HITCH'; severity = 'HIGH'; value = [math]::Round($maxFrameMs, 2); threshold = 45.0; message = "Frame hitch detected ($([math]::Round($maxFrameMs, 2)) ms > 45 ms)" }) }
    if (($ExpectDay1Peaceful -or $day1Seen) -and $maxPeacefulZombies -gt 0) { $anomalies.Add([PSCustomObject]@{ code = 'DAY1_HORDE_LEAK'; severity = 'CRITICAL'; value = $maxPeacefulZombies; threshold = 0; message = "Day 1 peaceful town leaked $maxPeacefulZombies active zombie(s)" }) }
    if ($maxGroundSink -gt 0.35) { $anomalies.Add([PSCustomObject]@{ code = 'GROUND_SINK'; severity = 'HIGH'; value = [math]::Round($maxGroundSink, 3); threshold = 0.35; message = "PlayerPos.Y sank $([math]::Round($maxGroundSink, 3)) m below terrain Y (> 0.35 m)" }) }
    if (($ExpectCutaway -or $CutawayTransitionMs -gt 0) -and $maxCutawayMs -gt 40.0) { $anomalies.Add([PSCustomObject]@{ code = 'CUTAWAY_SLOW'; severity = 'MEDIUM'; value = [math]::Round($maxCutawayMs, 2); threshold = 40.0; message = "Cutaway transition frame delta $([math]::Round($maxCutawayMs, 2)) ms exceeded 40 ms" }) }
    if ($ExpectMovement -and $dispM -lt 0.5) { $anomalies.Add([PSCustomObject]@{ code = 'STATIC_PLAYER'; severity = 'HIGH'; value = $dispM; threshold = 0.5; message = "Movement probe produced only $dispM m displacement (< 0.5 m)" }) }

    $anomArr = $anomalies.ToArray()
    $codes = New-Object System.Collections.Generic.List[string]
    foreach ($a in $anomArr) { $codes.Add([string]$a.code) }
    return [PSCustomObject]@{
        ProbeId = $ProbeId; Passed = ($anomArr.Length -eq 0); AnomalyCount = $anomArr.Length
        AnomalyCodes = $codes.ToArray(); Anomalies = $anomArr
        Metrics = [PSCustomObject]@{
            SampleCount = $Samples.Count; AvgFps = $avgFps; MinFps = $minFpsOut
            MaxFrameMs = [math]::Round($maxFrameMs, 2); MaxZombies = $maxZombies
            MaxGroundSinkM = [math]::Round($maxGroundSink, 3); CutawayTransitionMs = [math]::Round($maxCutawayMs, 2); PlayerDisplacementM = $dispM
        }
    }
}
