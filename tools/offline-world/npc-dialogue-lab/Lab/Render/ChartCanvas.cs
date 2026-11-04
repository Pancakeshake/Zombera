// Small chart surface over the sandbox Raster: text, lines, bars, axes and legends for the static PNGs.
using System;
using System.Globalization;
using Zombera.NpcDialogueLab.Render;

namespace Zombera.NpcDialogueLab.Lab.Render
{
    public readonly struct PlotArea
    {
        public PlotArea(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public int X { get; }
        public int Y { get; }
        public int Width { get; }
        public int Height { get; }

        public int MapY(double value, double min, double max)
        {
            double t = (value - min) / (max - min);
            return Y + Height - (int)Math.Round(t * Height);
        }

        public int MapX(double value, double min, double max)
        {
            double t = (value - min) / (max - min);
            return X + (int)Math.Round(t * Width);
        }
    }

    public sealed class ChartCanvas
    {
        public static readonly Rgb Background = new Rgb(16, 18, 24);
        public static readonly Rgb Panel = new Rgb(24, 27, 35);
        public static readonly Rgb Axis = new Rgb(110, 118, 132);
        public static readonly Rgb TextColor = new Rgb(232, 236, 242);
        public static readonly Rgb Muted = new Rgb(150, 158, 172);
        public static readonly Rgb Good = new Rgb(96, 200, 120);
        public static readonly Rgb Warn = new Rgb(232, 168, 72);
        public static readonly Rgb Bad = new Rgb(224, 96, 96);

        public static readonly Rgb[] Series =
        {
            new Rgb(92, 172, 240),
            new Rgb(240, 168, 80),
            new Rgb(112, 208, 128),
            new Rgb(220, 112, 200),
            new Rgb(190, 196, 120)
        };

        private readonly Raster _raster;

        public ChartCanvas(int width, int height)
        {
            _raster = new Raster(width, height, Background);
        }

        public void Text(int x, int y, string text, int scale, Rgb color)
        {
            PixelFont.Draw(_raster, x, y, text, scale, color);
        }

        public void RightText(int right, int y, string text, int scale, Rgb color)
        {
            PixelFont.Draw(_raster, right - PixelFont.Measure(text, scale), y, text, scale, color);
        }

        public void CenteredText(int centerX, int y, string text, int scale, Rgb color)
        {
            PixelFont.Draw(_raster, centerX - PixelFont.Measure(text, scale) / 2, y, text, scale, color);
        }

        public void Line(int x0, int y0, int x1, int y1, Rgb color, int thickness = 1)
        {
            _raster.Line(x0, y0, x1, y1, color, thickness);
        }

        public void Rect(int x, int y, int width, int height, Rgb color)
        {
            for (int row = 0; row < height; row++)
            {
                for (int column = 0; column < width; column++)
                {
                    _raster.SetPixel(x + column, y + row, color);
                }
            }
        }

        public void DashedHorizontal(int x0, int x1, int y, Rgb color)
        {
            const int Dash = 10;
            const int Gap = 7;
            for (int x = x0; x < x1; x += Dash + Gap)
            {
                Line(x, y, Math.Min(x + Dash, x1), y, color);
            }
        }

        public void DashedVertical(int x, int y0, int y1, Rgb color)
        {
            const int Dash = 10;
            const int Gap = 7;
            for (int y = y0; y < y1; y += Dash + Gap)
            {
                Line(x, y, x, Math.Min(y + Dash, y1), color);
            }
        }

        public void Frame(PlotArea plot)
        {
            Line(plot.X, plot.Y, plot.X, plot.Y + plot.Height, Axis);
            Line(plot.X, plot.Y + plot.Height, plot.X + plot.Width, plot.Y + plot.Height, Axis);
            Line(plot.X, plot.Y, plot.X + plot.Width, plot.Y, Panel);
            Line(plot.X + plot.Width, plot.Y, plot.X + plot.Width, plot.Y + plot.Height, Panel);
        }

        public void YAxis(PlotArea plot, double min, double max, int tickCount)
        {
            for (int i = 0; i <= tickCount; i++)
            {
                double value = min + (max - min) * i / tickCount;
                int y = plot.MapY(value, min, max);
                if (i > 0 && i < tickCount)
                {
                    Line(plot.X, y, plot.X + plot.Width, y, new Rgb(40, 44, 54));
                }

                RightText(plot.X - 8, y - 3, FormatTick(value), 2, Muted);
            }
        }

        public void XAxis(PlotArea plot, double min, double max, int tickCount)
        {
            for (int i = 0; i <= tickCount; i++)
            {
                double value = min + (max - min) * i / tickCount;
                int x = plot.MapX(value, min, max);
                Line(x, plot.Y + plot.Height, x, plot.Y + plot.Height + 5, Axis);
                CenteredText(x, plot.Y + plot.Height + 12, FormatTick(value), 2, Muted);
            }
        }

        public void Legend(int x, int y, string[] labels, Rgb[] colors, int scale)
        {
            int rowHeight = PixelFont.GlyphHeight * scale + 10;
            for (int i = 0; i < labels.Length; i++)
            {
                int rowY = y + i * rowHeight;
                Line(x, rowY + 4, x + 22, rowY + 4, colors[i], 3);
                Text(x + 30, rowY, labels[i], scale, TextColor);
            }
        }

        public void Save(string path)
        {
            _raster.SavePng(path);
        }

        public static string FormatTick(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
