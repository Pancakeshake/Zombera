#requires -Version 5.1
<#
    Generates melee-curves.json with the NUnitLite exe (--curves), draws three 1600x1000 PNGs
    with System.Drawing, and publishes all of them plus hit-table.md into artifacts\melee\p0
    (dotnet cannot write there). One series table drives both the plotted lines and the legend,
    so every legend swatch shows the line's real colour and dash style.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'tests\Zombera.OfflineMelee.Tests.csproj'
$results = Join-Path $root 'results'
$jsonPath = Join-Path $results 'melee-curves.json'
$artifactDir = Join-Path $root '..\..\artifacts\melee\p0'

New-Item -ItemType Directory -Force -Path $results | Out-Null
New-Item -ItemType Directory -Force -Path $artifactDir | Out-Null

Write-Host "=== Generating melee curves ===" -ForegroundColor Cyan
& dotnet run --project $project -c Release -- --curves $jsonPath
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $jsonPath)) {
    Write-Host "FAIL: curve generation did not produce $jsonPath" -ForegroundColor Red
    exit 1
}

$data = Get-Content -Path $jsonPath -Raw | ConvertFrom-Json
Add-Type -AssemblyName System.Drawing

$width = 1600
$height = 1000
$titleFont = New-Object System.Drawing.Font('Segoe UI', 17, [System.Drawing.FontStyle]::Bold)
$panelFont = New-Object System.Drawing.Font('Segoe UI', 11, [System.Drawing.FontStyle]::Bold)
$axisFont = New-Object System.Drawing.Font('Segoe UI', 9)
$legendFont = New-Object System.Drawing.Font('Segoe UI', 8)
$axisBrush = [System.Drawing.Brushes]::Black
$dimBrush = [System.Drawing.Brushes]::DimGray

$hitColor = [System.Drawing.Color]::FromArgb(30, 90, 200)
$grazeColor = [System.Drawing.Color]::FromArgb(220, 130, 20)
$missColor = [System.Drawing.Color]::FromArgb(200, 40, 40)
$linearColor = [System.Drawing.Color]::FromArgb(150, 150, 150)
$oldColor = [System.Drawing.Color]::FromArgb(140, 140, 140)
$damageColor = [System.Drawing.Color]::FromArgb(30, 90, 200)
$staminaColor = [System.Drawing.Color]::FromArgb(30, 150, 70)
$koColor = [System.Drawing.Color]::FromArgb(150, 45, 150)
$classColors = @(
    [System.Drawing.Color]::FromArgb(30, 90, 200),
    [System.Drawing.Color]::FromArgb(200, 60, 40),
    [System.Drawing.Color]::FromArgb(220, 140, 20),
    [System.Drawing.Color]::FromArgb(140, 50, 160)
)

