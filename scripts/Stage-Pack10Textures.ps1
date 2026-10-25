#Requires -Version 5.1
<#
Stage-Pack10Textures.ps1

Derives 2K game textures from the 4K Pack10 source sheets
(Physical-10-Asphalt-Concrete-ConcreteTiles_4K) into a staging folder, ready to copy into
Assets/02_Shared/Textures/Generic/Concrete/.

WHY A SCRIPT AND NOT HAND-COPIED FILES. A hand-staged texture is a fix nobody can reproduce, and
its failure mode is silent: the material points at a file whose import settings nobody recorded.
Re-running this regenerates the whole set from source.

WHAT IT EMITS, per sheet:
    <name>_basecolor_diffuse.jpg   sRGB colour      (q92)
    <name>_normal.png              normal map       (PNG - precision matters, JPEG artifacts here
                                                     show as faceting under UnpackNormalScale)
    <name>_arm.jpg                 AO / Rough / Metal packed R/G/B, JPEG - see the note at the Arm()
                                                     call for why this data map is not PNG

WHY ARM IS COMPOSED. RoadSurfaceCommon.hlsl reads all three channels:
    occlusion = lerp(1.0, arm.r, _Occlusion)
    roughness = lerp(1.0 - _Smoothness, arm.g, 0.85)
    metallic  = arm.b * _MetallicScale
The pack ships AO, roughness and metallic as SEPARATE greyscale maps. Pointing _MaskMap at the
roughness map alone (which is what sidewalk_pavement_drain does, with _MetallicScale = 0 to
compensate) throws the baked AO away. Composing them restores it.

