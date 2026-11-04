// Economy PNG: mean dollars/day per Negotiation level against the scavenge reference, plus cumulative income.
using System;
using System.Collections.Generic;
using Zombera.NpcDialogueLab.Lab.Runs;
using Zombera.NpcDialogueLab.Render;

namespace Zombera.NpcDialogueLab.Lab.Render
{
    public static class EconomyChart
    {
        public static void Draw(SimPool pool, List<EconomySkillResult> results, string path)
        {
            var canvas = new ChartCanvas(1200, 760);
            canvas.Text(30, 22, "BEGGING ECONOMY - 7 DAYS, 30 BEGS/DAY", 3, ChartCanvas.TextColor);
            canvas.Text(30, 56, "POOL = 200 CENSUS PROFILES NEAREST " + pool.FixedPointName.ToUpperInvariant()
                + " CENTRE - REPRODUCIBLE XORSHIFT PER SKILL", 2, ChartCanvas.Muted);

            DrawMeanBars(canvas, results, new PlotArea(110, 130, 420, 400));
            DrawCumulative(canvas, results, new PlotArea(660, 130, 480, 400));
            DrawFooter(canvas, results);
            canvas.Save(path);
        }

        private static void DrawMeanBars(ChartCanvas canvas, List<EconomySkillResult> results, PlotArea plot)
        {
            canvas.Text(plot.X, plot.Y - 38, "MEAN $/DAY AT NEGOTIATION 1 / 50 / 100", 2, ChartCanvas.TextColor);
            double max = 0;
            for (int i = 0; i < results.Count; i++)
            {
                max = Math.Max(max, results[i].MeanPerDay);
            }

            int yMax = Math.Max(200, (int)Math.Ceiling(max / 200.0) * 200);
            canvas.Frame(plot);
            canvas.YAxis(plot, 0, yMax, 4);

            int slot = plot.Width / results.Count;
            int barWidth = slot - 40;
            for (int i = 0; i < results.Count; i++)
            {
                int barHeight = (int)Math.Round(results[i].MeanPerDay / yMax * plot.Height);
                int x = plot.X + i * slot + 20;
                int y = plot.Y + plot.Height - barHeight;
                canvas.Rect(x, y, barWidth, barHeight, ChartCanvas.Series[i]);
                canvas.CenteredText(x + barWidth / 2, Math.Max(plot.Y - 2, y - 20),
                    results[i].MeanPerDay.ToString("0.##"), 2, ChartCanvas.TextColor);
                canvas.CenteredText(x + barWidth / 2, plot.Y + plot.Height + 12,
                    "NEG " + results[i].Negotiation, 2, ChartCanvas.Muted);
            }

            int referenceY = plot.MapY(EconomyRun.ScavengeReference, 0, yMax);
            canvas.DashedHorizontal(plot.X + 2, plot.X + plot.Width - 2, referenceY, ChartCanvas.Warn);
            canvas.RightText(plot.X - 8, referenceY - 3, "60", 2, ChartCanvas.Warn);
            canvas.Text(110, 730, "DASHED LINE = SCAVENGE TARGET " + EconomyRun.ScavengeReference + " $/DAY (ASSUMPTION)",
                1, ChartCanvas.Warn);
            canvas.CenteredText(plot.X + plot.Width / 2, plot.Y + plot.Height + 40, "NEGOTIATION LEVEL", 2, ChartCanvas.TextColor);
        }

