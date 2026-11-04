// Five E1 charts over ChartCanvas (>=1000x600, labelled axes, legend).
using System;
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.NpcDialogueLab.Lab.Render;
using Zombera.Sandbox.Render;

namespace Zombera.MoneyLab
{
    public static class Charts
    {
        private static readonly Rgb[] Colors =
        {
            new Rgb(92, 172, 240),
            new Rgb(240, 168, 80),
            new Rgb(112, 208, 128),
            new Rgb(220, 112, 200),
            new Rgb(190, 196, 120),
            new Rgb(224, 96, 96)
        };

        public static void DrawAll(string outDir, SimulationResult sim, PriceModel prices)
        {
            PriceVsSkill(System.IO.Path.Combine(outDir, "price_vs_skill.png"), prices);
            CashWorthChart(System.IO.Path.Combine(outDir, "cash_worth.png"));
            TraderCashChart(System.IO.Path.Combine(outDir, "trader_cash.png"), sim);
            StrategyIncomeChart(System.IO.Path.Combine(outDir, "strategy_income.png"), sim);
            StockChart(System.IO.Path.Combine(outDir, "stock.png"), sim);
        }

        private static void PriceVsSkill(string path, PriceModel prices)
        {
            var canvas = new ChartCanvas(1200, 720);
            var plot = new PlotArea(110, 110, 850, 500);
            string[] items = { "food_canned", "med_bandage", "weapon_glock" };
            string[] names = { "CANNED", "BANDAGE", "GLOCK" };
            var skills = new int[100];
            var buy = new double[3, 100];
            var sell = new double[3, 100];
            double max = 1.0;
            TraderContext trader = TraderContext.Trader(0.0);
            for (int s = 1; s <= 100; s++)
            {
                skills[s - 1] = s;
                PlayerTradeSkills level = PlayerTradeSkills.Level(s);
                for (int i = 0; i < items.Length; i++)
                {
                    buy[i, s - 1] = prices.BuyPriceDollars(items[i], 1, trader, level);
                    sell[i, s - 1] = prices.SellPriceDollars(items[i], 1, trader, level, 0, false);
                    if (buy[i, s - 1] > max)
                    {
                        max = buy[i, s - 1];
                    }
                }
            }

            canvas.Text(24, 20, "PRICE VS SKILL - TRADER, COLLAPSE 0, TRUST/MOOD 0", 3, ChartCanvas.TextColor);
            canvas.Text(24, 70, "DOLLARS", 2, ChartCanvas.Muted);
            canvas.Frame(plot);
            canvas.YAxis(plot, 0.0, max * 1.08, 5);
            canvas.XAxis(plot, 1.0, 100.0, 5);
            for (int i = 0; i < items.Length; i++)
            {
                DrawSeries(canvas, plot, skills, buy, i, Colors[i * 2], 0.0, max * 1.08);
                DrawSeries(canvas, plot, skills, sell, i, Colors[i * 2 + 1], 0.0, max * 1.08);
            }

            var labels = new string[6];
            var legendColors = new Rgb[6];
            for (int i = 0; i < items.Length; i++)
            {
                labels[i * 2] = names[i] + " BUY";
                labels[i * 2 + 1] = names[i] + " SELL";
                legendColors[i * 2] = Colors[i * 2];
                legendColors[i * 2 + 1] = Colors[i * 2 + 1];
            }

            canvas.Legend(985, 120, labels, legendColors, 2);
            canvas.CenteredText(plot.X + plot.Width / 2, 655, "SKILL (NEGOTIATION = CHARM)", 2, ChartCanvas.Muted);
            canvas.Text(24, 675, "BUY = CEIL(V*(1+SPREAD)/W); SELL = FLOOR(V*(1-SPREAD)*F/W)", 2, ChartCanvas.Muted);
            canvas.Text(24, 698, "NOTE: GLOCK DOMINATES THE LINEAR SCALE; CANNED ~4-8, BANDAGE ~7-13 DOLLARS.", 2, ChartCanvas.Muted);
            canvas.Save(path);
        }

        private static void DrawSeries(
            ChartCanvas canvas,
            PlotArea plot,
            int[] x,
            double[,] values,
            int row,
            Rgb color,
            double min,
            double max)
        {
            for (int i = 1; i < x.Length; i++)
            {
                canvas.Line(
                    plot.MapX(x[i - 1], 1.0, 100.0),
                    plot.MapY(values[row, i - 1], min, max),
                    plot.MapX(x[i], 1.0, 100.0),
                    plot.MapY(values[row, i], min, max),
                    color,
                    2);
            }
        }

