// LabRenderer.cs — PNG frames: placement/raid heatmaps, construction bars, breach and siege timelines.
using System;
using System.Globalization;
using Zombera.BuildingLab.Sim;
using Zombera.Sandbox.Render;

namespace Zombera.BuildingLab.Render
{
    public static class LabRenderer
    {
        private static readonly Rgb Bg = new Rgb(18, 18, 22);
        private static readonly Rgb Panel = new Rgb(30, 30, 38);
        private static readonly Rgb Border = new Rgb(60, 60, 72);
        private static readonly Rgb Text = new Rgb(216, 216, 222);
        private static readonly Rgb Dim = new Rgb(150, 150, 162);
        private static readonly Rgb Green = new Rgb(90, 210, 130);
        private static readonly Rgb Red = new Rgb(230, 80, 74);
        private static readonly Rgb Orange = new Rgb(235, 155, 60);
        private static readonly Rgb Magenta = new Rgb(200, 90, 200);
        private static readonly Rgb Blue = new Rgb(80, 140, 230);
        private static readonly Rgb Yellow = new Rgb(235, 210, 80);

        public static void Render(LabFrame frame, string path)
        {
            switch (frame.Kind)
            {
                case "placement-heatmap": RenderPlacement((HeatmapFrame)frame.Payload, path); break;
                case "raid-heatmap": RenderRaidHeatmap((RaidHeatmapFrame)frame.Payload, path); break;
                case "construction": RenderConstruction((ConstructionFrame)frame.Payload, path); break;
                case "breach": RenderBreach((BreachFrame)frame.Payload, path); break;
                case "siege": RenderSiege((SiegeFrame)frame.Payload, path); break;
                default: throw new InvalidOperationException("unknown frame kind '" + frame.Kind + "'");
            }
        }

        // ------------------------------------------------------------------ placement

        private static void RenderPlacement(HeatmapFrame frame, string path)
        {
            const int Cell = 3;
            const int Margin = 16;
            const int LegendW = 430;
            const int TitleH = 58;
            int boardW = frame.Columns * Cell;
            int boardH = frame.Rows * Cell;
            int width = boardW + LegendW + Margin * 3;
            int height = boardH + TitleH + Margin * 2;
            var image = new Raster(width, height, Bg);
            BitmapFont.DrawText(image, Margin, 10, frame.Title, Text, 2);
            BitmapFont.DrawText(image, Margin, 30, frame.Subtitle, Dim);
            for (int row = 0; row < frame.Rows; row++)
            {
                for (int col = 0; col < frame.Columns; col++)
                {
                    Rgb color = CellColor(frame.Cells[row * frame.Columns + col]);
                    Fill(image, Margin + col * Cell, TitleH + row * Cell, Cell, Cell, color);
                }
            }
            image.RectOutline(Margin - 1, TitleH - 1, boardW + 1, boardH + 1, Border);
            int x = Margin + boardW + 24;
            int y = TitleH + 4;
            BitmapFont.DrawText(image, x, y, "LEGEND", Text, 1);
            y += 18;
            foreach (var item in frame.Legend)
            {
                Fill(image, x, y, 14, 14, CellColor(item.Key));
                image.RectOutline(x, y, 14, 14, Border);
                BitmapFont.DrawText(image, x + 22, y + 4, item.Key, Dim);
                BitmapFont.DrawText(image, x + 300, y + 4, item.Value, Text);
                y += 22;
            }
            y += 18;
            BitmapFont.DrawText(image, x, y, "SLOPE IS AN APPROXIMATION", Orange);
            y += 12;
            BitmapFont.DrawText(image, x, y, "FROM 15 M HEIGHT CELLS", Dim);
            y += 22;
            BitmapFont.DrawText(image, x, y, "GREEN = ALL 3 PIECES VALID", Green);
            y += 12;
            BitmapFont.DrawText(image, x, y, "WALL + FOUNDATION + WORKBENCH", Dim);
            image.SavePng(path);
        }

        private static Rgb CellColor(string key)
        {
            if (key == null) return Bg;
            if (key == "ok" || key.StartsWith("ok", StringComparison.Ordinal)) return Green;
            if (key.StartsWith("slope", StringComparison.Ordinal)) return Red;
            if (key.StartsWith("needs", StringComparison.Ordinal) || key == "pad") return Orange;
            return Magenta;
        }

