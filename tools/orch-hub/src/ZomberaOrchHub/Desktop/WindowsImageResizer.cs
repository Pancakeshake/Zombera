using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ZomberaOrchHub.Desktop;

public static class WindowsImageResizer
{
    private static readonly ImageCodecInfo? JpegCodec = ImageCodecInfo.GetImageDecoders()
        .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);

    public static bool TryResizeToJpeg(string sourcePath, string destPath, int maxEdgePx, int jpegQuality)
    {
        if (JpegCodec is null || !File.Exists(sourcePath)) return false;
        var tmpPath = destPath + "." + Environment.CurrentManagedThreadId + ".tmp";
        try
        {
            using var src = Image.FromFile(sourcePath);
            int sw = Math.Max(1, src.Width);
            int sh = Math.Max(1, src.Height);
            double scale = Math.Min(1.0, (double)maxEdgePx / Math.Max(sw, sh));
            int tw = Math.Max(1, (int)Math.Round(sw * scale));
            int th = Math.Max(1, (int)Math.Round(sh * scale));

            using var bmp = new Bitmap(tw, th, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(14, 18, 26));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(src, 0, 0, tw, th);
            }

            using var encParams = new EncoderParameters(1);
            encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, Math.Clamp(jpegQuality, 45, 95));
            bmp.Save(tmpPath, JpegCodec, encParams);
            File.Move(tmpPath, destPath, overwrite: true);
            return true;
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            return false;
        }
    }
}