        private static void CashWorthChart(string path)
        {
            var canvas = new ChartCanvas(1100, 680);
            var plot = new PlotArea(120, 110, 820, 460);
            canvas.Text(24, 20, "CASH WORTH W(C) - VALUE UNITS PER DOLLAR", 3, ChartCanvas.TextColor);
            canvas.Text(24, 70, "W (VU PER $)", 2, ChartCanvas.Muted);
            canvas.Frame(plot);
            canvas.YAxis(plot, 0.0, 1.0, 5);
            canvas.XAxis(plot, 0.0, 1.0, 5);
            int previousX = plot.MapX(0.0, 0.0, 1.0);
            int previousY = plot.MapY(CashWorth.W(0.0), 0.0, 1.0);
            for (int i = 1; i <= 200; i++)
            {
                double c = i / 200.0;
                int x = plot.MapX(c, 0.0, 1.0);
                int y = plot.MapY(CashWorth.W(c), 0.0, 1.0);
                canvas.Line(previousX, previousY, x, y, Colors[0], 3);
                previousX = x;
                previousY = y;
            }

            int thresholdY = plot.MapY(0.15, 0.0, 1.0);
            canvas.DashedHorizontal(plot.X, plot.X + plot.Width, thresholdY, ChartCanvas.Bad);
            canvas.Text(plot.X + 10, thresholdY - 20, "0.15 - CASH REFUSED BELOW THIS", 2, ChartCanvas.Bad);
            canvas.Legend(700, 120, new[] { "W(C)", "0.15 THRESHOLD" }, new[] { Colors[0], ChartCanvas.Bad }, 2);
            canvas.CenteredText(plot.X + plot.Width / 2, 605, "COLLAPSE01", 2, ChartCanvas.Muted);
            canvas.Save(path);
        }

        private static void TraderCashChart(string path, SimulationResult sim)
        {
            var canvas = new ChartCanvas(1200, 700);
            var plot = new PlotArea(120, 110, 900, 470);
            var series = new double[3][];
            var labels = new string[3];
            var colors = new[] { Colors[0], Colors[1], Colors[2] };
            string[] curves = { "none", "slow", "fast" };
            double max = 1.0;
            for (int c = 0; c < curves.Length; c++)
            {
                series[c] = TraderCashSeries(sim, curves[c]);
                labels[c] = curves[c].ToUpperInvariant();
                for (int d = 0; d < series[c].Length; d++)
                {
                    if (series[c][d] > max)
                    {
                        max = series[c][d];
                    }
                }
            }

            canvas.Text(24, 20, "MEDIAN CASH OF 10 NEAREST CITY-A TRADERS - S2 SKILL 50, 3 SEEDS", 3, ChartCanvas.TextColor);
            canvas.Text(24, 70, "DOLLARS", 2, ChartCanvas.Muted);
            canvas.Frame(plot);
            canvas.YAxis(plot, 0.0, max * 1.08, 5);
            canvas.XAxis(plot, 1.0, 30.0, 6);
            for (int c = 0; c < series.Length; c++)
            {
                for (int d = 1; d < series[c].Length; d++)
                {
                    canvas.Line(
                        plot.MapX(d, 1.0, 30.0),
                        plot.MapY(series[c][d - 1], 0.0, max * 1.08),
                        plot.MapX(d + 1, 1.0, 30.0),
                        plot.MapY(series[c][d], 0.0, max * 1.08),
                        colors[c],
                        2);
                }
            }

            canvas.Legend(1050, 120, labels, colors, 2);
            canvas.CenteredText(plot.X + plot.Width / 2, 620, "DAY", 2, ChartCanvas.Muted);
            canvas.Text(24, 650, "NEARLY FLAT: RESTOCK REGEN OFFSETS THE PLAYER'S SMALL TRADE VOLUME.", 2, ChartCanvas.Muted);
            canvas.Save(path);
        }

        private static double[] TraderCashSeries(SimulationResult sim, string curve)
        {
            var sum = new double[Outbreak.Days];
            var count = new int[Outbreak.Days];
            for (int i = 0; i < sim.Runs.Count; i++)
            {
                StrategyRunResult run = sim.Runs[i];
                if (run.Strategy != "S2" || run.Skill != 50 || !string.Equals(run.Curve, curve, StringComparison.Ordinal))
                {
                    continue;
                }

                for (int d = 0; d < run.DailyTraderCash.Count && d < Outbreak.Days; d++)
                {
                    sum[d] += run.DailyTraderCash[d];
                    count[d]++;
                }
            }

            var series = new double[Outbreak.Days];
            for (int d = 0; d < series.Length; d++)
            {
                series[d] = count[d] == 0 ? 0.0 : sum[d] / count[d];
            }

            return series;
        }

