<#
.SYNOPSIS
  Parallel Red/Amber/Cyan bounding-box annotator for Godot QA screenshots (EXP-002 / EXP-018).
  Compiles a cached tiny System.Drawing Parallel.ForEach helper DLL once into %TEMP% so
  subsequent runs annotate all 8x 2560x1440 PNGs in parallel across CPU cores (~4x faster).
  Windows PowerShell 5.1 compatible.
#>
param(
    [Parameter(Mandatory = $true)][string]$RoundDir
)

$ErrorActionPreference = 'Stop'
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$critiquePath = Join-Path $RoundDir 'critique.json'
if (-not (Test-Path -LiteralPath $critiquePath)) { throw "Missing critique.json in $RoundDir" }

Add-Type -AssemblyName System.Drawing
$c = Get-Content -LiteralPath $critiquePath -Raw -Encoding UTF8 | ConvertFrom-Json
$outDir = Join-Path $RoundDir 'annotated'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$cacheDir = Join-Path $env:LOCALAPPDATA 'Temp\zombera-annotator'
New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
$helperDll = Join-Path $cacheDir 'zombera-godot-annotator-v1.dll'
if (-not ([System.Management.Automation.PSTypeName]'ZomberaAnnotator').Type) {
    if (Test-Path -LiteralPath $helperDll) {
        try { Add-Type -Path $helperDll } catch { Remove-Item -LiteralPath $helperDll -Force -ErrorAction SilentlyContinue }
    }
    if (-not ([System.Management.Automation.PSTypeName]'ZomberaAnnotator').Type) {
        $cs = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Threading.Tasks;

public sealed class ZomberaDefectBox {
    public int Id; public string Severity; public string Lane; public string Title;
    public int X1; public int Y1; public int X2; public int Y2; public bool HasBox;
}
public sealed class ZomberaShotJob {
    public string SrcPath; public string DstPath; public int ShotScore; public int OverallScore;
    public ZomberaDefectBox[] Defects;
}
public static class ZomberaAnnotator {
    public static int RenderAll(ZomberaShotJob[] jobs) {
        int done = 0;
        Parallel.ForEach(jobs, job => {
            RenderOne(job);
            System.Threading.Interlocked.Increment(ref done);
        });
        return done;
    }
    private static void RenderOne(ZomberaShotJob job) {
        using (var src = Image.FromFile(job.SrcPath))
        using (var bmp = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bmp))
        using (var fontBadge = new Font("Segoe UI", 14f, FontStyle.Bold))
        using (var fontScore = new Font("Segoe UI", 16f, FontStyle.Bold))
        using (var fontLeg = new Font("Segoe UI", 11f, FontStyle.Regular))
        using (var darkBrush = new SolidBrush(Color.FromArgb(225, 14, 13, 16)))
        using (var crimsonPen = new Pen(Color.FromArgb(245, 217, 43, 58), 2f)) {
            int w = bmp.Width, h = bmp.Height;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImageUnscaled(src, 0, 0);
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;

            var legend = new List<string>();
            foreach (var d in job.Defects) {
                Color col = d.Severity == "critical" ? Color.FromArgb(245, 224, 42, 58)
                    : (d.Severity == "major" ? Color.FromArgb(240, 240, 165, 35) : Color.FromArgb(230, 72, 198, 238));
                if (d.HasBox) {
                    int x1 = (int)(Math.Min(1000, Math.Max(0, d.X1)) * w / 1000.0);
                    int y1 = (int)(Math.Min(1000, Math.Max(0, d.Y1)) * h / 1000.0);
                    int x2 = (int)(Math.Min(1000, Math.Max(0, d.X2)) * w / 1000.0);
                    int y2 = (int)(Math.Min(1000, Math.Max(0, d.Y2)) * h / 1000.0);
                    int rw = Math.Max(18, x2 - x1), rh = Math.Max(18, y2 - y1);
                    using (var pen = new Pen(col, 4f)) g.DrawRectangle(pen, x1, y1, rw, rh);
                    string tag = "#" + d.Id + " [" + d.Lane + "]";
                    SizeF sz = g.MeasureString(tag, fontBadge);
                    int by = Math.Max(4, y1 - (int)sz.Height - 4);
                    using (var bg = new SolidBrush(col)) g.FillRectangle(bg, x1, by, (int)sz.Width + 10, (int)sz.Height + 4);
                    g.DrawString(tag, fontBadge, Brushes.White, x1 + 5, by + 2);
                }
                legend.Add("#" + d.Id + " [" + (d.Severity ?? "").ToUpperInvariant() + " / " + d.Lane + "] " + d.Title);
            }

            string pill = "SCORE " + job.ShotScore + "/100  |  ROUND " + job.OverallScore + "/100  |  " + job.Defects.Length + " DEFECTS";
            SizeF ps = g.MeasureString(pill, fontScore);
            int px = w - (int)ps.Width - 36, py = 16;
            g.FillRectangle(darkBrush, px, py, (int)ps.Width + 20, (int)ps.Height + 12);
            g.DrawRectangle(crimsonPen, px, py, (int)ps.Width + 20, (int)ps.Height + 12);
            g.DrawString(pill, fontScore, Brushes.White, px + 10, py + 6);

            if (legend.Count > 0) {
                int lh = 22 * legend.Count + 14, ly = h - lh;
                g.FillRectangle(darkBrush, 0, ly, w, lh);
                for (int i = 0; i < legend.Count; i++) g.DrawString(legend[i], fontLeg, Brushes.Gainsboro, 16, ly + 7 + i * 22);
            }
            bmp.Save(job.DstPath, ImageFormat.Png);
        }
    }
}
'@
        $tmpDll = Join-Path $cacheDir ("zombera-annotator-" + [Guid]::NewGuid().ToString('N').Substring(0, 8) + ".dll")
        $prevTemp = $env:TEMP; $prevTmp = $env:TMP
        try {
            $env:TEMP = $cacheDir; $env:TMP = $cacheDir
            Add-Type -TypeDefinition $cs -ReferencedAssemblies @('System.Drawing.dll') -OutputAssembly $tmpDll -ErrorAction Stop
        } finally {
            $env:TEMP = $prevTemp; $env:TMP = $prevTmp
        }
        try { if (-not (Test-Path -LiteralPath $helperDll)) { Copy-Item -LiteralPath $tmpDll -Destination $helperDll -Force -ErrorAction SilentlyContinue } } catch {}
        $loadDll = if (Test-Path -LiteralPath $helperDll) { $helperDll } else { $tmpDll }
        Add-Type -Path $loadDll
        Remove-Item -LiteralPath $tmpDll -Force -ErrorAction SilentlyContinue
    }
}

