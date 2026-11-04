// One PNG per social option: chance vs talker skill for the five archetypes.
using System;
using Zombera.NpcDialogueLab.Lab.Runs;
using Zombera.NpcDialogueLab.Render;
using Zombera.Social;

namespace Zombera.NpcDialogueLab.Lab.Render
{
    public static class CurveChart
    {
        private static readonly int[] XTicks = { 1, 20, 40, 60, 80, 100 };

        public static void Draw(CurveOptionResult option, string path)
        {
            var canvas = new ChartCanvas(1000, 760);
            canvas.Text(30, 22, SocialEnumText.Option(option.Id).ToUpperInvariant() + " - CHANCE VS TALKER SKILL", 3, ChartCanvas.TextColor);
            canvas.Text(30, 56, "STRANGER STAGE - NO WEAPON, AIM, THEFT OR FOLLOW CONTEXT - 5 ARCHETYPES", 2, ChartCanvas.Muted);
            var plot = new PlotArea(110, 110, 840, 420);
            canvas.Frame(plot);
            canvas.YAxis(plot, 0, 100, 5);
            DrawXTicks(canvas, plot);
            canvas.Text(plot.X, plot.Y - 26, "CHANCE %", 2, ChartCanvas.TextColor);
            canvas.CenteredText(plot.X + plot.Width / 2, plot.Y + plot.Height + 40, "TALKER SKILL LEVEL (ALL FOUR SKILLS)", 2, ChartCanvas.TextColor);

            var labels = new string[option.Series.Count];
            var colors = new Rgb[option.Series.Count];
            for (int s = 0; s < option.Series.Count; s++)
            {
                colors[s] = ChartCanvas.Series[s % ChartCanvas.Series.Length];
                labels[s] = option.Series[s].Label.ToUpperInvariant() + "  END "
                    + option.Series[s].Chances[option.Series[s].Chances.Length - 1] + "%";
                DrawSeries(canvas, plot, option.Series[s].Chances, colors[s]);
            }

            canvas.Legend(40, 600, labels, colors, 2);
            canvas.Save(path);
        }

        private static void DrawXTicks(ChartCanvas canvas, PlotArea plot)
        {
            for (int i = 0; i < XTicks.Length; i++)
            {
                int x = plot.MapX(XTicks[i], 1, 100);
                canvas.Line(x, plot.Y + plot.Height, x, plot.Y + plot.Height + 5, ChartCanvas.Axis);
                canvas.CenteredText(x, plot.Y + plot.Height + 12, XTicks[i].ToString(), 2, ChartCanvas.Muted);
            }
        }

        private static void DrawSeries(ChartCanvas canvas, PlotArea plot, int[] chances, Rgb color)
        {
            for (int level = 1; level < chances.Length; level++)
            {
                int x0 = plot.MapX(level, 1, 100);
                int y0 = plot.MapY(chances[level - 1], 0, 100);
                int x1 = plot.MapX(level + 1, 1, 100);
                int y1 = plot.MapY(chances[level], 0, 100);
                canvas.Line(x0, y0, x1, y1, color, 2);
            }

            int lastX = plot.MapX(100, 1, 100);
            int lastY = plot.MapY(chances[chances.Length - 1], 0, 100);
            canvas.Rect(lastX - 3, lastY - 3, 7, 7, color);
        }
    }
}
