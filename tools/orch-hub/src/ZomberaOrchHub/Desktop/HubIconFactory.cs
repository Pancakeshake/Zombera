using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ZomberaOrchHub.Desktop;

public static class HubIconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(19, 22, 32));
            using var bgPath = RoundedRect(new Rectangle(1, 1, 30, 30), 7);
            g.FillPath(bgBrush, bgPath);

            var hex = new[]
            {
                new PointF(16, 4), new PointF(26, 10), new PointF(26, 22),
                new PointF(16, 28), new PointF(6, 22), new PointF(6, 10)
            };
            using var hexFill = new SolidBrush(Color.FromArgb(64, 139, 92, 246));
            using var hexPen = new Pen(Color.FromArgb(167, 139, 250), 2f) { LineJoin = LineJoin.Round };
            g.FillPolygon(hexFill, hex);
            g.DrawPolygon(hexPen, hex);

            using var linePen = new Pen(Color.FromArgb(238, 241, 248), 1.5f);
            g.DrawLine(linePen, 16, 11, 11, 20);
            g.DrawLine(linePen, 16, 11, 21, 20);
            g.DrawLine(linePen, 11, 20, 21, 20);

            DrawDot(g, 16, 11, 2.5f, Color.FromArgb(196, 181, 253));
            DrawDot(g, 11, 20, 2.5f, Color.FromArgb(52, 211, 153));
            DrawDot(g, 21, 20, 2.5f, Color.FromArgb(245, 158, 11));
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static void DrawDot(Graphics g, float x, float y, float r, Color c)
    {
        using var b = new SolidBrush(c);
        g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