WHY THE MARKED SHEETS ARE CROPPED. asphalt_road_69_93, asphalt_road_69_95 and
dusty_asphalt_road_69_94 each carry a painted yellow centre line and (two of them) a manhole
cover, both in the central band. On a TILED procedural road those features would repeat every
few metres, and the centre line would fight the lane markings RoadSurface already draws from UV1.
Cropping the left 1700x1700 of the 4K sheet - verified clean of both features - turns each into a
usable paving variant instead of a broken road surface. The same crop is applied to EVERY map of
that sheet so albedo, normal and ARM stay registered.
#>
[CmdletBinding()]
param(
    [string]$Source  = 'D:\Condran_Game_Assets\Materials\Pack10\Physical-10-Asphalt-Concrete-ConcreteTiles_4K',
    [string]$Staging = 'A:\Zombera\Temp\pack10-staged',
    [int]$Size       = 2048,
    [int]$MarkedCrop = 1700,
    [int]$SourceSize = 4096
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$code = @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class Pack10Tex
{
    private static Bitmap LoadSquare(string path, int cropX, int cropY, int cropSize, int outSize)
    {
        using (var src = new Bitmap(path))
        {
            var dst = new Bitmap(outSize, outSize, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, outSize, outSize), cropX, cropY, cropSize, cropSize, GraphicsUnit.Pixel);
            }
            return dst;
        }
    }

    public static void Simple(string src, string dst, int cropX, int cropY, int cropSize, int outSize, int quality)
    {
        using (var b = LoadSquare(src, cropX, cropY, cropSize, outSize)) Save(b, dst, quality);
    }

    // R = AO, G = roughness, B = metallic. 32bppArgb is laid out B,G,R,A in memory.
    public static void Arm(string aoPath, string roughPath, string metalPath, string dst,
                           int cropX, int cropY, int cropSize, int outSize, int quality)
    {
        using (var ao = LoadSquare(aoPath, cropX, cropY, cropSize, outSize))
        using (var rg = LoadSquare(roughPath, cropX, cropY, cropSize, outSize))
        using (var mt = LoadSquare(metalPath, cropX, cropY, cropSize, outSize))
        using (var outBmp = new Bitmap(outSize, outSize, PixelFormat.Format32bppArgb))
        {
            var rect = new Rectangle(0, 0, outSize, outSize);
            var da = ao.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var dr = rg.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var dm = mt.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var dd = outBmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int bytes = Math.Abs(da.Stride) * outSize;
                var ba = new byte[bytes]; var br = new byte[bytes];
                var bm = new byte[bytes]; var bd = new byte[bytes];
                Marshal.Copy(da.Scan0, ba, 0, bytes);
                Marshal.Copy(dr.Scan0, br, 0, bytes);
                Marshal.Copy(dm.Scan0, bm, 0, bytes);
                for (int i = 0; i < bytes; i += 4)
                {
                    bd[i]     = bm[i + 2];
                    bd[i + 1] = br[i + 2];
                    bd[i + 2] = ba[i + 2];
                    bd[i + 3] = 255;
                }
                Marshal.Copy(bd, 0, dd.Scan0, bytes);
            }
            finally
            {
                ao.UnlockBits(da); rg.UnlockBits(dr); mt.UnlockBits(dm); outBmp.UnlockBits(dd);
            }
            Save(outBmp, dst, quality);
        }
    }

    private static void Save(Bitmap b, string path, int quality)
    {
        var dir = System.IO.Path.GetDirectoryName(path);
        if (!String.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
            System.IO.Directory.CreateDirectory(dir);

        if (path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
        {
            ImageCodecInfo jpg = null;
            foreach (var e in ImageCodecInfo.GetImageEncoders())
                if (e.FormatID == ImageFormat.Jpeg.Guid) { jpg = e; break; }
            using (var ps = new EncoderParameters(1))
            {
                ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                b.Save(path, jpg, ps);
            }
            return;
        }
        b.Save(path, ImageFormat.Png);
    }
}
'@

Add-Type -TypeDefinition $code -ReferencedAssemblies 'System.Drawing'

# sheet name -> crop size. 0 means use the whole sheet.
$sheets = [ordered]@{
    'rough_asphalt_66_41'           = 0
    'rough_asphalt_66_43'           = 0
    'rough_asphalt_66_44'           = 0
    'cracked_asphalt_66_42'         = 0
    'asphalt_road_69_93'            = $MarkedCrop
    'asphalt_road_69_95'            = $MarkedCrop
    'dusty_asphalt_road_69_94'      = $MarkedCrop
    'sidewalk_with_draining_69_96'  = 0
    'dusty_sidewalk_with_draining_69_97' = 0
}

# The staging tree is what a consumer copies, so it must hold this run's output and nothing else. A
# sheet whose source folder is missing used to be a warning plus `continue`: its folder survived from
# an earlier run, the printed size was measured over that stale folder, and the grand total was still
# reported. So empty the tree first, and refuse to finish a run that cannot produce every sheet.
if (Test-Path $Staging) {
    $stagingRoot = (Resolve-Path -LiteralPath $Staging).ProviderPath
    if ($stagingRoot -eq [System.IO.Path]::GetPathRoot($stagingRoot)) {
        throw "refusing to clear a drive root: $stagingRoot"
    }
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force
}

$total = 0L
foreach ($name in $sheets.Keys) {
    $srcDir = Join-Path $Source "${name}_4K"
    if (-not (Test-Path $srcDir)) { throw "missing source folder: $srcDir" }

    $cropSize = $sheets[$name]
    if ($cropSize -le 0) { $cropSize = $SourceSize }
    $outDir = Join-Path $Staging $name

    $base  = Join-Path $srcDir "${name}_basecolor_diffuse.png"
    $nrm   = Join-Path $srcDir "${name}_normal.png"
    $ao    = Join-Path $srcDir "${name}_ao.png"
    $rough = Join-Path $srcDir "${name}_roughness.png"
    $metal = Join-Path $srcDir "${name}_metallic.png"

    foreach ($f in @($base, $nrm, $ao, $rough, $metal)) {
        if (-not (Test-Path $f)) { throw "missing source map: $f" }
    }

    [Pack10Tex]::Simple($base, (Join-Path $outDir "${name}_basecolor_diffuse.jpg"), 0, 0, $cropSize, $Size, 92)
    [Pack10Tex]::Simple($nrm,  (Join-Path $outDir "${name}_normal.png"),              0, 0, $cropSize, $Size, 100)
    # ARM as JPEG at q95, matching this project's own road convention (asphalt_02_arm_2k.jpg is
    # 1.24 MB). As a PNG the same map is ~8.8 MB, so this saves ~65 MB across the set for artifacts
    # that do not show on a road's roughness or occlusion.
    [Pack10Tex]::Arm($ao, $rough, $metal, (Join-Path $outDir "${name}_arm.jpg"),      0, 0, $cropSize, $Size, 95)

    $bytes = (Get-ChildItem $outDir -File | Measure-Object Length -Sum).Sum
    $total += $bytes
    $tag = if ($sheets[$name] -gt 0) { "  (cropped ${cropSize}px, markings removed)" } else { "" }
    Write-Host ("{0,-38} {1,7:N1} MB{2}" -f $name, ($bytes / 1MB), $tag)
}

Write-Host ("`ntotal staged: {0:N1} MB -> {1}" -f ($total / 1MB), $Staging)
