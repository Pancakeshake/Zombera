# Generic labelled image grid, for putting renders side by side without an image library.
#
#   powershell -ExecutionPolicy Bypass -File AgentScripts\helmet\make_grid.ps1 `
#       -Title "helmet normal-map strength" -Out clothes-fit\helmet\grid.png `
#       -Files a.png,b.png,c.png -Labels "1.00,0.50,0.25" -Cols 3 -Cell 640
#
# GDI+ only (System.Drawing): the repo's python has no PIL, and Blender's python cannot draw text. Cells are
# drawn with HighQualityBicubic, so pass images that are already the size you want them judged at.
param(
    [Parameter(Mandatory = $true)][string[]]$Files,
    [Parameter(Mandatory = $true)][string]$Out,
    [string]$Title = "",
    [string[]]$Labels = @(),
    [int]$Cols = 0,
    [int]$Cell = 640,
    [int]$Pad = 10,
    [int]$LabelH = 30
)

Add-Type -AssemblyName System.Drawing

# `powershell -File` hands a comma list over as ONE string, so split explicitly. Without this the grid drew
# a single "MISSING: a.png, b.png, ..." cell - the [string[]] cast does not split on commas for -File calls.
$Files = @($Files | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$Labels = @($Labels | ForEach-Object { $_ -split ',' } | Where-Object { $_ })

if ($Cols -le 0) { $Cols = $Files.Count }
$Rows = [math]::Ceiling($Files.Count / $Cols)

$titleH = if ($Title) { 42 } else { 0 }
$w = $Cols * $Cell + ($Cols + 1) * $Pad
$h = $titleH + $Rows * ($Cell + $LabelH) + ($Rows + 1) * $Pad

$bmp = New-Object System.Drawing.Bitmap $w, $h
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::FromArgb(22, 23, 25))
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit

$fontTitle = New-Object System.Drawing.Font("Segoe UI", 16, [System.Drawing.FontStyle]::Bold)
$fontLabel = New-Object System.Drawing.Font("Segoe UI", 13)
$brush = [System.Drawing.Brushes]::WhiteSmoke
$brushDim = [System.Drawing.Brushes]::Silver

if ($Title) { $g.DrawString($Title, $fontTitle, $brush, $Pad, 9) }

for ($i = 0; $i -lt $Files.Count; $i++) {
    $c = $i % $Cols
    $r = [math]::Floor($i / $Cols)
    $x = $Pad + $c * ($Cell + $Pad)
    $y = $titleH + $Pad + $r * ($Cell + $LabelH + $Pad)
    if (Test-Path $Files[$i]) {
        $img = [System.Drawing.Image]::FromFile($Files[$i])
        # Preserve aspect: draw into the cell centred. Stretching a crop to a square cell silently distorts
        # exactly the shape being judged - the helmet came out 13% wider before this.
        $scale = [math]::Min($Cell / $img.Width, $Cell / $img.Height)
        $dw = [int]($img.Width * $scale)
        $dh = [int]($img.Height * $scale)
        $dx = $x + [int](($Cell - $dw) / 2)
        $dy = $y + [int](($Cell - $dh) / 2)
        $g.DrawImage($img, $dx, $dy, $dw, $dh)
        $img.Dispose()
    } else {
        $g.DrawString("MISSING: $($Files[$i])", $fontLabel, $brushDim, $x, $y)
    }
    if ($i -lt $Labels.Count -and $Labels[$i]) {
        $g.DrawString($Labels[$i], $fontLabel, $brushDim, $x, ($y + $Cell + 3))
    }
}

$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
"WROTE $Out"