function New-Chart {
    $bitmap = New-Object System.Drawing.Bitmap($width, $height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
    $graphics.Clear([System.Drawing.Color]::White)
    return @($bitmap, $graphics)
}

function Level-X {
    param($x0, $w, $level)
    return $x0 + ((($level - 1) / 99.0) * $w)
}

function Value-Y {
    param($y0, $h, $value, $min, $max)
    return $y0 + $h - ((($value - $min) / ($max - $min)) * $h)
}

function Draw-Frame {
    param($g, $x0, $y0, $w, $h, $xTicks, $yTicks, $yMin, $yMax, $yFormat, $yLabel, $xLabel)
    $g.DrawRectangle([System.Drawing.Pens]::LightGray, $x0, $y0, $w, $h)
    foreach ($tick in $yTicks) {
        $py = Value-Y $y0 $h $tick $yMin $yMax
        $g.DrawLine([System.Drawing.Pens]::Gainsboro, $x0, $py, ($x0 + $w), $py)
        $text = if ($yFormat -eq 'percent') { '{0:0}%' -f ($tick * 100) } else { '{0:0.##}' -f $tick }
        $g.DrawString($text, $axisFont, $axisBrush, ($x0 - 42), ($py - 7))
    }
    foreach ($tick in $xTicks) {
        $px = Level-X $x0 $w $tick
        $g.DrawLine([System.Drawing.Pens]::Gainsboro, $px, $y0, $px, ($y0 + $h))
        $g.DrawString([string]$tick, $axisFont, $axisBrush, ($px - 8), ($y0 + $h + 4))
    }
    $g.DrawString($yLabel, $axisFont, $axisBrush, ($x0 - 66), ($y0 - 16))
    $g.DrawString($xLabel, $axisFont, $axisBrush, ($x0 + ($w / 2) - 30), ($y0 + $h + 22))
}

function Draw-Line {
    param($g, $points, $color, $width, $style)
    if ($points.Count -lt 2) { return }
    $pen = New-Object System.Drawing.Pen($color, $width)
    $pen.DashStyle = $style
    $g.DrawLines($pen, $points.ToArray())
    $pen.Dispose()
}

function Draw-Legend {
    param($g, $x, $y, $entries, $swatch)
    for ($i = 0; $i -lt $entries.Count; $i++) {
        $entry = $entries[$i]
        $lineY = $y + ($i * 17)
        $pen = New-Object System.Drawing.Pen($entry.Color, 2.0)
        $pen.DashStyle = $entry.Style
        $g.DrawLine($pen, $x, ($lineY + 7), ($x + $swatch), ($lineY + 7))
        $pen.Dispose()
        $g.DrawString($entry.Label, $legendFont, $axisBrush, ($x + $swatch + 5), $lineY)
    }
}

# ---------------------------------------------------------------------------
# 1. melee-hit-curves.png: four class panels, hit/graze/miss plus a linear hit reference.
# ---------------------------------------------------------------------------
$chart = New-Chart
$bitmap = $chart[0]
$graphics = $chart[1]
$graphics.DrawString(
    'Melee hit / graze / miss vs Melee skill  -  class table at Strength 1, defender Agility 1',
    $titleFont, $axisBrush, 40, 12)

$chanceSeries = @(
    @{ Label = 'Hit';              Color = $hitColor;    Style = [System.Drawing.Drawing2D.DashStyle]::Solid; Key = 'hit' },
    @{ Label = 'Graze';            Color = $grazeColor;  Style = [System.Drawing.Drawing2D.DashStyle]::Solid; Key = 'graze' },
    @{ Label = 'Miss';             Color = $missColor;   Style = [System.Drawing.Drawing2D.DashStyle]::Solid; Key = 'miss' },
    @{ Label = 'Hit (linear ref)'; Color = $linearColor; Style = [System.Drawing.Drawing2D.DashStyle]::Dash;  Key = 'linear' }
)

$panelW = 540
$panelH = 300
for ($index = 0; $index -lt $data.classes.Count; $index++) {
    $class = $data.classes[$index]
    $column = $index % 2
    $row = [math]::Floor($index / 2)
    $x0 = 100 + ($column * 680)
    $y0 = 120 + ($row * 430)

    $profile = $class.profile
    $subtitle = '{0}  (reach {1} m, light {2} s / heavy {3} s, graze x{4})' -f $class.name, $profile.reach, $profile.lightSwing, $profile.heavySwing, $profile.grazeFraction
    $graphics.DrawString($subtitle, $panelFont, $axisBrush, $x0, ($y0 - 28))
    Draw-Frame $graphics $x0 $y0 $panelW $panelH @(1, 25, 50, 75, 100) @(0, 0.25, 0.5, 0.75, 1.0) 0.0 1.0 'percent' 'Chance' 'Melee skill'

    $firstHit = [double]$class.series[0].hit
    $lastHit = [double]$class.series[99].hit
    foreach ($line in $chanceSeries) {
        $points = New-Object System.Collections.Generic.List[System.Drawing.PointF]
        for ($level = 1; $level -le 100; $level++) {
            $point = $class.series[$level - 1]
            if ($line.Key -eq 'linear') {
                $value = $firstHit + (($lastHit - $firstHit) * (($level - 1) / 99.0))
            } else {
                $value = [double]$point.($line.Key)
            }
            $points.Add((New-Object System.Drawing.PointF([float](Level-X $x0 $panelW $level), [float](Value-Y $y0 $panelH $value 0.0 1.0))))
        }
        $lineWidth = if ($line.Key -eq 'linear') { 1.0 } else { 2.0 }
        Draw-Line $graphics $points $line.Color $lineWidth $line.Style
    }

    Draw-Legend $graphics ($x0 + $panelW + 14) ($y0 + 4) $chanceSeries 22
}

$hitPng = Join-Path $results 'melee-hit-curves.png'
$bitmap.Save($hitPng, [System.Drawing.Imaging.ImageFormat]::Png)
$graphics.Dispose()
$bitmap.Dispose()

# ---------------------------------------------------------------------------
# 2. level-curve.png: XP cost per level (new vs old) and cumulative hits to level.
# ---------------------------------------------------------------------------
$chart = New-Chart
$bitmap = $chart[0]
$graphics = $chart[1]
$graphics.DrawString(
    'Skill XP: approved front-loaded curve vs old 20 + 4(L-1)  -  hits assume 3 XP per confirmed hit',
    $titleFont, $axisBrush, 40, 12)

$leftX = 105
$rightX = 850
$plotY = 140
$plotW = 640
$plotH = 680

$oldMax = 416.0
$graphics.DrawString('XP cost of the next level', $panelFont, $axisBrush, $leftX, ($plotY - 34))
Draw-Frame $graphics $leftX $plotY $plotW $plotH @(1, 25, 50, 75, 100) @(0, 100, 200, 300, 400) 0.0 $oldMax 'number' 'XP' 'Level'

$newCostPoints = New-Object System.Collections.Generic.List[System.Drawing.PointF]
$oldCostPoints = New-Object System.Collections.Generic.List[System.Drawing.PointF]
foreach ($row in $data.levelCurve) {
    $level = [int]$row.level
    $newCostPoints.Add((New-Object System.Drawing.PointF([float](Level-X $leftX $plotW $level), [float](Value-Y $plotY $plotH ([double]$row.newCost) 0.0 $oldMax))))
    $oldCostPoints.Add((New-Object System.Drawing.PointF([float](Level-X $leftX $plotW $level), [float](Value-Y $plotY $plotH ([double]$row.oldCost) 0.0 $oldMax))))
}
Draw-Line $graphics $newCostPoints $damageColor 2.0 ([System.Drawing.Drawing2D.DashStyle]::Solid)
Draw-Line $graphics $oldCostPoints $oldColor 2.0 ([System.Drawing.Drawing2D.DashStyle]::Dash)
$costLegend = @(
    @{ Label = 'New: round(6 + 100*Eased)'; Color = $damageColor; Style = [System.Drawing.Drawing2D.DashStyle]::Solid },
    @{ Label = 'Old: 20 + 4(L-1)';          Color = $oldColor;    Style = [System.Drawing.Drawing2D.DashStyle]::Dash }
)
Draw-Legend $graphics ($leftX + 20) ($plotY + 16) $costLegend 22

$maxOldHits = 0
foreach ($row in $data.levelCurve) {
    if ([int]$row.oldHits -gt $maxOldHits) { $maxOldHits = [int]$row.oldHits }
}
$yMax = [double]$maxOldHits
$graphics.DrawString('Cumulative hits to reach a level (3 XP per hit)', $panelFont, $axisBrush, $rightX, ($plotY - 34))
Draw-Frame $graphics $rightX $plotY $plotW $plotH @(1, 25, 50, 75, 100) @(0, 2000, 4000, 6000) 0.0 $yMax 'number' 'Hits' 'Level'

$newHitPoints = New-Object System.Collections.Generic.List[System.Drawing.PointF]
$oldHitPoints = New-Object System.Collections.Generic.List[System.Drawing.PointF]
foreach ($row in $data.levelCurve) {
    $level = [int]$row.level
    $newHitPoints.Add((New-Object System.Drawing.PointF([float](Level-X $rightX $plotW $level), [float](Value-Y $plotY $plotH ([double]$row.newHits) 0.0 $yMax))))
    $oldHitPoints.Add((New-Object System.Drawing.PointF([float](Level-X $rightX $plotW $level), [float](Value-Y $plotY $plotH ([double]$row.oldHits) 0.0 $yMax))))
}
Draw-Line $graphics $newHitPoints $damageColor 2.0 ([System.Drawing.Drawing2D.DashStyle]::Solid)
Draw-Line $graphics $oldHitPoints $oldColor 2.0 ([System.Drawing.Drawing2D.DashStyle]::Dash)
$hitLegend = @(
    @{ Label = 'New curve'; Color = $damageColor; Style = [System.Drawing.Drawing2D.DashStyle]::Solid },
    @{ Label = 'Old curve'; Color = $oldColor;    Style = [System.Drawing.Drawing2D.DashStyle]::Dash }
)
Draw-Legend $graphics ($rightX + 430) ($plotY + 10) $hitLegend 20

$milestones = @(10, 25, 50, 75, 100)
$offsets = @(-26, -20, 8, 8, -14)
for ($m = 0; $m -lt $milestones.Count; $m++) {
    $level = $milestones[$m]
    $row = $data.levelCurve[$level - 1]
    $px = Level-X $rightX $plotW $level
    $py = Value-Y $plotY $plotH ([double]$row.newHits) 0.0 $yMax
    $graphics.FillEllipse([System.Drawing.Brushes]::White, ($px - 4), ($py - 4), 8, 8)
    $pen = New-Object System.Drawing.Pen($damageColor, 2.0)
    $graphics.DrawEllipse($pen, ($px - 4), ($py - 4), 8, 8)
    $pen.Dispose()
    $label = 'L{0}: {1}' -f $level, $row.newHits
    $graphics.DrawString($label, $axisFont, $axisBrush, ($px + 7), ($py + $offsets[$m]))
}

$levelPng = Join-Path $results 'level-curve.png'
$bitmap.Save($levelPng, [System.Drawing.Imaging.ImageFormat]::Png)
$graphics.Dispose()
$bitmap.Dispose()

# ---------------------------------------------------------------------------
# 3. strength-curves.png: damage, stamina, stagger chance per class and KO duration.
# ---------------------------------------------------------------------------
$chart = New-Chart
$bitmap = $chart[0]
$graphics = $chart[1]
$graphics.DrawString(
    'Strength effects vs Strength skill  -  approved damage ceiling 2.0x, KO 60 / ~139 / 180 s',
    $titleFont, $axisBrush, 40, 12)

$panelW = 540
$panelH = 300
$panels = @(
    @{ Title = 'Melee damage multiplier (lerp 1.0 -> 2.0)'; YMin = 1.0; YMax = 2.0; Ticks = @(1.0, 1.25, 1.5, 1.75, 2.0); Format = 'number'; Label = 'Multiplier'; Key = 'damage'; Color = $damageColor; SeriesLabel = 'Damage x' },
    @{ Title = 'Swing stamina multiplier (1 - 0.25*s)';    YMin = 0.70; YMax = 1.0; Ticks = @(0.70, 0.80, 0.90, 1.00); Format = 'number'; Label = 'Multiplier'; Key = 'stamina'; Color = $staminaColor; SeriesLabel = 'Stamina x' },
    @{ Title = 'Stagger chance per class (base + 0.22*s)'; YMin = 0.0; YMax = 0.65; Ticks = @(0.0, 0.15, 0.30, 0.45, 0.60); Format = 'percent'; Label = 'Chance'; Key = 'stagger'; Color = $null; SeriesLabel = $null },
    @{ Title = 'Knockout duration (60 + 120*Eased)';       YMin = 0.0; YMax = 180.0; Ticks = @(0, 60, 120, 180); Format = 'number'; Label = 'Seconds'; Key = 'koSeconds'; Color = $koColor; SeriesLabel = 'KO s' }
)

for ($index = 0; $index -lt $panels.Count; $index++) {
    $panel = $panels[$index]
    $column = $index % 2
    $row = [math]::Floor($index / 2)
    $x0 = 100 + ($column * 680)
    $y0 = 120 + ($row * 430)

    $graphics.DrawString($panel.Title, $panelFont, $axisBrush, $x0, ($y0 - 28))
    Draw-Frame $graphics $x0 $y0 $panelW $panelH @(1, 25, 50, 75, 100) $panel.Ticks $panel.YMin $panel.YMax $panel.Format $panel.Label 'Strength'

    if ($panel.Key -eq 'stagger') {
        $legend = @()
        for ($c = 0; $c -lt $data.classes.Count; $c++) {
            $class = $data.classes[$c]
            $points = New-Object System.Collections.Generic.List[System.Drawing.PointF]
            foreach ($row2 in $data.strength) {
                $level = [int]$row2.level
                $chance = 0.0
                foreach ($entry in $row2.stagger) {
                    if ($entry.class -eq $class.name) { $chance = [double]$entry.chance }
                }
                $points.Add((New-Object System.Drawing.PointF([float](Level-X $x0 $panelW $level), [float](Value-Y $y0 $panelH $chance $panel.YMin $panel.YMax))))
            }
            Draw-Line $graphics $points $classColors[$c] 2.0 ([System.Drawing.Drawing2D.DashStyle]::Solid)
            $legend += @{ Label = $class.name; Color = $classColors[$c]; Style = [System.Drawing.Drawing2D.DashStyle]::Solid }
        }
        Draw-Legend $graphics ($x0 + $panelW + 14) ($y0 + 4) $legend 22
    } else {
        $points = New-Object System.Collections.Generic.List[System.Drawing.PointF]
        foreach ($row2 in $data.strength) {
            $level = [int]$row2.level
            $value = [double]$row2.($panel.Key)
            $points.Add((New-Object System.Drawing.PointF([float](Level-X $x0 $panelW $level), [float](Value-Y $y0 $panelH $value $panel.YMin $panel.YMax))))
        }
        Draw-Line $graphics $points $panel.Color 2.0 ([System.Drawing.Drawing2D.DashStyle]::Solid)
        $legend = @(@{ Label = $panel.SeriesLabel; Color = $panel.Color; Style = [System.Drawing.Drawing2D.DashStyle]::Solid })
        Draw-Legend $graphics ($x0 + $panelW + 14) ($y0 + 4) $legend 22
    }
}

$strengthPng = Join-Path $results 'strength-curves.png'
$bitmap.Save($strengthPng, [System.Drawing.Imaging.ImageFormat]::Png)
$graphics.Dispose()
$bitmap.Dispose()

# ---------------------------------------------------------------------------
# Publish JSON, PNGs and the human-readable markdown table.
# ---------------------------------------------------------------------------
Copy-Item -Force $jsonPath (Join-Path $artifactDir 'melee-curves.json')
Copy-Item -Force $hitPng (Join-Path $artifactDir 'melee-hit-curves.png')
Copy-Item -Force $levelPng (Join-Path $artifactDir 'level-curve.png')
Copy-Item -Force $strengthPng (Join-Path $artifactDir 'strength-curves.png')

$table = New-Object System.Text.StringBuilder
[void]$table.AppendLine('# Melee P0 tables')
[void]$table.AppendLine()
[void]$table.AppendLine('Generated by `tools/offline-melee/Make-Curves.ps1` from `melee-curves.json` in this same run - no separate simulation.')
[void]$table.AppendLine('Chance curve: `Eased = 1 - (1 - (L-1)/99)^log2(3)`; chance columns assume Strength 1 and defender Agility 1.')
[void]$table.AppendLine()
[void]$table.AppendLine('## Per-class hit / graze / miss')
[void]$table.AppendLine()
[void]$table.AppendLine('| Class | Melee | Hit | Graze | Miss |')
[void]$table.AppendLine('|---|---:|---:|---:|---:|')
foreach ($class in $data.classes) {
    foreach ($row in $class.table) {
        [void]$table.AppendLine(('| {0} | {1} | {2:0.0}% | {3:0.0}% | {4:0.0}% |' -f $class.name, $row.level, ([double]$row.hit * 100), ([double]$row.graze * 100), ([double]$row.miss * 100)))
    }
}

[void]$table.AppendLine()
[void]$table.AppendLine('## XP and hits / kills to level')
[void]$table.AppendLine()
[void]$table.AppendLine('Hits are pure confirmed hits at 3 XP; kills assume the 8 XP hit+kill award (3 + 5). Grazes and kills shorten the real count.')
[void]$table.AppendLine()
[void]$table.AppendLine('| Level | New XP | New hits @3 | New kills @8 | Old XP | Old hits @3 |')
[void]$table.AppendLine('|---:|---:|---:|---:|---:|---:|')
foreach ($level in @(10, 25, 50, 75, 100)) {
    $row = $data.levelCurve[$level - 1]
    $kills = [int][math]::Round(([double]$row.newCumulative / 8.0), [System.MidpointRounding]::AwayFromZero)
    [void]$table.AppendLine(('| {0} | {1} | {2} | {3} | {4} | {5} |' -f $level, $row.newCumulative, $row.newHits, $kills, $row.oldCumulative, $row.oldHits))
}

[void]$table.AppendLine()
[void]$table.AppendLine('## Strength')
[void]$table.AppendLine()
[void]$table.AppendLine('| Strength | Damage x | Stamina x | KO s | Blade stagger | Blunt stagger | Improvised stagger | Unarmed stagger |')
[void]$table.AppendLine('|---:|---:|---:|---:|---:|---:|---:|---:|')
foreach ($level in @(1, 50, 100)) {
    $row = $data.strength[$level - 1]
    $values = @{}
    foreach ($entry in $row.stagger) {
        $values[$entry.class] = ([double]$entry.chance * 100)
    }
    [void]$table.AppendLine(('| {0} | {1:0.00} | {2:0.000} | {3:0.0} | {4:0.0}% | {5:0.0}% | {6:0.0}% | {7:0.0}% |' -f $level, [double]$row.damage, [double]$row.stamina, [double]$row.koSeconds, $values['Blade'], $values['Blunt'], $values['Improvised'], $values['Unarmed']))
}

[void]$table.AppendLine()
[void]$table.AppendLine('## Takedowns')
[void]$table.AppendLine()
[void]$table.AppendLine('| Class | Kind | Noise (m) | Perform (s) | KO s at Str 50 |')
[void]$table.AppendLine('|---|---|---:|---:|---:|')
foreach ($row in $data.takedown) {
    [void]$table.AppendLine(('| {0} | {1} | {2} | {3} | {4} |' -f $row.class, $row.kind, $row.noise, $row.perform, $row.koSecondsAtStrength50))
}
[void]$table.AppendLine()
[void]$table.AppendLine('KO interaction flags (user-approved decision 4): loot = true, tie = false, kill = false.')

$tablePath = Join-Path $results 'hit-table.md'
[System.IO.File]::WriteAllText($tablePath, $table.ToString(), (New-Object System.Text.UTF8Encoding($false)))
Copy-Item -Force $tablePath (Join-Path $artifactDir 'hit-table.md')

Write-Host "Published melee-curves.json + 3 PNGs + hit-table.md to $artifactDir" -ForegroundColor Green
exit 0
