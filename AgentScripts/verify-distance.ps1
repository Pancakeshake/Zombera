# verify-distance.ps1
# Independent check of the distance sheet, done WITHOUT Unity: decode the PNGs the job wrote and
#   1. re-measure each full frame's subject box (pixel height, as a player would see it), and
#   2. prove each crop really is a nearest-neighbour blow-up of the frame region it claims to be.
# The tool asserts this internally; this script is the outside opinion.

Add-Type -AssemblyName System.Drawing

function Read-Pixels([string]$path) {
    $bmp = New-Object System.Drawing.Bitmap $path
    $rect = New-Object System.Drawing.Rectangle 0, 0, $bmp.Width, $bmp.Height
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bytes = New-Object byte[] ($data.Stride * $bmp.Height)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    $bmp.UnlockBits($data)
    $image = [pscustomobject]@{
        Width = $bmp.Width; Height = $bmp.Height; Stride = $data.Stride; Bytes = $bytes
        B = $bytes[0]; G = $bytes[1]; R = $bytes[2]
    }
    $bmp.Dispose()
    return $image
}

function Measure-Subject($image) {
    $minX = $image.Width; $minY = $image.Height; $maxX = -1; $maxY = -1; $count = 0
    for ($y = 0; $y -lt $image.Height; $y++) {
        $row = $y * $image.Stride
        for ($x = 0; $x -lt $image.Width; $x++) {
            $o = $row + ($x * 4)
            if ([Math]::Abs($image.R - $image.Bytes[$o + 2]) -le 3 -and
                [Math]::Abs($image.G - $image.Bytes[$o + 1]) -le 3 -and
                [Math]::Abs($image.B - $image.Bytes[$o]) -le 3) { continue }
            $count++
            if ($x -lt $minX) { $minX = $x }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
    if ($count -eq 0) { return [pscustomobject]@{ Count = 0; W = 0; H = 0; MinX = 0; MinY = 0 } }
    return [pscustomobject]@{
        Count = $count; MinX = $minX; MinY = $minY; MaxX = $maxX; MaxY = $maxY
        W = ($maxX - $minX + 1); H = ($maxY - $minY + 1)
    }
}

$dir = "A:\Zombera\artifacts\civilian-optimiser"
$cells = @(
    @{ Tier = "Complete"; Distance = 10; Scale = 2; Crop = 184 },
    @{ Tier = "Complete"; Distance = 30; Scale = 7; Crop = 224 },
    @{ Tier = "Decimated-0.50"; Distance = 30; Scale = 7; Crop = 224 },
    @{ Tier = "Decimated-0.25"; Distance = 60; Scale = 14; Crop = 224 },
    @{ Tier = "Decimated-1000-t"; Distance = 30; Scale = 7; Crop = 210 },
    @{ Tier = "Decimated-1000-t"; Distance = 60; Scale = 14; Crop = 224 },
    @{ Tier = "Decimated-1000-t"; Distance = 120; Scale = 25; Crop = 250 }
)

Write-Output "=== full-frame subject, measured from the PNG (background = its own corner pixel) ==="
foreach ($cell in $cells) {
    $frame = Read-Pixels ("$dir\distance-sheet-{0}-{1}m-frame.png" -f $cell.Tier, $cell.Distance)
    $box = Measure-Subject $frame
    $bgu = "{0},{1},{2}" -f $frame.R, $frame.G, $frame.B
    Write-Output ("{0,-20} {1,4} m frame bbox {2}x{3} px at ({4},{5}) count={6} bg={7}" -f
        $cell.Tier, $cell.Distance, $box.W, $box.H, $box.MinX, $box.MinY, $box.Count, $bgu)
}

Write-Output ""
Write-Output "=== crop == nearest-neighbour blow-up of the frame region? ==="
foreach ($cell in $cells) {
    $frame = Read-Pixels ("$dir\distance-sheet-{0}-{1}m-frame.png" -f $cell.Tier, $cell.Distance)
    $crop = Read-Pixels ("$dir\distance-sheet-{0}-{1}m.png" -f $cell.Tier, $cell.Distance)
    $box = Measure-Subject $frame
    $scale = $cell.Scale

    # The tool's rule, re-derived here: margin = clamp(bboxHeight/20, 2, 8), clipped to the frame.
    $margin = [Math]::Min(8, [Math]::Max(2, [int][Math]::Floor($box.H / 20)))
    $rx = [Math]::Max(0, $box.MinX - $margin)
    $ry = [Math]::Max(0, $box.MinY - $margin)
    $rw = [Math]::Min($frame.Width, $box.MaxX + 1 + $margin) - $rx
    $rh = [Math]::Min($frame.Height, $box.MaxY + 1 + $margin) - $ry
    $expectedW = $rw * $scale
    $expectedH = $rh * $scale

    $mismatch = 0
    $compared = 0
    for ($cy = 0; $cy -lt $crop.Height; $cy++) {
        $fy = $ry + [int][Math]::Floor($cy / $scale)
        for ($cx = 0; $cx -lt $crop.Width; $cx++) {
            $fx = $rx + [int][Math]::Floor($cx / $scale)
            $fo = ($fy * $frame.Stride) + ($fx * 4)
            $co = ($cy * $crop.Stride) + ($cx * 4)
            $compared++
            if ($crop.Bytes[$co] -ne $frame.Bytes[$fo] -or
                $crop.Bytes[$co + 1] -ne $frame.Bytes[$fo + 1] -or
                $crop.Bytes[$co + 2] -ne $frame.Bytes[$fo + 2]) { $mismatch++ }
        }
    }

    $sizeOk = ($crop.Width -eq $expectedW) -and ($crop.Height -eq $expectedH)
    Write-Output ("{0,-20} {1,4} m scale x{2,-3} crop {3}x{4} expected {5}x{6} sizeMatch={7} pixels compared={8} mismatches={9}" -f
        $cell.Tier, $cell.Distance, $scale, $crop.Width, $crop.Height, $expectedW, $expectedH, $sizeOk, $compared, $mismatch)
}

Write-Output ""
Write-Output "=== montage: re-derive the layout and confirm all 16 cells are the crops, in order ==="
# Independent re-derivation of the sheet's layout: gutter 10, column width = widest crop in that column,
# row height = tallest crop in that row, every cell centred in its box. Row 0 is the top row.
$gutter = 10
$rows = 4
$columns = 4
$tiers = @("Complete", "Decimated-0.50", "Decimated-0.25", "Decimated-1000-t")
$distances = @(10, 30, 60, 120)
$cropW = New-Object 'int[,]' $rows, $columns
$cropH = New-Object 'int[,]' $rows, $columns
$pixels = New-Object 'object[,]' $rows, $columns
for ($r = 0; $r -lt $rows; $r++) {
    for ($c = 0; $c -lt $columns; $c++) {
        $crop = Read-Pixels ("$dir\distance-sheet-{0}-{1}m.png" -f $tiers[$r], $distances[$c])
        $cropW[$r, $c] = $crop.Width
        $cropH[$r, $c] = $crop.Height
        $pixels[$r, $c] = $crop
    }
}
$colW = New-Object int[] $columns
$rowH = New-Object int[] $rows
for ($c = 0; $c -lt $columns; $c++) { for ($r = 0; $r -lt $rows; $r++) { if ($cropW[$r, $c] -gt $colW[$c]) { $colW[$c] = $cropW[$r, $c] } } }
for ($r = 0; $r -lt $rows; $r++) { for ($c = 0; $c -lt $columns; $c++) { if ($cropH[$r, $c] -gt $rowH[$r]) { $rowH[$r] = $cropH[$r, $c] } } }
$colOff = New-Object int[] $columns
$rowOff = New-Object int[] $rows
$running = $gutter
for ($c = 0; $c -lt $columns; $c++) { $colOff[$c] = $running; $running += $colW[$c] + $gutter }
$width = $running
$running = $gutter
for ($r = 0; $r -lt $rows; $r++) { $rowOff[$r] = $running; $running += $rowH[$r] + $gutter }
$height = $running

$sheet = Read-Pixels "$dir\distance-sheet.png"
Write-Output ("sheet {0}x{1}; re-derived {2}x{3} (expectedWidth={4} expectedHeight={5})" -f
    $sheet.Width, $sheet.Height, $width, $height, ($sheet.Width -eq $width), ($sheet.Height -eq $height))

$bad = 0
for ($r = 0; $r -lt $rows; $r++) {
    for ($c = 0; $c -lt $columns; $c++) {
        $crop = $pixels[$r, $c]
        $x = $colOff[$c] + [int](($colW[$c] - $crop.Width) / 2)
        $top = $rowOff[$r] + [int](($rowH[$r] - $crop.Height) / 2)
        $samples = 0
        foreach ($frac in @(0.1, 0.5, 0.9)) {
            $cx = [int]($crop.Width * $frac)
            $cy = [int]($crop.Height * $frac)
            $so = ((($top + $cy)) * $sheet.Stride) + (($x + $cx) * 4)
            $co = ($cy * $crop.Stride) + ($cx * 4)
            $samples++
            if ($sheet.Bytes[$so] -ne $crop.Bytes[$co] -or
                $sheet.Bytes[$so + 1] -ne $crop.Bytes[$co + 1] -or
                $sheet.Bytes[$so + 2] -ne $crop.Bytes[$co + 2]) { $bad++ }
        }
        Write-Output ("  cell({0},{1}) {2,-20} {3,3} m placed at ({4},{5}) - {6} samples checked, all match = {7}" -f
            $r, $c, $tiers[$r], $distances[$c], $x, $top, $samples, ($bad -eq 0))
    }
}
Write-Output ("montage mismatches: {0}" -f $bad)

