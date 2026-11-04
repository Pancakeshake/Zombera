// Minimal SVG writer for the lab: 10 m-style grid, three coloured polylines and a legend.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.DrivingLab
{
    internal sealed class SvgSeries
    {
        public SvgSeries(string label, string color, List<TracePoint> points)
        {
            Label = label;
            Color = color;
            Points = points;
        }

        public string Label { get; }

        public string Color { get; }

        public List<TracePoint> Points { get; }
    }

    internal static class SvgWriter
    {
        private const int Width = 960;
        private const int Height = 660;
        private const double PlotLeft = 80.0;
        private const double PlotTop = 60.0;
        private const double PlotWidth = 760.0;
        private const double PlotHeight = 500.0;

        public static void Write(
            string path,
            string title,
            string xLabel,
            string yLabel,
            IReadOnlyList<SvgSeries> series,
            bool equalAspect)
        {
            var bounds = ComputeBounds(series);
            var step = ChooseStep(Math.Max(bounds.MaxX - bounds.MinX, bounds.MaxY - bounds.MinY));
            var builder = new StringBuilder(16384);
            builder.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"960\" height=\"660\" viewBox=\"0 0 960 660\">");
            builder.AppendLine("<rect width=\"960\" height=\"660\" fill=\"#ffffff\"/>");
            AppendText(builder, 480, 30, title, 18, "middle", "#202020", true);
            builder.AppendLine(
                "<rect x=\"80\" y=\"60\" width=\"760\" height=\"500\" fill=\"#fbfbfb\" stroke=\"#c8c8c8\"/>");

            var map = BuildMap(bounds, equalAspect);
            if (equalAspect)
            {
                AppendGrid(builder, bounds, map, step, step);
            }
            else
            {
                AppendGrid(builder, bounds, map, step, ChooseStep(bounds.MaxY - bounds.MinY));
            }

            foreach (var item in series)
            {
                AppendPolyline(builder, item, map);
            }

            AppendText(builder, 460, 596, xLabel, 13, "middle", "#404040", false);
            builder.Append("<text x=\"22\" y=\"310\" font-family=\"Segoe UI, Arial, sans-serif\" font-size=\"13\" ");
            builder.Append("fill=\"#404040\" text-anchor=\"middle\" transform=\"rotate(-90 22 310)\">");
            builder.Append(Escape(yLabel));
            builder.AppendLine("</text>");
            AppendLegend(builder, series);
            builder.AppendLine("</svg>");
            File.WriteAllText(path, builder.ToString());
        }

        private static void AppendGrid(
            StringBuilder builder,
            Bounds bounds,
            Map map,
            double xStep,
            double yStep)
        {
            AppendGridLines(builder, bounds.MinX, bounds.MaxX, xStep, map, true);
            AppendGridLines(builder, bounds.MinY, bounds.MaxY, yStep, map, false);
        }

        private static void AppendGridLines(
            StringBuilder builder,
            double min,
            double max,
            double step,
            Map map,
            bool vertical)
        {
            if (step <= 0.0)
            {
                return;
            }

            var first = Math.Ceiling(min / step) * step;
            for (var value = first; value <= max && value - first <= step * 60.0; value += step)
            {
                if (vertical)
                {
                    var x = map.Px(value);
                    builder.Append("<line x1=\"").Append(Fmt(x)).Append("\" y1=\"").Append(Fmt(PlotTop));
                    builder.Append("\" x2=\"").Append(Fmt(x)).Append("\" y2=\"").Append(Fmt(PlotTop + PlotHeight));
                    builder.AppendLine("\" stroke=\"#e2e2e2\" stroke-width=\"1\"/>");
                    AppendText(builder, x, PlotTop + PlotHeight + 18, Fmt(value), 11, "middle", "#606060", false);
                }
                else
                {
                    var y = map.Py(value);
                    builder.Append("<line x1=\"").Append(Fmt(PlotLeft)).Append("\" y1=\"").Append(Fmt(y));
                    builder.Append("\" x2=\"").Append(Fmt(PlotLeft + PlotWidth)).Append("\" y2=\"").Append(Fmt(y));
                    builder.AppendLine("\" stroke=\"#e2e2e2\" stroke-width=\"1\"/>");
                    AppendText(builder, PlotLeft - 8, y + 4, Fmt(value), 11, "end", "#606060", false);
                }
            }
        }

        private static void AppendPolyline(StringBuilder builder, SvgSeries series, Map map)
        {
            if (series.Points.Count == 0)
            {
                return;
            }

            builder.Append("<polyline fill=\"none\" stroke=\"").Append(series.Color);
            builder.Append("\" stroke-width=\"1.8\" stroke-linejoin=\"round\" stroke-linecap=\"round\" points=\"");
            foreach (var point in series.Points)
            {
                builder.Append(Fmt(map.Px(point.X))).Append(',').Append(Fmt(map.Py(point.Y))).Append(' ');
            }

            builder.AppendLine("\"/>");
        }

        private static void AppendLegend(StringBuilder builder, IReadOnlyList<SvgSeries> series)
        {
            const double startX = 240.0;
            const double rowY = 638.0;
            for (var i = 0; i < series.Count; i++)
            {
                var x = startX + (i * 160.0);
                builder.Append("<line x1=\"").Append(Fmt(x)).Append("\" y1=\"").Append(Fmt(rowY - 4.0));
                builder.Append("\" x2=\"").Append(Fmt(x + 26.0)).Append("\" y2=\"").Append(Fmt(rowY - 4.0));
                builder.Append("\" stroke=\"").Append(series[i].Color).AppendLine("\" stroke-width=\"3\"/>");
                AppendText(builder, x + 32.0, rowY, series[i].Label, 13, "start", "#303030", false);
            }
        }

        private static void AppendText(
            StringBuilder builder,
            double x,
            double y,
            string text,
            int size,
            string anchor,
            string color,
            bool bold)
        {
            builder.Append("<text x=\"").Append(Fmt(x)).Append("\" y=\"").Append(Fmt(y));
            builder.Append("\" font-family=\"Segoe UI, Arial, sans-serif\" font-size=\"").Append(size);
            builder.Append("\" fill=\"").Append(color).Append("\" text-anchor=\"").Append(anchor).Append('"');
            if (bold)
            {
                builder.Append(" font-weight=\"600\"");
            }

            builder.Append('>').Append(Escape(text)).AppendLine("</text>");
        }

        private static Map BuildMap(Bounds bounds, bool equalAspect)
        {
            if (!equalAspect)
            {
                return new Map(bounds, 0.0);
            }

            var scale = Math.Min(PlotWidth / (bounds.MaxX - bounds.MinX), PlotHeight / (bounds.MaxY - bounds.MinY));
            return new Map(bounds, scale);
        }

        private static Bounds ComputeBounds(IReadOnlyList<SvgSeries> series)
        {
            var minX = double.MaxValue;
            var maxX = double.MinValue;
            var minY = double.MaxValue;
            var maxY = double.MinValue;
            foreach (var item in series)
            {
                foreach (var point in item.Points)
                {
                    minX = Math.Min(minX, point.X);
                    maxX = Math.Max(maxX, point.X);
                    minY = Math.Min(minY, point.Y);
                    maxY = Math.Max(maxY, point.Y);
                }
            }

            if (minX > maxX)
            {
                minX = 0.0;
                maxX = 1.0;
                minY = 0.0;
                maxY = 1.0;
            }

            var rangeX = Math.Max(maxX - minX, 1.0);
            var rangeY = Math.Max(maxY - minY, 1.0);
            var padX = Math.Max(rangeX * 0.06, 1.0);
            var padY = Math.Max(rangeY * 0.06, 1.0);
            return new Bounds(minX - padX, maxX + padX, minY - padY, maxY + padY);
        }

        private static double ChooseStep(double range)
        {
            var step = 10.0;
            while (range / step > 12.0)
            {
                step *= 10.0;
            }

            return step;
        }

        private static string Fmt(double value)
        {
            if (value == 0.0)
            {
                return "0";
            }

            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string Escape(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private readonly struct Bounds
        {
            public Bounds(double minX, double maxX, double minY, double maxY)
            {
                MinX = minX;
                MaxX = maxX;
                MinY = minY;
                MaxY = maxY;
            }

            public double MinX { get; }

            public double MaxX { get; }

            public double MinY { get; }

            public double MaxY { get; }
        }

        private readonly struct Map
        {
            private readonly Bounds _bounds;
            private readonly double _scale;
            private readonly double _offsetX;
            private readonly double _offsetY;

            public Map(Bounds bounds, double scale)
            {
                _bounds = bounds;
                _scale = scale;
                if (scale <= 0.0)
                {
                    _offsetX = 0.0;
                    _offsetY = 0.0;
                    return;
                }

                _offsetX = (PlotWidth - ((bounds.MaxX - bounds.MinX) * scale)) * 0.5;
                _offsetY = (PlotHeight - ((bounds.MaxY - bounds.MinY) * scale)) * 0.5;
            }

            public double Px(double x)
            {
                if (_scale > 0.0)
                {
                    return PlotLeft + _offsetX + ((x - _bounds.MinX) * _scale);
                }

                return PlotLeft + (((x - _bounds.MinX) / (_bounds.MaxX - _bounds.MinX)) * PlotWidth);
            }

            public double Py(double y)
            {
                if (_scale > 0.0)
                {
                    return PlotTop + _offsetY + ((_bounds.MaxY - y) * _scale);
                }

                return PlotTop + PlotHeight - (((y - _bounds.MinY) / (_bounds.MaxY - _bounds.MinY)) * PlotHeight);
            }
        }
    }
}
