// Recruit PNG: cumulative recruits per day with each cap line, plus the asks it took to fill the cap.
using System;
using System.Collections.Generic;
using Zombera.NpcDialogueLab.Lab.Runs;
using Zombera.NpcDialogueLab.Render;

namespace Zombera.NpcDialogueLab.Lab.Render
{
    public static class RecruitChart
    {
        public static void Draw(SimPool pool, List<RecruitSkillResult> results, string path)
        {
            var canvas = new ChartCanvas(1200, 760);
            canvas.Text(30, 22, "RECRUIT RATE - 7 DAYS, 200 NPCS ASKED ONCE PER DAY", 3, ChartCanvas.TextColor);
            canvas.Text(30, 56, "LEADERSHIP = NEGOTIATION = 10/40/70 - CAP = 6 + FLOOR(LEVEL/25) - "
                + pool.FixedPointName.ToUpperInvariant() + " POOL", 2, ChartCanvas.Muted);

            var plot = new PlotArea(110, 130, 560, 400);
            int yMax = YMax(results);
            canvas.Frame(plot);
            canvas.YAxis(plot, 0, yMax, yMax);
            DrawDayTicks(canvas, plot);
            DrawCaps(canvas, plot, results, yMax);
            for (int i = 0; i < results.Count; i++)
            {
                DrawSeries(canvas, plot, results[i], ChartCanvas.Series[i], yMax);
            }

            DrawAsksBars(canvas, results, new PlotArea(780, 130, 340, 400));
            DrawLegend(canvas, results);
            DrawFooter(canvas, results);
            canvas.Save(path);
        }

        private static int YMax(List<RecruitSkillResult> results)
        {
            int max = 8;
            for (int i = 0; i < results.Count; i++)
            {
                max = Math.Max(max, results[i].SquadCap);
            }

            return max;
        }

        private static void DrawCaps(ChartCanvas canvas, PlotArea plot, List<RecruitSkillResult> results, int yMax)
        {
            for (int i = 0; i < results.Count; i++)
            {
                int y = plot.MapY(results[i].SquadCap, 0, yMax);
                canvas.DashedHorizontal(plot.X + 2, plot.X + plot.Width - 2, y, ChartCanvas.Series[i]);
                canvas.Text(plot.X + plot.Width + 8, y - 8, "CAP " + results[i].SquadCap, 2, ChartCanvas.Series[i]);
            }
        }

        private static void DrawSeries(ChartCanvas canvas, PlotArea plot, RecruitSkillResult result, Rgb color, int yMax)
        {
            for (int day = 1; day < result.Cumulative.Length; day++)
            {
                int x0 = plot.MapX(day, 1, RecruitRun.Days);
                int y0 = plot.MapY(result.Cumulative[day - 1], 0, yMax);
                int x1 = plot.MapX(day + 1, 1, RecruitRun.Days);
                int y1 = plot.MapY(result.Cumulative[day], 0, yMax);
                canvas.Line(x0, y0, x1, y1, color, 2);
                canvas.Rect(x1 - 3, y1 - 3, 7, 7, color);
            }
        }

        private static void DrawDayTicks(ChartCanvas canvas, PlotArea plot)
        {
            for (int day = 1; day <= RecruitRun.Days; day++)
            {
                int x = plot.MapX(day, 1, RecruitRun.Days);
                canvas.Line(x, plot.Y + plot.Height, x, plot.Y + plot.Height + 5, ChartCanvas.Axis);
                canvas.CenteredText(x, plot.Y + plot.Height + 12, day.ToString(), 2, ChartCanvas.Muted);
            }

            canvas.CenteredText(plot.X + plot.Width / 2, plot.Y + plot.Height + 40, "IN-GAME DAY", 2, ChartCanvas.TextColor);
            canvas.Text(40, plot.Y - 26, "RECRUITS", 2, ChartCanvas.TextColor);
        }

        private static void DrawAsksBars(ChartCanvas canvas, List<RecruitSkillResult> results, PlotArea plot)
        {
            canvas.Text(plot.X, plot.Y - 26, "ASKS UNTIL CAP", 2, ChartCanvas.TextColor);
            int max = 10;
            for (int i = 0; i < results.Count; i++)
            {
                max = Math.Max(max, results[i].AsksToCap);
            }

            int yMax = (int)Math.Ceiling(max / 10.0) * 10;
            canvas.Frame(plot);
            canvas.YAxis(plot, 0, yMax, 5);

            int slot = plot.Width / results.Count;
            int barWidth = slot - 30;
            for (int i = 0; i < results.Count; i++)
            {
                int value = results[i].AsksToCap;
                int barHeight = (int)Math.Round(value / (double)yMax * plot.Height);
                int x = plot.X + i * slot + 15;
                int y = plot.Y + plot.Height - barHeight;
                canvas.Rect(x, y, barWidth, barHeight, ChartCanvas.Series[i]);
                canvas.CenteredText(x + barWidth / 2, Math.Max(plot.Y - 2, y - 20), value.ToString(), 2, ChartCanvas.TextColor);
                canvas.CenteredText(x + barWidth / 2, plot.Y + plot.Height + 12, "L" + results[i].Level, 2, ChartCanvas.Muted);
            }

            canvas.CenteredText(plot.X + plot.Width / 2, plot.Y + plot.Height + 40, "SKILL LEVEL", 2, ChartCanvas.TextColor);
        }

        private static void DrawLegend(ChartCanvas canvas, List<RecruitSkillResult> results)
        {
            int y = 600;
            for (int i = 0; i < results.Count; i++)
            {
                int rowY = y + i * 26;
                canvas.Line(40, rowY + 4, 40 + 22, rowY + 4, ChartCanvas.Series[i], 3);
                canvas.Text(70, rowY, "LEVEL " + results[i].Level + " - CAP " + results[i].SquadCap
                    + " - RECRUITED " + results[i].Recruited
                    + " - CAP DAY " + (results[i].CapReachedDay == 0 ? "-" : results[i].CapReachedDay.ToString()),
                    2, ChartCanvas.TextColor);
            }
        }

        private static void DrawFooter(ChartCanvas canvas, List<RecruitSkillResult> results)
        {
            for (int i = 0; i < results.Count; i++)
            {
                canvas.Text(40, 692 + i * 20, "L" + results[i].Level + " ASKS " + results[i].Asks
                    + " - REFUSALS " + results[i].Refusals
                    + " - CRIT FAILS " + results[i].CritFails
                    + " - CAP SKIPS " + results[i].BlockedByCapSkips,
                    1, ChartCanvas.Muted);
            }

            canvas.Text(780, 600, "ALL CAPS FILL ON DAY 1; ASKS", 2, ChartCanvas.Muted);
            canvas.Text(780, 626, "TO CAP IS THE SKILL SIGNAL", 2, ChartCanvas.Muted);
        }
    }
}
