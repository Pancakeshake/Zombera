<#
.SYNOPSIS
    Rebuilds the Zombera cursor art as hardware-legal, correctly-sized cursors with a measured hotspot.

.DESCRIPTION
    The shipped cursor PNGs are 1024x1024 with the artwork occupying a ~500px region well away
    from the origin. That is both far larger than a cursor should be AND past the Windows
    hardware-cursor cap, so Cursor.SetCursor(..., CursorMode.Auto) fell back to a software
    cursor, which does not reliably honour the hotspot. That is why tuning
    defaultHotspotOffsetX/Y and attackHotspotOffsetX/Y could never bring the pointer sprite onto
    the click point (and so onto MouseClickPulseOverlay's green flash).

    SIZE IS NOT A FREE CHOICE. A cursor texture is a SCREEN-SPACE asset: one texture pixel is one
    screen pixel. Target the size you want on screen -- 32 is the Windows standard and the
    default here. Measured on this machine Screen.dpi reports 144 on a 1920x1080 display (150% OS
    scaling), so a 128px texture renders about four times a normal cursor. Oversizing to "the
    largest legal texture" is the mistake this default exists to prevent.

    For each icon:
      1. find the tip pixel from the alpha channel (threshold 51 == 0.2 * 255, the same
         threshold CursorHotspotResolver uses),
      2. optionally crop a window at that tip (art too detailed to shrink whole),
      3. downscale to FinalSize with an alpha-weighted box filter,
      4. measure the tip in the RESULT and report the hotspot to store.

    The hotspot is measured off the finished image, not assumed, so resampling cannot desync it.

    Originals are backed up to artifacts/cursor-art-original before being overwritten. The .meta
    files are never touched, so the GUIDs referenced by DefaultCursorProfile.asset stay valid.

.NOTES
    Windows PowerShell 5.1 only. Traps this script exists to avoid:
      * [Type]::new(0,0,$w,$h) passes ONE array, not four ints. Use New-Object -ArgumentList.
      * [System.Drawing.Bitmap]::new($path) keeps the file locked for the bitmap's lifetime, so
        reading a path and writing back to it fails with a sharing violation. Load bytes first.
      * Graphics.DrawImage(Image, Rectangle, Rectangle, GraphicsUnit) needs source and destination
        rects to DIFFER in size; identical rects are a 1:1 copy, not a resample.
      * GDI+ DrawImage can silently drop ALL alpha when shrinking RGBA with mostly-transparent
        margins. The sword's 140x140 crop had 16,447 non-zero alpha pixels and came back from a
        32x32 DrawImage with maxAlpha=0. Hence the explicit box filter below.
      * A variable named $Canvas interferes with DrawImage overload resolution.
#>
[CmdletBinding()]
param(
    [int] $FinalSize = 32,
    [int] $AlphaThreshold = 51,
    [string] $ArtDir,
    [string] $BackupDir,
    [switch] $Status,
    [switch] $DebugDump
)

Add-Type -AssemblyName System.Drawing

# $PSScriptRoot is NOT available while parameter defaults are evaluated, so derive here.
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $ArtDir)    { $ArtDir    = Join-Path $repoRoot 'Assets\02_Shared\Art\Cursors' }
if (-not $BackupDir) { $BackupDir = Join-Path $repoRoot 'artifacts\cursor-art-original' }

$iconSpecs = @(
    [pscustomobject]@{
        File   = 'cursor_default.png'; Anchor = 'TopLeft'; Intent = 0
        Label  = 'default / move pointer'
        CropW  = 0; CropH = 0        # whole arrow fits comfortably
    },
    [pscustomobject]@{
        File   = 'cursor_sword.png'; Anchor = 'TopRight'; Intent = 1
        Label  = 'attack pointer (sword)'
        # The sword sprite is 588x494 with a long thin blade; fitting all of it into a 32px cursor
        # puts the blade under a pixel thick and it vanishes. A cursor shows a blade, not a
        # full-length sword, so crop a window at the tip. Keep it ~4-5x the final size: averaging
        # a thin bright band over a big mostly-transparent box drags alpha below threshold.
        CropW  = 140; CropH = 140
    }
)