        // ------------------------------------------------------------------ raid heatmap

        private static void RenderRaidHeatmap(RaidHeatmapFrame frame, string path)
        {
            const int Cell = 44;
            const int Left = 96;
            const int Top = 66;
            const int Right = 230;
            const int Bottom = 62;
            int boardW = frame.Columns * Cell;
            int boardH = frame.Rows * Cell;
            var image = new Raster(Left + boardW + Right, Top + boardH + Bottom, Bg);
            BitmapFont.DrawText(image, 14, 10, frame.Title, Text, 2);
            BitmapFont.DrawText(image, 14, 34, frame.Subtitle, Dim);

            for (int row = 0; row < frame.Rows; row++)
            {
                for (int col = 0; col < frame.Columns; col++)
                {
                    float value = frame.Values[row * frame.Columns + col];
                    Fill(image, Left + col * Cell, Top + row * Cell, Cell - 2, Cell - 2, HeatColor(value, frame.Min, frame.Max));
                }
            }
            for (int row = 0; row < frame.Rows; row++)
            {
                string label = frame.RowLabels[row];
                BitmapFont.DrawText(image, Left - 10 - BitmapFont.Width(label), Top + row * Cell + Cell / 2 - 3, label, Dim);
            }
            for (int col = 0; col < frame.Columns; col++)
            {
                if (col % 2 != 0) continue;
                string label = frame.ColumnLabels[col];
                BitmapFont.DrawText(image, Left + col * Cell, Top + boardH + 10, label, Dim);
            }
            BitmapFont.DrawText(image, Left, Top + boardH + 30, frame.ColumnAxis, Text);
            BitmapFont.DrawText(image, 12, Top + boardH + 30, frame.RowAxis, Text);

            int legendX = Left + boardW + 26;
            int legendY = Top;
            BitmapFont.DrawText(image, legendX, legendY, "VALUE", Text);
            legendY += 18;
            for (int i = 0; i < 80; i++)
            {
                float t = 1f - i / 79f;
                float value = frame.Min + (frame.Max - frame.Min) * t;
                Fill(image, legendX, legendY + i * 2, 22, 2, HeatColor(value, frame.Min, frame.Max));
            }
            BitmapFont.DrawText(image, legendX + 30, legendY, Format(frame.Max), Text);
            BitmapFont.DrawText(image, legendX + 30, legendY + 154, Format(frame.Min), Dim);
            image.SavePng(path);
        }

        private static Rgb HeatColor(float value, float min, float max)
        {
            float t = max > min ? (value - min) / (max - min) : 0f;
            t = MathF.Max(0f, MathF.Min(1f, t));
            return t < 0.5f
                ? Rgb.Lerp(new Rgb(40, 80, 180), new Rgb(225, 205, 70), t * 2f)
                : Rgb.Lerp(new Rgb(225, 205, 70), new Rgb(220, 60, 50), (t - 0.5f) * 2f);
        }

        // ------------------------------------------------------------------ construction

        private static void RenderConstruction(ConstructionFrame frame, string path)
        {
            const int Rows = 4;
            const int BarX = 220;
            const int BarW = 600;
            const int BarH = 28;
            var image = new Raster(980, 150 + Rows * 72, Bg);
            BitmapFont.DrawText(image, 20, 12, "CONSTRUCTION PROGRESS - T1 WALL", Text, 2);
            BitmapFont.DrawText(image, 20, 38, "LAB STUB SMOOTHSTEP EASED CURVE, FATIGUE 1.0, LEVEL 0", Dim);
            BitmapFont.DrawText(image, 20, 54, "TIME " + Format(frame.Seconds) + " S", Yellow);
            for (int i = 0; i < frame.Labels.Count; i++)
            {
                int y = 92 + i * 72;
                BitmapFont.DrawText(image, 20, y + 8, frame.Labels[i], Text);
                Fill(image, BarX, y, BarW, BarH, Panel);
                float progress = MathF.Max(0f, MathF.Min(1f, frame.Progress[i]));
                Rgb color = progress >= 1f ? Green : Blue;
                Fill(image, BarX, y, (int)(BarW * progress), BarH, color);
                image.RectOutline(BarX, y, BarW, BarH, Border);
                BitmapFont.DrawText(image, BarX + 8, y + 10, Format(progress * 100f) + "%", Text);
                string done = progress >= 1f
                    ? "DONE AT " + Format(frame.CompletedAt[i]) + " S"
                    : "COMPLETION " + Format(frame.CompletedAt[i]) + " S";
                BitmapFont.DrawText(image, BarX + BarW + 14, y + 10, done, Dim);
            }
            image.SavePng(path);
        }

