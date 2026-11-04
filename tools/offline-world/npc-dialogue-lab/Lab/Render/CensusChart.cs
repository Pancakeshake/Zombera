// Census PNG: wealth histogram, all 20 trait frequencies with the 10%/20% flag band, occupations by house kind.
using System;
using System.Collections.Generic;
using System.Text;
using Zombera.NpcDialogueLab.Lab.Data;
using Zombera.NpcDialogueLab.Lab.Runs;
using Zombera.NpcDialogueLab.Render;
using Zombera.Social;

namespace Zombera.NpcDialogueLab.Lab.Render
{
    public static class CensusChart
    {
        private const int Width = 1280;
        private const int Height = 1160;

        public static void Draw(CensusPopulation census, CensusResult result, string path)
        {
            var canvas = new ChartCanvas(Width, Height);
            canvas.Text(40, 22, "NPC CENSUS - CITY-HOUSES.JSON", 3, ChartCanvas.TextColor);
            canvas.Text(40, 56, Summary(result), 2, ChartCanvas.Muted);
            DrawWealth(canvas, result);
            DrawTraits(canvas, result);
            DrawOccupations(canvas, result);
            canvas.Save(path);
        }

        private static string Summary(CensusResult result)
        {
            return "HOUSES " + (result.OneResidentHouses + result.TwoResidentHouses)
                + " (" + result.OneResidentHouses + " ONE / " + result.TwoResidentHouses + " TWO RESIDENT)"
                + "  PERSONS " + result.PersonCount
                + "  MIN AGE " + result.MinAge
                + "  CASH P50 " + result.CashP50
                + "  ROMANCE OPEN " + Percent(result.RomanceOpenCount, result.PersonCount);
        }

        private static void DrawWealth(ChartCanvas canvas, CensusResult result)
        {
            canvas.Text(40, 96, "WEALTH HISTOGRAM (10 BINS, 0-100)", 2, ChartCanvas.TextColor);
            var plot = new PlotArea(150, 132, 1060, 200);
            int maxCount = Max(result.WealthBins);
            int yMax = NiceMax(maxCount, 4);
            canvas.Frame(plot);
            canvas.YAxis(plot, 0, yMax, 4);

            int slot = plot.Width / result.WealthBins.Length;
            int barWidth = slot - 24;
            for (int i = 0; i < result.WealthBins.Length; i++)
            {
                int count = result.WealthBins[i];
                int barHeight = (int)Math.Round(count / (double)yMax * plot.Height);
                int x = plot.X + i * slot + 12;
                int y = plot.Y + plot.Height - barHeight;
                canvas.Rect(x, y, barWidth, barHeight, ChartCanvas.Series[0]);
                canvas.CenteredText(x + barWidth / 2, Math.Max(plot.Y - 2, y - 18), count.ToString(), 2, ChartCanvas.TextColor);
                canvas.CenteredText(x + barWidth / 2, plot.Y + plot.Height + 12, BinLabel(i), 2, ChartCanvas.Muted);
            }

            canvas.Text(plot.X, plot.Y + plot.Height + 40, "WEALTH BIN (LO-HI)", 2, ChartCanvas.TextColor);
            canvas.RightText(plot.X + plot.Width, plot.Y + plot.Height + 40, "PERSONS", 2, ChartCanvas.TextColor);
        }

