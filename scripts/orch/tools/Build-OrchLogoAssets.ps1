# Build-OrchLogoAssets.ps1 - derives the tab/header icon and the wordmark strip from
# a source image (assets\code-orch.png by default; that source is intentionally not
# committed, so pass -Source to an existing image). Run once; the generated PNGs are
# committed. Alpha is kept.
# Windows PowerShell 5.1 only. No network.
[CmdletBinding()]
param([string] $Source = '')

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$orchRoot = Split-Path $PSScriptRoot -Parent
$assetDir = Join-Path $orchRoot 'assets'
$source = $Source
if ([string]::IsNullOrWhiteSpace($source)) { $source = Join-Path $assetDir 'code-orch.png' }
if (-not [IO.File]::Exists($source)) { throw "missing source logo: $source (the source image is intentionally not committed; pass -Source)" }
$limit = 25 * 1024

function Get-AlphaBytes($Bitmap) {
    $rect = New-Object System.Drawing.Rectangle(0, 0, $Bitmap.Width, $Bitmap.Height)
    $data = $Bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $bytes = New-Object byte[] ($data.Stride * $Bitmap.Height)
        [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    } finally { $Bitmap.UnlockBits($data) }
    return [pscustomobject]@{ Bytes = $bytes; Stride = $data.Stride; Width = $Bitmap.Width; Height = $Bitmap.Height }
}

function Get-AlphaColumns($Info, [int] $X0, [int] $X1) {
    $counts = New-Object int[] ($X1 - $X0 + 1)
    for ($y = 0; $y -lt $Info.Height; $y++) {
        $row = $y * $Info.Stride
        for ($x = $X0; $x -le $X1; $x++) {
            if ($Info.Bytes[$row + ($x * 4) + 3] -gt 8) { $counts[$x - $X0]++ }
        }
    }
    return $counts
}

function Get-AlphaRows($Info, [int] $X0, [int] $X1) {
    $min = $Info.Height; $max = -1
    for ($y = 0; $y -lt $Info.Height; $y++) {
        $row = $y * $Info.Stride
        for ($x = $X0; $x -le $X1; $x++) {
            if ($Info.Bytes[$row + ($x * 4) + 3] -gt 8) {
                if ($y -lt $min) { $min = $y }
                if ($y -gt $max) { $max = $y }
                break
            }
        }
    }
    return [pscustomobject]@{ Min = $min; Max = $max }
}

function Save-Resized($SourceBitmap, $SourceRect, [int] $Width, [int] $Height, [string] $Path) {
    $target = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($target)
    try {
        $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $dest = New-Object System.Drawing.Rectangle(0, 0, $Width, $Height)
        $g.DrawImage($SourceBitmap, $dest, $SourceRect, [System.Drawing.GraphicsUnit]::Pixel)
    } finally { $g.Dispose() }
    try { $target.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png) } finally { $target.Dispose() }
}

# The wordmark has thousands of antialiased colours; a 256-colour indexed PNG keeps it
# under 25 KB. The palette keeps alpha per entry (PNG tRNS), so transparency survives.
function Get-OrchLogoPngCrcTable {
    $table = New-Object uint32[] 256
    for ($n = 0; $n -lt 256; $n++) {
        $c = [uint32]$n
        for ($k = 0; $k -lt 8; $k++) {
            if (($c -band 1) -ne 0) { $c = [uint32]([uint32]3988292384 -bxor ($c -shr 1)) } else { $c = [uint32]($c -shr 1) }
        }
        $table[$n] = $c
    }
    return $table
}
$script:OrchLogoPngCrcTable = Get-OrchLogoPngCrcTable

function Get-OrchLogoPngCrc32([byte[]] $Data, [int] $Offset, [int] $Count) {
    $c = [uint32]::MaxValue
    for ($i = $Offset; $i -lt ($Offset + $Count); $i++) {
        $c = [uint32]($script:OrchLogoPngCrcTable[($c -bxor $Data[$i]) -band 0xFF] -bxor ($c -shr 8))
    }
    return [uint32]($c -bxor [uint32]::MaxValue)
}