        // ------------------------------------------------------------------ breach

        private static void RenderBreach(BreachFrame frame, string path)
        {
            var image = new Raster(940, 400, Bg);
            BitmapFont.DrawText(image, 20, 12, "LAYERED BREACH - BARRICADE THEN DOOR", Text, 2);
            BitmapFont.DrawText(image, 20, 38, "TIME " + Format(frame.Seconds) + " S   DPS " + Format(frame.DamagePerSecond)
                + "   BOARDS " + Format(frame.BoardHp) + " HP   DOOR " + Format(frame.DoorHp) + " HP", Dim);
            DrawLayer(image, 90, "DOOR BARRICADE T1", frame.BoardHp, frame.BoardMaxHp, frame.BoardFraction,
                frame.BoardBroken ? Red : Orange);
            DrawLayer(image, 220, "DOOR", frame.DoorHp, frame.DoorMaxHp, frame.DoorFraction,
                frame.BoardBroken ? Blue : Panel);
            image.SavePng(path);
        }

        private static void DrawLayer(Raster image, int y, string label, float hp, float max, float fraction, Rgb color)
        {
            const int BarX = 300;
            const int BarW = 560;
            const int BarH = 34;
            BitmapFont.DrawText(image, 20, y + 11, label, Text);
            Fill(image, BarX, y, BarW, BarH, Panel);
            Fill(image, BarX, y, (int)(BarW * MathF.Max(0f, MathF.Min(1f, fraction))), BarH, color);
            image.RectOutline(BarX, y, BarW, BarH, Border);
            BitmapFont.DrawText(image, BarX + 10, y + 12,
                Format(hp) + " / " + Format(max) + " HP  (" + Format(fraction * 100f) + "%)", Text);
        }

        // ------------------------------------------------------------------ siege

        private static void RenderSiege(SiegeFrame frame, string path)
        {
            const int Rows = 8;
            const int BarX = 250;
            const int BarW = 600;
            const int BarH = 30;
            var image = new Raster(1060, 130 + Rows * 60, Bg);
            BitmapFont.DrawText(image, 20, 12, "SIEGE - HOUR " + frame.Hour.ToString(CultureInfo.InvariantCulture), Text, 2);
            BitmapFont.DrawText(image, 20, 38, "RAIDERS " + frame.Raiders.ToString(CultureInfo.InvariantCulture)
                + "   " + (frame.Arrived ? "ARRIVED" : "EN ROUTE"), frame.Arrived ? Yellow : Dim);
            BitmapFont.DrawText(image, 20, 54, "8 PERIMETER WALLS, DAMAGE WEAKEST FIRST", Dim);
            for (int i = 0; i < Rows && i < frame.WallFractions.Count; i++)
            {
                int y = 88 + i * 60;
                BitmapFont.DrawText(image, 20, y + 10, "WALL " + i + "  T" + frame.WallTiers[i], Text);
                Fill(image, BarX, y, BarW, BarH, Panel);
                float fraction = MathF.Max(0f, MathF.Min(1f, frame.WallFractions[i]));
                Rgb color = fraction <= 0f ? Red : fraction < 0.34f ? Orange : Green;
                Fill(image, BarX, y, (int)(BarW * fraction), BarH, color);
                image.RectOutline(BarX, y, BarW, BarH, Border);
                BitmapFont.DrawText(image, BarX + 8, y + 11,
                    Format(frame.WallHp[i]) + " HP  DAMAGE " + Format(frame.Damage[i]), Text);
            }
            image.SavePng(path);
        }

        // ------------------------------------------------------------------ primitives

        private static void Fill(Raster image, int x, int y, int width, int height, Rgb color)
        {
            for (int iy = 0; iy < height; iy++)
            {
                for (int ix = 0; ix < width; ix++) image.SetPixel(x + ix, y + iy, color);
            }
        }

        private static string Format(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