        private static void StrategyIncomeChart(string path, SimulationResult sim)
        {
            var canvas = new ChartCanvas(1200, 720);
            var plot = new PlotArea(120, 110, 900, 470);
            string[] strategies = { "S1", "S2", "S3", "S4", "S5" };
            double min = 0.0;
            double max = 1.0;
            var values = new double[strategies.Length, Simulator.Skills.Length];
            for (int s = 0; s < strategies.Length; s++)
            {
                for (int k = 0; k < Simulator.Skills.Length; k++)
                {
                    values[s, k] = StrategyMean(sim, strategies[s], Simulator.Skills[k]);
                    if (values[s, k] < min)
                    {
                        min = values[s, k];
                    }

                    if (values[s, k] > max)
                    {
                        max = values[s, k];
                    }
                }
            }

            double span = max - min;
            if (span < 1.0)
            {
                span = 1.0;
            }

            min -= span * 0.08;
            max += span * 0.08;
            canvas.Text(24, 20, "MEAN NET WORTH CHANGE PER DAY BY STRATEGY AND SKILL", 3, ChartCanvas.TextColor);
            canvas.Text(24, 70, "VU / DAY", 2, ChartCanvas.Muted);
            canvas.Frame(plot);
            canvas.YAxis(plot, min, max, 5);
            int zeroY = plot.MapY(0.0, min, max);
            canvas.Line(plot.X, zeroY, plot.X + plot.Width, zeroY, ChartCanvas.Axis, 1);
            int groupWidth = plot.Width / Simulator.Skills.Length;
            int barWidth = groupWidth / (strategies.Length + 1);
            for (int k = 0; k < Simulator.Skills.Length; k++)
            {
                int groupLeft = plot.X + k * groupWidth;
                for (int s = 0; s < strategies.Length; s++)
                {
                    int x = groupLeft + barWidth / 2 + s * barWidth;
                    int y = plot.MapY(values[s, k], min, max);
                    int top = Math.Min(y, zeroY);
                    int bottom = Math.Max(y, zeroY);
                    canvas.Rect(x, top, Math.Max(2, barWidth - 3), Math.Max(1, bottom - top), Colors[s]);
                }

                canvas.CenteredText(groupLeft + groupWidth / 2, plot.Y + plot.Height + 12,
                    Simulator.Skills[k].ToString(System.Globalization.CultureInfo.InvariantCulture), 2, ChartCanvas.Muted);
            }

            canvas.Legend(1040, 120, strategies, new[] { Colors[0], Colors[1], Colors[2], Colors[3], Colors[4] }, 2);
            canvas.CenteredText(plot.X + plot.Width / 2, 620, "SKILL LEVEL (1 / 50 / 100)", 2, ChartCanvas.Muted);
            canvas.Save(path);
        }

        private static void StockChart(string path, SimulationResult sim)
        {
            var canvas = new ChartCanvas(1200, 700);
            var plot = new PlotArea(120, 110, 900, 470);
            double max = 1.0;
            for (int c = 0; c < sim.Census.Count; c++)
            {
                for (int d = 0; d < sim.Census[c].Days.Count; d++)
                {
                    if (sim.Census[c].Days[d].MedianStockLines > max)
                    {
                        max = sim.Census[c].Days[d].MedianStockLines;
                    }
                }
            }

            canvas.Text(24, 20, "MEDIAN TRADER TEMPLATE STOCK LINES PER DAY - RESTOCK STOP MARKED", 3, ChartCanvas.TextColor);
            canvas.Text(24, 70, "LINES", 2, ChartCanvas.Muted);
            canvas.Frame(plot);
            canvas.YAxis(plot, 0.0, max * 1.08, 5);
            canvas.XAxis(plot, 1.0, 30.0, 6);
            var labels = new string[sim.Census.Count];
            var colors = new Rgb[sim.Census.Count];
            for (int c = 0; c < sim.Census.Count; c++)
            {
                CurveCensus curve = sim.Census[c];
                labels[c] = curve.Curve.ToUpperInvariant();
                colors[c] = Colors[c];
                for (int d = 1; d < curve.Days.Count; d++)
                {
                    canvas.Line(
                        plot.MapX(curve.Days[d - 1].Day, 1.0, 30.0),
                        plot.MapY(curve.Days[d - 1].MedianStockLines, 0.0, max * 1.08),
                        plot.MapX(curve.Days[d].Day, 1.0, 30.0),
                        plot.MapY(curve.Days[d].MedianStockLines, 0.0, max * 1.08),
                        colors[c],
                        2);
                }

                if (curve.StopDay > 0)
                {
                    int x = plot.MapX(curve.StopDay, 1.0, 30.0);
                    canvas.DashedVertical(x, plot.Y, plot.Y + plot.Height, colors[c]);
                    int labelX = Math.Max(plot.X + 8, x - 70);
                    canvas.Text(labelX, plot.Y + plot.Height - 70 - c * 20,
                        "STOP " + curve.Curve.ToUpperInvariant(), 2, colors[c]);
                }
            }

            canvas.Legend(1050, 120, labels, colors, 2);
            canvas.CenteredText(plot.X + plot.Width / 2, 620, "DAY", 2, ChartCanvas.Muted);
            canvas.Text(24, 650, "NONE/SLOW/FAST OVERLAP: TEMPLATE LINE COUNT IS STABLE UNTIL THE STOP.", 2, ChartCanvas.Muted);
            canvas.Save(path);
        }

        private static double StrategyMean(SimulationResult sim, string strategy, int skill)
        {
            double total = 0.0;
            int count = 0;
            for (int i = 0; i < sim.Aggregates.Count; i++)
            {
                StrategyAggregate aggregate = sim.Aggregates[i];
                if (aggregate.Strategy == strategy && aggregate.Skill == skill)
                {
                    total += aggregate.MeanVuPerDay;
                    count++;
                }
            }

            return count == 0 ? 0.0 : total / count;
        }
    }
}