function Get-OrchLogoPngAdler32([byte[]] $Data) {
    $a = [uint32]1; $b = [uint32]0
    foreach ($v in $Data) { $a = [uint32](($a + $v) % 65521); $b = [uint32](($b + $a) % 65521) }
    return [uint32](($b -shl 16) -bor $a)
}

function Write-OrchLogoPngBe32($Stream, [uint32] $Value) {
    $Stream.WriteByte([byte](($Value -shr 24) -band 0xFF))
    $Stream.WriteByte([byte](($Value -shr 16) -band 0xFF))
    $Stream.WriteByte([byte](($Value -shr 8) -band 0xFF))
    $Stream.WriteByte([byte]($Value -band 0xFF))
}

function Write-OrchLogoPngChunk($Stream, [string] $Type, [byte[]] $Data) {
    Write-OrchLogoPngBe32 $Stream ([uint32]$Data.Length)
    $typeBytes = [Text.Encoding]::ASCII.GetBytes($Type)
    $Stream.Write($typeBytes, 0, 4)
    if ($Data.Length -gt 0) { $Stream.Write($Data, 0, $Data.Length) }
    $crcData = New-Object byte[] (4 + $Data.Length)
    [Array]::Copy($typeBytes, 0, $crcData, 0, 4)
    if ($Data.Length -gt 0) { [Array]::Copy($Data, 0, $crcData, 4, $Data.Length) }
    Write-OrchLogoPngBe32 $Stream (Get-OrchLogoPngCrc32 $crcData 0 $crcData.Length)
}

