using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Sandbox.Render;

namespace Zombera.BuildingGenLab
{
    /// <summary>
    ///     One PNG per building: levels side by side, 36 px per cell, Z up with row 0 at the bottom and
    ///     the front wall at the bottom. Rooms use the generator's real colour table.
    /// </summary>
    /// <remarks>Painting lives in <c>PlanRenderer.Drawing.cs</c>; this file owns layout and the public API.</remarks>
    public static partial class PlanRenderer
    {
        public const int DefaultCellPixels = 36;
        private const int LevelsPerRow = 4;
        private const int MaxRowCells = 32;
        private const int Gap = 14;
        private const int Margin = 12;
        private const int HeaderTop = 8;
        private const int LineHeight = 9;

        public static readonly Rgb White = new(255, 255, 255);
        public static readonly Rgb Ink = new(32, 32, 40);
        public static readonly Rgb Green = new(20, 150, 70);
        public static readonly Rgb Blue = new(60, 120, 220);
        public static readonly Rgb Orange = new(230, 140, 30);
        public static readonly Rgb Magenta = new(220, 30, 190);
        public static readonly Rgb Red = new(200, 20, 20);
        public static readonly Rgb Grey = new(210, 210, 210);
        public static readonly Rgb HatchGrey = new(170, 170, 175);

        public static void Save(PlanView plan, IReadOnlyList<Violation> violations, string path,
            int cellPixels = DefaultCellPixels)
        {
            var raster = Render(plan, violations, cellPixels);
            raster.SavePng(path);
        }

        public static Raster Render(PlanView plan, IReadOnlyList<Violation> violations,
            int cellPixels = DefaultCellPixels)
        {
            cellPixels = cellPixels < 3 ? 3 : cellPixels;
            var layout = Layout(plan, cellPixels);
            var header = HeaderLines(plan, violations, Math.Max(layout.Width, 240));
            var headerHeight = HeaderTop + header.Count * LineHeight + 6;
            var width = Math.Max(layout.Width, Measure(header));
            var height = headerHeight + layout.Height + Margin;
            var raster = new Raster(width, height, White);

            for (var i = 0; i < header.Count; i++)
                BitmapFont.Draw(raster, Margin, HeaderTop + i * LineHeight, header[i], Ink, 1);

            foreach (var box in layout.Boxes)
                DrawLevel(raster, plan,
                    new LevelBox(box.Level, box.Left, box.Top + headerHeight, box.CellPixels), violations);
            return raster;
        }

        private static int Measure(List<string> lines)
        {
            var width = 0;
            foreach (var line in lines)
                width = Math.Max(width, BitmapFont.Measure(line, 1) + 2 * Margin);
            return width;
        }

        private sealed class LayoutResult
        {
            public readonly List<LevelBox> Boxes = new();
            public int Width;
            public int Height;
        }

        private static LayoutResult Layout(PlanView plan, int cellPixels)
        {
            var result = new LayoutResult();
            var rowWidth = 0;
            var rowHeight = 0;
            var x = Margin;
            var y = 0;
            var inRow = 0;
            var maxRowWidth = MaxRowCells * cellPixels + 3 * Gap + Margin;
            foreach (var level in plan.Levels)
            {
                var widthPx = level.Width * cellPixels;
                if (inRow > 0 && x + widthPx > maxRowWidth)
                    NextRow(result, ref x, ref y, ref rowWidth, ref rowHeight, ref inRow);

                var box = new LevelBox(level, x, y, cellPixels);
                result.Boxes.Add(box);
                rowWidth = x + box.WidthPx + Gap;
                rowHeight = Math.Max(rowHeight, box.HeightPx);
                x += box.WidthPx + Gap;
                inRow++;
                if (inRow < LevelsPerRow)
                    continue;
                NextRow(result, ref x, ref y, ref rowWidth, ref rowHeight, ref inRow);
            }

            if (inRow > 0)
            {
                result.Width = Math.Max(result.Width, rowWidth);
                result.Height += rowHeight + Gap;
            }

            result.Width = Math.Max(result.Width, 240);
            return result;
        }

        private static void NextRow(LayoutResult result, ref int x, ref int y, ref int rowWidth,
            ref int rowHeight, ref int inRow)
        {
            result.Width = Math.Max(result.Width, rowWidth);
            result.Height += rowHeight + Gap;
            x = Margin;
            y = result.Height;
            rowWidth = 0;
            rowHeight = 0;
            inRow = 0;
        }

        private static List<string> HeaderLines(PlanView plan, IReadOnlyList<Violation> violations, int width)
        {
            var failed = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var violation in violations)
                if (seen.Add(violation.Rule))
                    failed.Add(violation.Rule);
            failed.Sort(StringComparer.Ordinal);

            var lines = new List<string>();
            var max = Math.Max(40, (width - 2 * Margin) / BitmapFont.Advance);
            var head = "LABEL " + (plan.Label ?? string.Empty).Replace('\n', ' ') + "  FLOORS " + plan.FloorCount;
            foreach (var chunk in Wrap(head, max))
                lines.Add(chunk);
            if (failed.Count == 0)
            {
                lines.Add("NO FAILED RULES");
                return lines;
            }

            var text = "FAILED " + string.Join(" ", failed);
            foreach (var chunk in Wrap(text, max))
                lines.Add(chunk);
            return lines;
        }

        private static IEnumerable<string> Wrap(string text, int maxChars)
        {
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var line = string.Empty;
            foreach (var word in words)
            {
                if (line.Length == 0)
                {
                    line = word;
                    continue;
                }

                if (line.Length + 1 + word.Length <= maxChars)
                {
                    line += " " + word;
                    continue;
                }

                yield return line;
                line = word;
            }

            if (line.Length > 0)
                yield return line;
        }

        public static string SafeLabel(string label)
        {
            if (string.IsNullOrEmpty(label))
                return "unnamed";
            var invalid = Path.GetInvalidFileNameChars();
            var chars = label.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0 || chars[i] == '/' || chars[i] == '\\')
                    chars[i] = '_';
            }

            return new string(chars);
        }

        public readonly struct LevelBox
        {
            public LevelBox(LevelView level, int left, int top, int cellPixels)
            {
                Level = level;
                Left = left;
                Top = top;
                CellPixels = cellPixels;
            }

            public LevelView Level { get; }
            public int Left { get; }
            public int Top { get; }
            public int CellPixels { get; }
            public int WidthPx => Level.Width * CellPixels;
            public int HeightPx => Level.Depth * CellPixels;
            public float MaxLocalX => Level.Width * PlanGeometry.CellSize - PlanGeometry.HalfCell;
            public float MaxLocalZ => Level.Depth * PlanGeometry.CellSize - PlanGeometry.HalfCell;
            public float Px(float localX) =>
                Left + (localX + PlanGeometry.HalfCell) * CellPixels / PlanGeometry.CellSize;
            public float Py(float localZ) =>
                Top + (MaxLocalZ - localZ) * CellPixels / PlanGeometry.CellSize;
            public int CellLeft(int ix) => Left + ix * CellPixels;
            public int CellTop(int iz) => Top + (Level.Depth - 1 - iz) * CellPixels;
        }
    }
}