        private static void DrawCumulative(ChartCanvas canvas, List<EconomySkillResult> results, PlotArea plot)
        {
            canvas.Text(plot.X, plot.Y - 38, "CUMULATIVE DOLLARS BY DAY", 2, ChartCanvas.TextColor);
            double total = 0;
            for (int i = 0; i < results.Count; i++)
            {
                total = Math.Max(total, results[i].TotalDollars);
            }

            int yMax = Math.Max(1000, (int)Math.Ceiling(total / 1000.0) * 1000);
            canvas.Frame(plot);
            canvas.YAxis(plot, 0, yMax, 5);
            DrawDayTicks(canvas, plot);

            var entries = new CumulativeEntry[results.Count];
            for (int i = 0; i < results.Count; i++)
            {
                entries[i] = new CumulativeEntry
                {
                    Label = "NEG " + results[i].Negotiation,
                    Color = ChartCanvas.Series[i],
                    Points = Cumulative(results[i])
                };
                DrawLine(canvas, plot, entries[i], yMax);
            }

            DrawCumulativeLegend(canvas, entries, plot);
        }

        private static int[] Cumulative(EconomySkillResult result)
        {
            var points = new int[result.Daily.Length];
            int running = 0;
            for (int day = 0; day < result.Daily.Length; day++)
            {
                running += result.Daily[day];
                points[day] = running;
            }

            return points;
        }

        private static void DrawLine(ChartCanvas canvas, PlotArea plot, CumulativeEntry entry, int yMax)
        {
            for (int day = 1; day < entry.Points.Length; day++)
            {
                int x0 = plot.MapX(day, 1, entry.Points.Length);
                int y0 = plot.MapY(entry.Points[day - 1], 0, yMax);
                int x1 = plot.MapX(day + 1, 1, entry.Points.Length);
                int y1 = plot.MapY(entry.Points[day], 0, yMax);
                canvas.Line(x0, y0, x1, y1, entry.Color, 2);
                canvas.Rect(x1 - 2, y1 - 2, 5, 5, entry.Color);
            }
        }

        private static void DrawDayTicks(ChartCanvas canvas, PlotArea plot)
        {
            for (int day = 1; day <= EconomyRun.Days; day++)
            {
                int x = plot.MapX(day, 1, EconomyRun.Days);
                canvas.Line(x, plot.Y + plot.Height, x, plot.Y + plot.Height + 5, ChartCanvas.Axis);
                canvas.CenteredText(x, plot.Y + plot.Height + 12, day.ToString(), 2, ChartCanvas.Muted);
            }

            canvas.CenteredText(plot.X + plot.Width / 2, plot.Y + plot.Height + 40, "IN-GAME DAY", 2, ChartCanvas.TextColor);
        }

        private static void DrawCumulativeLegend(ChartCanvas canvas, CumulativeEntry[] entries, PlotArea plot)
        {
            int y = plot.Y + plot.Height + 78;
            for (int i = 0; i < entries.Length; i++)
            {
                int rowY = y + i * 22;
                canvas.Line(plot.X, rowY + 4, plot.X + 22, rowY + 4, entries[i].Color, 3);
                canvas.Text(plot.X + 30, rowY, entries[i].Label + " - TOTAL " + entries[i].Points[entries[i].Points.Length - 1] + " $",
                    2, ChartCanvas.TextColor);
            }
        }

        private static void DrawFooter(ChartCanvas canvas, List<EconomySkillResult> results)
        {
            EconomySkillResult at50 = results[1];
            bool pass = at50.MeanPerDay < EconomyRun.ScavengeReference;
            Rgb color = pass ? ChartCanvas.Good : ChartCanvas.Bad;
            canvas.Text(110, 610, "MEAN AT NEG 50 = " + at50.MeanPerDay.ToString("0.##")
                + " $/DAY VS " + EconomyRun.ScavengeReference, 2, ChartCanvas.TextColor);
            canvas.Text(110, 652, pass ? "PASS - BEGGING MUST NOT BEAT SCAVENGING" : "FAIL - BEGGING BEATS SCAVENGING", 2, color);
            canvas.Text(110, 694, "ASKS " + at50.Asks + " - SUCCESS " + at50.Successes
                + " - CRIT " + at50.CritSuccesses + "/" + at50.CritFails, 2, ChartCanvas.Muted);
        }

        private sealed class CumulativeEntry
        {
            public string Label;
            public Rgb Color;
            public int[] Points;
        }
    }
}