function Save-OrchLogoIndexedPng($Bitmap, [string] $Path) {
    $w = $Bitmap.Width; $h = $Bitmap.Height
    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $data = $Bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $bytes = New-Object byte[] ($stride * $h)
    try { [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length) } finally { $Bitmap.UnlockBits($data) }

    $counts = @{}
    for ($y = 0; $y -lt $h; $y++) {
        $row = $y * $stride
        for ($x = 0; $x -lt $w; $x++) {
            $i = $row + ($x * 4)
            $alpha = [int]$bytes[$i + 3]
            if ($alpha -eq 0) { $key = 0 }
            else {
                $key = ($alpha -shl 24) -bor ([int]$bytes[$i + 2] -shl 16) -bor ([int]$bytes[$i + 1] -shl 8) -bor [int]$bytes[$i]
            }
            if ($counts.ContainsKey($key)) { $counts[$key]++ } else { $counts[$key] = 1 }
        }
    }
    $keys = New-Object 'System.Collections.Generic.List[int]'
    $keys.Add(0)
    foreach ($e in @($counts.GetEnumerator() | Sort-Object Value -Descending)) {
        if ($keys.Count -ge 256) { break }
        if ($e.Key -ne 0) { $keys.Add([int]$e.Key) }
    }
    $map = @{}
    for ($i = 0; $i -lt $keys.Count; $i++) { $map[$keys[$i]] = $i }
    if ($map.Count -lt $counts.Count) {
        for ($i = $keys.Count; $i -lt 256; $i++) { $keys.Add(0) }
        foreach ($key in @($counts.Keys)) {
            if ($map.ContainsKey($key)) { continue }
            $alpha = ($key -shr 24) -band 255; $r = ($key -shr 16) -band 255
            $g = ($key -shr 8) -band 255; $b = $key -band 255
            $best = 0; $bestDist = [double]::MaxValue
            for ($pi = 0; $pi -lt $keys.Count; $pi++) {
                $pk = $keys[$pi]
                if ($pk -eq 0 -and $key -ne 0) { continue }
                $da = $alpha - (($pk -shr 24) -band 255); $dr = $r - (($pk -shr 16) -band 255)
                $dg = $g - (($pk -shr 8) -band 255); $db = $b - ($pk -band 255)
                $dist = ($da * $da * 4) + ($dr * $dr) + ($dg * $dg) + ($db * $db)
                if ($dist -lt $bestDist) { $bestDist = $dist; $best = $pi }
            }
            $map[$key] = $best
        }
    }
    while ($keys.Count -lt 256) { $keys.Add(0) }

    $raw = New-Object byte[] (($w + 1) * $h)
    for ($y = 0; $y -lt $h; $y++) {
        $srow = $y * $stride; $drow = $y * ($w + 1)
        for ($x = 0; $x -lt $w; $x++) {
            $i = $srow + ($x * 4)
            $alpha = [int]$bytes[$i + 3]
            if ($alpha -eq 0) { $key = 0 }
            else {
                $key = ($alpha -shl 24) -bor ([int]$bytes[$i + 2] -shl 16) -bor ([int]$bytes[$i + 1] -shl 8) -bor [int]$bytes[$i]
            }
            $raw[$drow + 1 + $x] = [byte]$map[$key]
        }
    }
    $ms = New-Object IO.MemoryStream
    $ds = New-Object IO.Compression.DeflateStream($ms, [IO.Compression.CompressionMode]::Compress, $true)
    $ds.Write($raw, 0, $raw.Length); $ds.Dispose()
    $deflated = $ms.ToArray(); $ms.Dispose()
    $zlib = New-Object byte[] ($deflated.Length + 6)
    $zlib[0] = 0x78; $zlib[1] = 0x9C
    [Array]::Copy($deflated, 0, $zlib, 2, $deflated.Length)
    $adler = Get-OrchLogoPngAdler32 $raw
    $zlib[$zlib.Length - 4] = [byte](($adler -shr 24) -band 0xFF)
    $zlib[$zlib.Length - 3] = [byte](($adler -shr 16) -band 0xFF)
    $zlib[$zlib.Length - 2] = [byte](($adler -shr 8) -band 0xFF)
    $zlib[$zlib.Length - 1] = [byte]($adler -band 0xFF)

    $plte = New-Object byte[] 768
    $trns = New-Object byte[] 256
    for ($i = 0; $i -lt 256; $i++) {
        $k = $keys[$i]
        $plte[$i * 3] = [byte](($k -shr 16) -band 255)
        $plte[$i * 3 + 1] = [byte](($k -shr 8) -band 255)
        $plte[$i * 3 + 2] = [byte]($k -band 255)
        $trns[$i] = [byte](($k -shr 24) -band 255)
    }
    $ihdr = New-Object byte[] 13
    $ihdr[0] = [byte](($w -shr 24) -band 255); $ihdr[1] = [byte](($w -shr 16) -band 255)
    $ihdr[2] = [byte](($w -shr 8) -band 255); $ihdr[3] = [byte]($w -band 255)
    $ihdr[4] = [byte](($h -shr 24) -band 255); $ihdr[5] = [byte](($h -shr 16) -band 255)
    $ihdr[6] = [byte](($h -shr 8) -band 255); $ihdr[7] = [byte]($h -band 255)
    $ihdr[8] = 8; $ihdr[9] = 3; $ihdr[10] = 0; $ihdr[11] = 0; $ihdr[12] = 0
    $fs = [IO.File]::Create($Path)
    try {
        $fs.Write([byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A), 0, 8)
        Write-OrchLogoPngChunk $fs 'IHDR' $ihdr
        Write-OrchLogoPngChunk $fs 'PLTE' $plte
        Write-OrchLogoPngChunk $fs 'tRNS' $trns
        Write-OrchLogoPngChunk $fs 'IDAT' $zlib
        Write-OrchLogoPngChunk $fs 'IEND' (New-Object byte[] 0)
    } finally { $fs.Dispose() }
}

function Save-OrchLogoIndexedResized($SourceBitmap, $SourceRect, [int] $Width, [int] $Height, [string] $Path) {
    $target = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($target)
    try {
        $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $dest = New-Object System.Drawing.Rectangle(0, 0, $Width, $Height)
        $g.DrawImage($SourceBitmap, $dest, $SourceRect, [System.Drawing.GraphicsUnit]::Pixel)
    } finally { $g.Dispose() }
    try { Save-OrchLogoIndexedPng $target $Path } finally { $target.Dispose() }
}