function Get-AlphaStats {
    param([System.Drawing.Bitmap] $Bitmap, [int] $Threshold)

    $w = $Bitmap.Width; $h = $Bitmap.Height
    $rect = New-Object System.Drawing.Rectangle -ArgumentList 0, 0, $w, $h
    $data = $Bitmap.LockBits($rect,
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $bytes = New-Object byte[] ($data.Stride * $h)
        [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
        $stride = $data.Stride
    }
    finally { $Bitmap.UnlockBits($data) }

    $minX = $w; $maxX = -1; $minY = $h; $maxY = -1; $count = 0
    for ($y = 0; $y -lt $h; $y++) {
        $row = $y * $stride
        for ($x = 0; $x -lt $w; $x++) {
            if ($bytes[$row + $x * 4 + 3] -lt $Threshold) { continue }
            $count++
            if ($x -lt $minX) { $minX = $x }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
    return [pscustomobject]@{ MinX = $minX; MaxX = $maxX; MinY = $minY; MaxY = $maxY; Opaque = $count }
}

function Get-IconTip {
    param([System.Drawing.Bitmap] $Bitmap, [string] $Anchor, [int] $Threshold)

    $w = $Bitmap.Width; $h = $Bitmap.Height
    $rect = New-Object System.Drawing.Rectangle -ArgumentList 0, 0, $w, $h
    $data = $Bitmap.LockBits($rect,
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $bytes = New-Object byte[] ($data.Stride * $h)
        [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
        $stride = $data.Stride
    }
    finally { $Bitmap.UnlockBits($data) }

    $bestScore = [double]::MaxValue; $bx = -1; $by = -1
    for ($y = 0; $y -lt $h; $y++) {
        $row = $y * $stride
        for ($x = 0; $x -lt $w; $x++) {
            if ($bytes[$row + $x * 4 + 3] -lt $Threshold) { continue }
            $score = if ($Anchor -eq 'TopRight') { ($w - 1 - $x) + $y } else { $x + $y }
            if ($score -lt $bestScore) { $bestScore = $score; $bx = $x; $by = $y }
        }
    }
    return @($bx, $by)
}

function Load-BitmapUnlocked {
    param([string] $Path)
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    $ms = New-Object System.IO.MemoryStream(, $bytes)
    $bmp = [System.Drawing.Bitmap]::new($ms)
    return [pscustomobject]@{ Bitmap = $bmp; Stream = $ms }
}

# Alpha-weighted box downscale. Returns the finished ARGB bitmap.
function Resize-RgbaBox {
    param(
        [System.Drawing.Bitmap] $Source,
        [int] $SrcX, [int] $SrcY, [int] $SrcW, [int] $SrcH,
        [int] $DestX, [int] $DestY, [int] $DestW, [int] $DestH,
        [int] $Canvas
    )

    $out = [System.Drawing.Bitmap]::new($Canvas, $Canvas, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

    $rect = New-Object System.Drawing.Rectangle -ArgumentList 0, 0, $Source.Width, $Source.Height
    $lock = $Source.LockBits($rect,
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $stride = $lock.Stride
        $srcBytes = New-Object byte[] ($stride * $Source.Height)
        [System.Runtime.InteropServices.Marshal]::Copy($lock.Scan0, $srcBytes, 0, $srcBytes.Length)
    }
    finally { $Source.UnlockBits($lock) }

    $outRect = New-Object System.Drawing.Rectangle -ArgumentList 0, 0, $Canvas, $Canvas
    $outLock = $out.LockBits($outRect,
        [System.Drawing.Imaging.ImageLockMode]::WriteOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $outStride = $outLock.Stride
        $outBytes = New-Object byte[] ($outStride * $Canvas)

        for ($oy = 0; $oy -lt $DestH; $oy++) {
            $sy0 = $SrcY + [int][Math]::Floor($oy * $SrcH / $DestH)
            $sy1 = $SrcY + [int][Math]::Floor(($oy + 1) * $SrcH / $DestH)
            if ($sy1 -le $sy0) { $sy1 = $sy0 + 1 }

            for ($ox = 0; $ox -lt $DestW; $ox++) {
                $sx0 = $SrcX + [int][Math]::Floor($ox * $SrcW / $DestW)
                $sx1 = $SrcX + [int][Math]::Floor(($ox + 1) * $SrcW / $DestW)
                if ($sx1 -le $sx0) { $sx1 = $sx0 + 1 }

                $sumW = 0.0; $sumR = 0.0; $sumG = 0.0; $sumB = 0.0
                $count = 0
                for ($yy = $sy0; $yy -lt $sy1; $yy++) {
                    $rowOff = $yy * $stride
                    for ($xx = $sx0; $xx -lt $sx1; $xx++) {
                        $i = $rowOff + $xx * 4
                        $af = $srcBytes[$i + 3] / 255.0
                        $sumW += $af
                        $sumR += $srcBytes[$i + 2] * $af
                        $sumG += $srcBytes[$i + 1] * $af
                        $sumB += $srcBytes[$i] * $af
                        $count++
                    }
                }

                $o = ($DestY + $oy) * $outStride + ($DestX + $ox) * 4
                if ($sumW -le 0.0 -or $count -eq 0) {
                    $outBytes[$o] = 0; $outBytes[$o + 1] = 0; $outBytes[$o + 2] = 0; $outBytes[$o + 3] = 0
                }
                else {
                    $outBytes[$o]     = [byte][Math]::Min(255, [Math]::Round($sumB / $sumW))
                    $outBytes[$o + 1] = [byte][Math]::Min(255, [Math]::Round($sumG / $sumW))
                    $outBytes[$o + 2] = [byte][Math]::Min(255, [Math]::Round($sumR / $sumW))
                    $alpha = [Math]::Round(255.0 * $sumW / $count)
                    $outBytes[$o + 3] = [byte][Math]::Max(0, [Math]::Min(255, $alpha))
                }
            }
        }

        [System.Runtime.InteropServices.Marshal]::Copy($outBytes, 0, $outLock.Scan0, $outBytes.Length)
    }
    finally { $out.UnlockBits($outLock) }

    return $out
}

if (-not (Test-Path $BackupDir)) { New-Item -ItemType Directory -Force -Path $BackupDir | Out-Null }

$results = @()

foreach ($icon in $iconSpecs) {

    $path = Join-Path $ArtDir $icon.File
    if (-not (Test-Path $path)) { Write-Warning "missing: $path"; continue }

    if ($Status) {
        $loaded = Load-BitmapUnlocked $path
        try {
            $b = Get-AlphaStats $loaded.Bitmap $AlphaThreshold
            $t = Get-IconTip $loaded.Bitmap $icon.Anchor $AlphaThreshold
            Write-Output ("{0}: {1}x{2}  art=({3}..{4}, {5}..{6}) opaque={7}  tip=({8},{9})  [PNG coords: y from TOP]" -f `
                $icon.File, $loaded.Bitmap.Width, $loaded.Bitmap.Height,
                $b.MinX, $b.MaxX, $b.MinY, $b.MaxY, $b.Opaque, $t[0], $t[1])
        }
        finally { $loaded.Bitmap.Dispose(); $loaded.Stream.Dispose() }
        continue
    }

    # Back up once; never clobber a pristine backup with an already-rebuilt file.
    $backupPath = Join-Path $BackupDir $icon.File
    if (-not (Test-Path $backupPath)) {
        Copy-Item $path $backupPath -Force
        Write-Output "backed up original -> $backupPath"
    }

    $loaded = Load-BitmapUnlocked $path
    $src = $loaded.Bitmap
    try {
        $tip = Get-IconTip $src $icon.Anchor $AlphaThreshold
        $tx = $tip[0]; $ty = $tip[1]
        $bounds = Get-AlphaStats $src $AlphaThreshold

        $srcX = $bounds.MinX
        $srcY = $bounds.MinY
        $artW = $bounds.MaxX - $bounds.MinX + 1
        $artH = $bounds.MaxY - $bounds.MinY + 1

        if ($icon.CropW -gt 0 -and $icon.CropH -gt 0 -and $bounds.Opaque -gt 0) {
            $srcX = [Math]::Max($bounds.MinX, $tx - $icon.CropW + 1)
            $srcY = [Math]::Max($bounds.MinY, $ty)
            $srcX = [Math]::Max(0, [Math]::Min($srcX, $src.Width - 1))
            $srcY = [Math]::Max(0, [Math]::Min($srcY, $src.Height - 1))
            $artW = [Math]::Min($icon.CropW, $src.Width - $srcX)
            $artH = [Math]::Min($icon.CropH, $src.Height - $srcY)
        }

        # Fit into a padded canvas and centre it. The hotspot is measured afterwards, so the tip
        # does not need to sit at a fixed canvas point.
        $pad = [Math]::Max(2, [int][Math]::Round($FinalSize * 0.05))
        $inner = $FinalSize - 2 * $pad
        $scale = [Math]::Min($inner / [Math]::Max(1, $artW), $inner / [Math]::Max(1, $artH))
        $drawW = [int][Math]::Max(1, [Math]::Round($artW * $scale))
        $drawH = [int][Math]::Max(1, [Math]::Round($artH * $scale))
        $destX = [int][Math]::Floor(($FinalSize - $drawW) / 2)
        $destY = [int][Math]::Floor(($FinalSize - $drawH) / 2)

        $final = Resize-RgbaBox -Source $src -SrcX $srcX -SrcY $srcY -SrcW $artW -SrcH $artH `
            -DestX $destX -DestY $destY -DestW $drawW -DestH $drawH -Canvas $FinalSize
        try {
            if ($DebugDump) {
                $dbgDir = Join-Path $repoRoot 'artifacts\cursor-debug'
                if (-not (Test-Path $dbgDir)) { New-Item -ItemType Directory -Force -Path $dbgDir | Out-Null }
                $crop = $src.Clone(
                    (New-Object System.Drawing.Rectangle -ArgumentList $srcX, $srcY, $artW, $artH),
                    [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
                try {
                    $crop.Save((Join-Path $dbgDir ("{0}.crop.png" -f [System.IO.Path]::GetFileNameWithoutExtension($icon.File))),
                        [System.Drawing.Imaging.ImageFormat]::Png)
                }
                finally { $crop.Dispose() }
                $final.Save((Join-Path $dbgDir ("{0}.final.png" -f [System.IO.Path]::GetFileNameWithoutExtension($icon.File))),
                    [System.Drawing.Imaging.ImageFormat]::Png)
            }

            $ms = New-Object System.IO.MemoryStream
            try {
                $final.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
                $png = $ms.ToArray()
            }
            finally { $ms.Dispose() }

            # Measure what we are about to write, so the hotspot is the DRAWN one.
            $checkMs = New-Object System.IO.MemoryStream(, $png)
            $check = [System.Drawing.Bitmap]::new($checkMs)
            try {
                $ct = Get-IconTip $check $icon.Anchor $AlphaThreshold
                $cb = Get-AlphaStats $check $AlphaThreshold
                $checkW = $check.Width; $checkH = $check.Height
            }
            finally { $check.Dispose(); $checkMs.Dispose() }
        }
        finally { $final.Dispose() }

        [System.IO.File]::WriteAllBytes($path, $png)

        # PNG scans top-down; Unity's hotspot origin is bottom-left.
        $hotspotUnityX = $ct[0]
        $hotspotUnityY = $checkH - 1 - $ct[1]
        $inkPct = [Math]::Round(100.0 * ($cb.Opaque / [double]($checkW * $checkH)), 1)

        Write-Output ("{0} [{1}]" -f $icon.File, $icon.Label)
        Write-Output ("    source {0}x{1} at ({2},{3}), tip ({4},{5})  ->  canvas {6}x{6}, art drawn {7}x{8}" -f `
            $artW, $artH, $srcX, $srcY, $tx, $ty, $FinalSize, $drawW, $drawH)
        Write-Output ("    result art occupies x {0}..{1}, y {2}..{3} (PNG coords), opaque={4} ({5}% ink)" -f `
            $cb.MinX, $cb.MaxX, $cb.MinY, $cb.MaxY, $cb.Opaque, $inkPct)
        Write-Output ("    HOTSPOT (Unity bottom-left origin) = x:{0} y:{1}   [intent {2}]" -f `
            $hotspotUnityX, $hotspotUnityY, $icon.Intent)

        $results += [pscustomobject]@{
            Intent = $icon.Intent; Label = $icon.Label
            X = $hotspotUnityX; Y = $hotspotUnityY
            ArtW = ($cb.MaxX - $cb.MinX + 1); ArtH = ($cb.MaxY - $cb.MinY + 1)
        }
    }
    finally { $src.Dispose(); $loaded.Stream.Dispose() }
}

if (-not $Status -and $results.Count -gt 0) {
    Write-Output ""
    Write-Output "Set these in DefaultCursorProfile.asset (icons[] Hotspot, x/y):"
    foreach ($r in $results) {
        Write-Output ("  intent {0} ({1}): Hotspot {{x: {2}, y: {3}}}  drawn {4}x{5}" -f `
            $r.Intent, $r.Label, $r.X, $r.Y, $r.ArtW, $r.ArtH)
    }
}