        private static void DrawTraits(ChartCanvas canvas, CensusResult result)
        {
            canvas.Text(40, 404, "TRAIT FREQUENCIES - ALL 20 (FLAG BAND <10% OR >20%; 3-OF-20 BASELINE 15%)", 2, ChartCanvas.TextColor);

            const int barX = 250;
            const int barMaxWidth = 760;
            const int rowHeight = 24;
            const int firstRowY = 448;
            double scale = barMaxWidth / 20.0;
            canvas.DashedVertical(barX + (int)(CensusRun.TraitLowPercent * scale), firstRowY - 6, firstRowY + 20 * rowHeight, ChartCanvas.Muted);
            canvas.DashedVertical(barX + (int)(CensusRun.TraitHighPercent * scale), firstRowY - 6, firstRowY + 20 * rowHeight, ChartCanvas.Warn);
            canvas.Text(barX, firstRowY - 22, CensusRun.TraitLowPercent + "%", 2, ChartCanvas.Muted);
            canvas.Text(barX + (int)(CensusRun.TraitHighPercent * scale) - 36, firstRowY - 22, CensusRun.TraitHighPercent + "%", 2, ChartCanvas.Warn);
            canvas.Text(barX + barMaxWidth + 12, firstRowY - 22, "SHARE", 2, ChartCanvas.Muted);

            for (int trait = 0; trait < TraitTable.TraitCount; trait++)
            {
                int count = result.TraitCounts[trait];
                int percentOfPersons = (int)Math.Round(100.0 * count / result.PersonCount);
                int y = firstRowY + trait * rowHeight;
                int barWidth = (int)Math.Round(Math.Min(20.0, percentOfPersons) * scale);
                Rgb color = TraitColor(CensusRun.TraitFlag(count, result.PersonCount));
                canvas.Text(40, y, TraitTable.NameOf(trait), 2, ChartCanvas.TextColor);
                canvas.Rect(barX, y + 4, Math.Max(2, barWidth), 14, color);
                canvas.Text(barX + barMaxWidth + 12, y, percentOfPersons + "%", 2, color);
            }

            canvas.Text(barX, 928, "GREEN = 10-20% / AMBER = BELOW 10% / RED = ABOVE 20%", 1, ChartCanvas.Muted);
        }

        private static Rgb TraitColor(string flag)
        {
            if (string.Equals(flag, "low", StringComparison.Ordinal))
            {
                return ChartCanvas.Warn;
            }

            return string.Equals(flag, "high", StringComparison.Ordinal) ? ChartCanvas.Bad : ChartCanvas.Good;
        }

        private static void DrawOccupations(ChartCanvas canvas, CensusResult result)
        {
            canvas.Text(40, 946, "OCCUPATIONS BY HOUSE KIND (TOP 4 + COUNT)", 2, ChartCanvas.TextColor);
            int y = 978;
            for (int i = 0; i < CensusRun.KindOrder.Length; i++)
            {
                string kind = CensusRun.KindOrder[i];
                SortedDictionary<string, int> occupations;
                result.Occupations.TryGetValue(kind, out occupations);
                canvas.Text(40, y, KindLine(result, kind, occupations), 2, ChartCanvas.TextColor);
                y += 24;
            }
        }

        private static string KindLine(CensusResult result, string kind, SortedDictionary<string, int> occupations)
        {
            int houses = result.HousesByKind.TryGetValue(kind, out int count) ? count : 0;
            var builder = new StringBuilder();
            builder.Append(kind.ToUpperInvariant()).Append(' ').Append(houses).Append(": ");
            if (occupations == null || occupations.Count == 0)
            {
                builder.Append('-');
                return builder.ToString();
            }

            var entries = new List<KeyValuePair<string, int>>(occupations);
            entries.Sort((left, right) =>
            {
                int byCount = right.Value.CompareTo(left.Value);
                return byCount != 0 ? byCount : string.CompareOrdinal(left.Key, right.Key);
            });

            int shown = Math.Min(4, entries.Count);
            for (int i = 0; i < shown; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                builder.Append(entries[i].Key.ToUpperInvariant()).Append(' ').Append(entries[i].Value);
            }

            if (entries.Count > shown)
            {
                builder.Append(", +").Append(entries.Count - shown).Append(" MORE");
            }

            return builder.ToString();
        }

        private static string Percent(int count, int total)
        {
            return (100.0 * count / total).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        private static int Max(int[] values)
        {
            int max = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] > max)
                {
                    max = values[i];
                }
            }

            return max;
        }

        private static int NiceMax(int maxCount, int ticks)
        {
            int step = Math.Max(1, (int)Math.Ceiling(maxCount / (double)ticks / 100.0) * 100);
            return Math.Max(step, step * ticks);
        }

        private static string BinLabel(int index)
        {
            return index == 9 ? "90-100" : (index * 10) + "-" + (index * 10 + 9);
        }
    }
}