$src = [System.Drawing.Bitmap]::new($source)
try {
    $info = Get-AlphaBytes $src
    $cols = Get-AlphaColumns $info 0 ($src.Width - 1)
    $firstInk = -1
    for ($i = 0; $i -lt $cols.Count; $i++) { if ($cols[$i] -gt 0) { $firstInk = $i; break } }
    if ($firstInk -lt 0) { throw 'the source logo is fully transparent' }

    # The icon is the ink left of the first wide, fully transparent gap.
    $gapStart = -1; $run = 0
    for ($i = $firstInk; $i -lt $cols.Count; $i++) {
        if ($cols[$i] -eq 0) {
            $run++
            if ($run -ge 24) { $gapStart = $i - $run + 1; break }
        } else { $run = 0 }
    }
    if ($gapStart -lt 0) { throw 'no wide transparent gap after the icon' }
    $iconLeft = $firstInk; $iconRight = $gapStart - 1
    $rows = Get-AlphaRows $info $iconLeft $iconRight
    if ($rows.Max -lt $rows.Min) { throw 'the icon has no opaque rows' }
    $iconW = $iconRight - $iconLeft + 1; $iconH = $rows.Max - $rows.Min + 1
    $side = [Math]::Max($iconW, $iconH)
    $pad = [int][Math]::Ceiling($side * 0.06)
    $box = $side + (2 * $pad)
    $cx = ($iconLeft + $iconRight) / 2.0; $cy = ($rows.Min + $rows.Max) / 2.0
    $boxX = [int][Math]::Round($cx - ($box / 2.0)); $boxY = [int][Math]::Round($cy - ($box / 2.0))
    $boxX = [Math]::Max(0, [Math]::Min($boxX, $src.Width - $box))
    $boxY = [Math]::Max(0, [Math]::Min($boxY, $src.Height - $box))
    $iconRect = New-Object System.Drawing.Rectangle($boxX, $boxY, $box, $box)
    Write-Host ("icon bbox x={0}..{1} y={2}..{3} crop={4}x{5} at {6},{7}" -f $iconLeft, $iconRight, $rows.Min, $rows.Max, $box, $box, $boxX, $boxY)

    Save-Resized $src $iconRect 64 64 (Join-Path $assetDir 'orch-icon-64.png')
    Save-Resized $src $iconRect 96 96 (Join-Path $assetDir 'orch-icon-96.png')

    # The wordmark strip is the whole logo, 80 px tall, for later use (not on the page).
    $allRows = Get-AlphaRows $info 0 ($src.Width - 1)
    $allCols = Get-AlphaColumns $info 0 ($src.Width - 1)
    $left = -1; $right = -1
    for ($i = 0; $i -lt $allCols.Count; $i++) { if ($allCols[$i] -gt 0) { if ($left -lt 0) { $left = $i }; $right = $i } }
    $logoH = $allRows.Max - $allRows.Min + 1; $logoW = $right - $left + 1
    $wordH = 80; $wordW = [int][Math]::Round($logoW * ($wordH / [double]$logoH))
    $wordRect = New-Object System.Drawing.Rectangle($left, $allRows.Min, $logoW, $logoH)
    Save-OrchLogoIndexedResized $src $wordRect $wordW $wordH (Join-Path $assetDir 'orch-wordmark-h80.png')

    foreach ($name in @('orch-icon-64.png', 'orch-icon-96.png', 'orch-wordmark-h80.png')) {
        $path = Join-Path $assetDir $name
        $file = Get-Item -LiteralPath $path
        $bmp = [System.Drawing.Bitmap]::new($path)
        try { $dims = "$($bmp.Width)x$($bmp.Height)" } finally { $bmp.Dispose() }
        Write-Host ("{0} {1} {2} bytes" -f $name, $dims, $file.Length)
        if ($file.Length -ge $limit) { throw "$name is $($file.Length) bytes, not under 25 KB" }
    }
} finally { $src.Dispose() }
