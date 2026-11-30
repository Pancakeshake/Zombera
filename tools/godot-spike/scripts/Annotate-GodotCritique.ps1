<#
.SYNOPSIS
  Renders Red/Amber/Cyan bounding-box overlays onto Godot QA screenshots from a Codex critique.json.
  Outputs annotated PNGs into <RoundDir>\annotated\ using native System.Drawing (zero external tools).
#>
param(
    [Parameter(Mandatory = $true)][string]$RoundDir
)

$ErrorActionPreference = 'Stop'
$critiquePath = Join-Path $RoundDir 'critique.json'
if (-not (Test-Path -LiteralPath $critiquePath)) { throw "Missing critique.json in $RoundDir" }

Add-Type -AssemblyName System.Drawing
$c = Get-Content -LiteralPath $critiquePath -Raw | ConvertFrom-Json
$outDir = Join-Path $RoundDir 'annotated'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$defects = @($c.defects)
$byImage = @{}
foreach ($d in $defects) {
    if (-not $byImage.ContainsKey($d.image)) { $byImage[$d.image] = New-Object System.Collections.ArrayList }
    [void]$byImage[$d.image].Add($d)
}

$scoreByImage = @{}
foreach ($s in @($c.shotScores)) { $scoreByImage[$s.image] = $s.score }

$generated = 0
$images = Get-ChildItem -LiteralPath $RoundDir -Filter '*.png' -File | Sort-Object Name
foreach ($imgFile in $images) {
    $src = [System.Drawing.Image]::FromFile($imgFile.FullName)
    $bmp = New-Object System.Drawing.Bitmap($src.Width, $src.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAlias
    $g.DrawImage($src, 0, 0, $src.Width, $src.Height)
    $src.Dispose()

    $fontBadge = New-Object System.Drawing.Font('Segoe UI', 14, [System.Drawing.FontStyle]::Bold)
    $fontScore = New-Object System.Drawing.Font('Segoe UI', 16, [System.Drawing.FontStyle]::Bold)
    $fontLeg   = New-Object System.Drawing.Font('Segoe UI', 11, [System.Drawing.FontStyle]::Regular)
    $w = $bmp.Width; $h = $bmp.Height

    $list = if ($byImage.ContainsKey($imgFile.Name)) { $byImage[$imgFile.Name] } else { @() }
    $legendLines = New-Object System.Collections.ArrayList

    foreach ($d in $list) {
        $col = switch ($d.severity) {
            'critical' { [System.Drawing.Color]::FromArgb(245, 224, 42, 58) }
            'major'    { [System.Drawing.Color]::FromArgb(240, 240, 165, 35) }
            default    { [System.Drawing.Color]::FromArgb(230, 72, 198, 238) }
        }
        $bb = @($d.bboxNorm1000)
        if ($bb.Count -eq 4) {
            $x1 = [int]([math]::Min(1000, [math]::Max(0, $bb[0])) * $w / 1000.0)
            $y1 = [int]([math]::Min(1000, [math]::Max(0, $bb[1])) * $h / 1000.0)
            $x2 = [int]([math]::Min(1000, [math]::Max(0, $bb[2])) * $w / 1000.0)
            $y2 = [int]([math]::Min(1000, [math]::Max(0, $bb[3])) * $h / 1000.0)
            $rw = [math]::Max(18, $x2 - $x1); $rh = [math]::Max(18, $y2 - $y1)
            $pen = New-Object System.Drawing.Pen($col, 4)
            $g.DrawRectangle($pen, $x1, $y1, $rw, $rh)
            $pen.Dispose()

            $tag = "#$($d.id) [$($d.lane)]"
            $sz = $g.MeasureString($tag, $fontBadge)
            $by = [math]::Max(4, $y1 - [int]$sz.Height - 4)
            $bgBrush = New-Object System.Drawing.SolidBrush($col)
            $g.FillRectangle($bgBrush, $x1, $by, [int]$sz.Width + 10, [int]$sz.Height + 4)
            $g.DrawString($tag, $fontBadge, [System.Drawing.Brushes]::White, $x1 + 5, $by + 2)
            $bgBrush.Dispose()
        }
        [void]$legendLines.Add("#$($d.id) [$($d.severity.ToUpper()) / $($d.lane)] $($d.title)")
    }

    # Top-right QA score pill
    $shotScore = if ($scoreByImage.ContainsKey($imgFile.Name)) { $scoreByImage[$imgFile.Name] } else { $c.overallScore }
    $pillText = "SCORE $shotScore/100  |  ROUND $($c.overallScore)/100  |  $($list.Count) DEFECTS"
    $ps = $g.MeasureString($pillText, $fontScore)
    $px = $w - [int]$ps.Width - 36; $py = 16
    $darkBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(225, 14, 13, 16))
    $crimsonPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(245, 217, 43, 58), 2)
    $g.FillRectangle($darkBrush, $px, $py, [int]$ps.Width + 20, [int]$ps.Height + 12)
    $g.DrawRectangle($crimsonPen, $px, $py, [int]$ps.Width + 20, [int]$ps.Height + 12)
    $g.DrawString($pillText, $fontScore, [System.Drawing.Brushes]::White, $px + 10, $py + 6)
    $crimsonPen.Dispose()

    # Bottom legend strip
    if ($legendLines.Count -gt 0) {
        $lh = 22 * $legendLines.Count + 14
        $ly = $h - $lh
        $g.FillRectangle($darkBrush, 0, $ly, $w, $lh)
        for ($i = 0; $i -lt $legendLines.Count; $i++) {
            $g.DrawString($legendLines[$i], $fontLeg, [System.Drawing.Brushes]::Gainsboro, 16, $ly + 7 + $i * 22)
        }
    }

    $darkBrush.Dispose(); $fontBadge.Dispose(); $fontScore.Dispose(); $fontLeg.Dispose(); $g.Dispose()
    $bmp.Save((Join-Path $outDir $imgFile.Name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $generated++
}

[ordered]@{ ok = $true; annotatedDir = $outDir; imagesAnnotated = $generated; defectsPlotted = $defects.Count } | ConvertTo-Json -Compress