$defects = @($c.defects)
$byImage = @{}
foreach ($d in $defects) {
    if (-not $byImage.ContainsKey($d.image)) { $byImage[$d.image] = New-Object System.Collections.ArrayList }
    $bb = @($d.bboxNorm1000)
    $box = New-Object ZomberaDefectBox
    $box.Id = [int]$d.id; $box.Severity = [string]$d.severity; $box.Lane = [string]$d.lane; $box.Title = [string]$d.title
    if ($bb.Count -eq 4) { $box.HasBox = $true; $box.X1 = [int]$bb[0]; $box.Y1 = [int]$bb[1]; $box.X2 = [int]$bb[2]; $box.Y2 = [int]$bb[3] }
    [void]$byImage[$d.image].Add($box)
}

$scoreByImage = @{}
foreach ($s in @($c.shotScores)) { $scoreByImage[[string]$s.image] = [int]$s.score }

$images = @(Get-ChildItem -LiteralPath $RoundDir -Filter '*.png' -File | Sort-Object Name)
$jobList = New-Object 'System.Collections.Generic.List[ZomberaShotJob]'
foreach ($imgFile in $images) {
    $j = New-Object ZomberaShotJob
    $j.SrcPath = $imgFile.FullName
    $j.DstPath = Join-Path $outDir $imgFile.Name
    $j.ShotScore = if ($scoreByImage.ContainsKey($imgFile.Name)) { $scoreByImage[$imgFile.Name] } else { [int]$c.overallScore }
    $j.OverallScore = [int]$c.overallScore
    $arr = if ($byImage.ContainsKey($imgFile.Name)) { [ZomberaDefectBox[]]$byImage[$imgFile.Name].ToArray([ZomberaDefectBox]) } else { New-Object ZomberaDefectBox[] 0 }
    $j.Defects = $arr
    $jobList.Add($j)
}

$generated = [ZomberaAnnotator]::RenderAll($jobList.ToArray())
$sw.Stop()
[ordered]@{ ok = $true; annotatedDir = $outDir; imagesAnnotated = $generated; defectsPlotted = $defects.Count; elapsedMs = [int]$sw.ElapsedMilliseconds } | ConvertTo-Json -Compress
