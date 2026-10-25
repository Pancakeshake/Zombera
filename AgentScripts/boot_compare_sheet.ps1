# Compose a labelled before/after sheet for the SWAT boot fit.
#   powershell -File AgentScripts\boot_compare_sheet.ps1 -After 65
# Panels: build 27 (the shape reference) and the new build, each full side view plus a 4x heel zoom
# cropped from the same 900x900 render, so the pink heel crease can be judged at pixel level.
param(
    [int]$Reference = 27,
    [int]$After = 65,
    [string]$Out = "A:\Zombera\artifacts\parallel\boots-natural-vs-reference.png"
)
Add-Type -AssemblyName System.Drawing

$root = "A:\Zombera\clothes-fit"
$panel = 620
$zoomW = 400; $zoomH = 320; $zoom = 4
$pad = 18
$labelH = 34

function Load-Image($path) {
    if (-not (Test-Path $path)) { throw "missing render: $path" }
    return [System.Drawing.Image]::FromFile($path)
}

function Draw-Panel($g, $img, $x, $y, $w, $h, $label, $font, $brush, $back) {
    $g.FillRectangle($back, $x, $y, $w, $h)
    $g.DrawImage($img, (New-Object System.Drawing.Rectangle $x, $y, $w, $h))
    $g.DrawString($label, $font, $brush, ($x + 10), ($y + $h - 26))
}

$refSide = Load-Image "$root\bootfit$Reference-M\side.png"
$aftSide = Load-Image "$root\bootfit$After-M\side.png"
$refZoom = Load-Image "$root\bootfit$Reference-M\heel-zoom.png"
$aftZoomPath = "$root\bootfit$After-M\heel-zoom.png"

# crop the after heel zoom with the same rectangle the reference used, so the two are comparable
if (-not (Test-Path $aftZoomPath)) {
    $src = Load-Image "$root\bootfit$After-M\side.png"
    $bmp = New-Object System.Drawing.Bitmap ($zoomW), ($zoomH)
    $zg = [System.Drawing.Graphics]::FromImage($bmp)
    $zg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $zg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $zg.DrawImage($src, (New-Object System.Drawing.Rectangle 0, 0, $zoomW, $zoomH),
                  (New-Object System.Drawing.Rectangle 170, 600, 100, 80), [System.Drawing.GraphicsUnit]::Pixel)
    $bmp.Save($aftZoomPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $zg.Dispose(); $bmp.Dispose(); $src.Dispose()
}
$aftZoom = Load-Image $aftZoomPath

$colW = $panel
$sheetW = $pad + 2 * ($colW + $pad)
$sheetH = $pad + $labelH + $panel + $pad + $labelH + $zoomH + $pad
$sheet = New-Object System.Drawing.Bitmap $sheetW, $sheetH
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.Clear([System.Drawing.Color]::FromArgb(28, 28, 30))
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$font = New-Object System.Drawing.Font "Segoe UI", 13
$small = New-Object System.Drawing.Font "Segoe UI", 11
$white = [System.Drawing.Brushes]::White
$grey = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(58, 58, 62))

$g.DrawString("build $Reference - shape reference (uniform scale, foot enclosed, pink heel crease)", $font, $white, $pad, $pad)
$g.DrawString("build $After - natural uniform fit, heel crease covered", $font, $white, ($pad + $colW + $pad), $pad)
$y = $pad + $labelH
Draw-Panel $g $refSide $pad $y $colW $panel "" $small $white $grey
Draw-Panel $g $aftSide ($pad + $colW + $pad) $y $colW $panel "" $small $white $grey

$y2 = $y + $panel + $pad
$g.DrawString("heel, 4x zoom", $small, $white, $pad, $y2)
$g.DrawString("heel, 4x zoom", $small, $white, ($pad + $colW + $pad), $y2)
$g.DrawImage($refZoom, (New-Object System.Drawing.Rectangle $pad, ($y2 + 20), $zoomW, $zoomH))
$g.DrawImage($aftZoom, (New-Object System.Drawing.Rectangle ($pad + $colW + $pad), ($y2 + 20), $zoomW, $zoomH))

$sheet.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $sheet.Dispose()
$refSide.Dispose(); $aftSide.Dispose(); $refZoom.Dispose(); $aftZoom.Dispose()
Write-Host "wrote $Out"
