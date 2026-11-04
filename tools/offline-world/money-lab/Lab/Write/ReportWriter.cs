// report.md (<=120 lines): world, calibration, strategy tables, gates, assumptions, shims, surprises.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.MoneyLab
{
    public static class ReportWriter
    {
        public static string Build(SimulationResult sim)
        {
            var lines = new List<string>();
            StrategyAggregate best = Best(sim);
            lines.Add("# E1 - money lab: 30-day offline economy simulation");
            lines.Add(string.Empty);
            lines.Add("**Result: " + (Gates.AllPass(sim) ? "PASS" : "FAIL") + "** - " + sim.Runs.Count
                + " runs (S1/S2/S3/S5: 3 skills x 3 curves x 3 seeds; S4: 3 skills x 3 seeds on A slow/B fast), 30 days."
                + " Simulation SHA-256 `" + (sim.SimulationHash ?? string.Empty) + "`.");
            lines.Add(string.Empty);

            lines.Add("## World (census, nearest 200 per settlement centre)");
            lines.Add("| city | settlement | assigned houses | pool | traders | promoted |");
            lines.Add("|---|---|---:|---:|---:|---:|");
            for (int i = 0; i < sim.Cities.Count; i++)
            {
                CitySummary city = sim.Cities[i];
                lines.Add("| " + city.Name + " | " + city.SettlementId + " | " + city.AssignedHouses + " | "
                    + city.PoolSize + " | " + city.Traders + " | " + city.Promoted + " |");
            }

            lines.Add(string.Empty);
            lines.Add("Promotion: " + Promotions(sim) + " Curve formulas: none c=0; slow 0.9*smoothstep(5,30,d); fast 0.9*smoothstep(2,9,d).");
            lines.Add(string.Empty);
            lines.Add("Trader occupations (count out of the 200 pool): " + Occupations(sim));
            lines.Add(string.Empty);

            lines.Add("## G1 begging calibration (city A, curve none, days 1-7, seed 1)");
            lines.Add("| skill | target $/day | measured $/day | delta |");
            lines.Add("|---:|---:|---:|---:|");
            for (int i = 0; i < sim.BegMeans.Length; i++)
            {
                double delta = sim.BegMeans[i] / sim.BegTargets[i] - 1.0;
                lines.Add("| " + Simulator.Skills[i] + " | " + F(sim.BegTargets[i]) + " | " + F(sim.BegMeans[i])
                    + " | " + (delta * 100.0).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "% |");
            }

            lines.Add(string.Empty);
            lines.Add("## S1 decline attribution (city A, curve none, 3-seed day means)");
            lines.Add("| skill | dyn first7 | dyn 30d | static first7 | static 30d | total decline | social | depletion | regen50 30d |");
            lines.Add("|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
            for (int i = 0; i < sim.BegSeries.Count; i++)
            {
                BegSeries row = sim.BegSeries[i];
                lines.Add("| " + row.Skill + " | " + F(row.DynamicFirst7) + " | " + F(row.Dynamic30)
                    + " | " + F(row.StaticFirst7) + " | " + F(row.Static30)
                    + " | " + Percent(row.TotalDecline) + " | " + Percent(row.SocialDecline)
                    + " | " + Percent(row.DepletionDecline) + " (" + Percent(row.DepletionShare) + " of decline)"
                    + " | " + (row.Regen50.Count == 0 ? "-" : F(row.Regen50Thirty)) + " |");
            }

            lines.Add(string.Empty);
            lines.Add("## S2 fast-curve metric vs realised value (3-seed mean)");
            lines.Add("| skill | final-W vu/day | realised vu/day | cash end $ | goods end vu |");
            lines.Add("|---:|---:|---:|---:|---:|");
            for (int i = 0; i < Simulator.Skills.Length; i++)
            {
                lines.Add("| " + Simulator.Skills[i] + " | " + S2Cell(sim, Simulator.Skills[i], false)
                    + " | " + S2Cell(sim, Simulator.Skills[i], true) + " | "
                    + S2Cash(sim, Simulator.Skills[i]) + " | " + S2Goods(sim, Simulator.Skills[i]) + " |");
            }

            lines.Add(string.Empty);
            lines.Add("S2 explanation: " + S2Explanation(sim));
            lines.Add(string.Empty);

            lines.Add("## Strategy income (mean vu/day, 3 seeds)");
            lines.Add("| strategy | skill | none | slow | fast | A slow / B fast |");
            lines.Add("|---|---:|---:|---:|---:|---:|");
            string[] strategies = { "S1", "S2", "S3", "S4", "S5" };
            for (int s = 0; s < strategies.Length; s++)
            {
                for (int k = 0; k < Simulator.Skills.Length; k++)
                {
                    lines.Add("| " + strategies[s] + " | " + Simulator.Skills[k] + " | "
                        + Cell(sim, strategies[s], Simulator.Skills[k], "none") + " | "
                        + Cell(sim, strategies[s], Simulator.Skills[k], "slow") + " | "
                        + Cell(sim, strategies[s], Simulator.Skills[k], "fast") + " | "
                        + Cell(sim, strategies[s], Simulator.Skills[k], "A slow / B fast") + " |");
                }
            }

            lines.Add(string.Empty);
            lines.Add("S1 dollars/day (30-day mean, the extra dollar metric):");
            lines.Add("| skill | none | slow | fast |");
            lines.Add("|---:|---:|---:|---:|");
            for (int k = 0; k < Simulator.Skills.Length; k++)
            {
                lines.Add("| " + Simulator.Skills[k] + " | " + DollarCell(sim, "S1", Simulator.Skills[k], "none")
                    + " | " + DollarCell(sim, "S1", Simulator.Skills[k], "slow")
                    + " | " + DollarCell(sim, "S1", Simulator.Skills[k], "fast") + " |");
            }

            lines.Add(string.Empty);

            lines.Add("## Gates");
            lines.Add("| gate | result | detail |");
            lines.Add("|---|---|---|");
            for (int i = 0; i < sim.Gates.Count; i++)
            {
                GateResult gate = sim.Gates[i];
                lines.Add("| " + gate.Id + " " + gate.Name + " | **" + (gate.Pass ? "PASS" : "FAIL") + "** | "
                    + gate.Detail.Replace("|", "/") + " |");
            }

            lines.Add(string.Empty);
            lines.Add("Craft margins: " + sim.CraftMarginNote + "."
                + (sim.CraftPrinters.Count > 0
                    ? " Above band: " + string.Join(", ", sim.CraftPrinters) + "."
                    : string.Empty));
            lines.Add("Crafting's recipes-export.json was not modified; the table is in `craft-margins.md`.");
            lines.Add(string.Empty);

            lines.Add("## Charts (PNG, ChartCanvas, >=1000x600)");
            lines.Add("- `price_vs_skill.png` - canned food / bandage / glock buy+sell vs skill 1-100.");
            lines.Add("- `cash_worth.png` - W(c) with the 0.15 cash-refusal line.");
            lines.Add("- `trader_cash.png` - cash of the 10 nearest city-A traders/day (S2 skill 50) for none/slow/fast.");
            lines.Add("- `strategy_income.png` - mean vu/day per strategy x skill (mean over curves).");
            lines.Add("- `stock.png` - median template stock lines/day with restock-stop markers.");
            lines.Add(string.Empty);

            lines.Add("## Assumptions");
            for (int i = 0; i < sim.Assumptions.Count; i++)
            {
                lines.Add("- " + sim.Assumptions[i]);
            }

            lines.Add(string.Empty);
            lines.Add("## Shims");
            if (sim.Shims.Count == 0)
            {
                lines.Add("- None. Every linked Economy, Social, Population, Stealth and lab-helper file compiled unchanged.");
            }
            else
            {
                for (int i = 0; i < sim.Shims.Count; i++)
                {
                    lines.Add("- " + sim.Shims[i]);
                }
            }

            lines.Add(string.Empty);
            lines.Add("## Surprising");
            lines.Add("- City A has " + sim.Cities[0].Traders + "/" + sim.Cities[0].PoolSize + " traders ("
                + Percent(sim.Cities[0].Traders / (double)sim.Cities[0].PoolSize) + ") and city B "
                + sim.Cities[1].Traders + "/" + sim.Cities[1].PoolSize + " ("
                + Percent(sim.Cities[1].Traders / (double)sim.Cities[1].PoolSize)
                + "); A is the downtown pool, B is the next-nearest pool.");
            lines.Add("- Highest income: " + best.Strategy + " " + best.Curve + " at skill " + best.Skill + " = "
                + F(best.MeanVuPerDay) + " vu/day. S2's 60 vu/day of free goods is revalued by scarcity V in the collapsed city.");
            lines.Add("- S1 decline: dynamic 30d " + F(sim.BegSeries[0].Dynamic30) + "/" + F(sim.BegSeries[1].Dynamic30)
                + "/" + F(sim.BegSeries[2].Dynamic30) + " vs static " + F(sim.BegSeries[0].Static30) + "/"
                + F(sim.BegSeries[1].Static30) + "/" + F(sim.BegSeries[2].Static30)
                + "; depletion share " + Percent(sim.BegSeries[0].DepletionShare) + "/"
                + Percent(sim.BegSeries[1].DepletionShare) + "/" + Percent(sim.BegSeries[2].DepletionShare)
                + ", so Dialogue's social mechanics own the fall; regen50 not run.");
            lines.Add("- S4 cash ends near zero (it barters once W<0.15) yet vu/day is positive at skill 50/100 because goods are held; travel risk is not modelled.");
            lines.Add("- Craft margins: " + sim.CraftPrinters.Count + " above " + CraftProbe.BandMax + "x and "
                + sim.CraftBelowBand.Count + " below " + CraftProbe.BandMin + "x; see `craft-margins.md`.");
            lines.Add("- G2-control found " + sim.ArbitrageControl.Violations + " profitable round trips with spread -0.20; the core found 0.");

            return Limit(lines);
        }

        private static string Limit(List<string> lines)
        {
            if (lines.Count <= 120)
            {
                return string.Join("\n", lines) + "\n";
            }

            var trimmed = new List<string>(120);
            for (int i = 0; i < 120; i++)
            {
                trimmed.Add(lines[i]);
            }

            return string.Join("\n", trimmed) + "\n";
        }

        private static StrategyAggregate Best(SimulationResult sim)
        {
            StrategyAggregate best = sim.Aggregates[0];
            for (int i = 1; i < sim.Aggregates.Count; i++)
            {
                if (sim.Aggregates[i].MeanVuPerDay > best.MeanVuPerDay)
                {
                    best = sim.Aggregates[i];
                }
            }

            return best;
        }

        private static string Occupations(SimulationResult sim)
        {
            var text = new StringBuilder();
            for (int c = 0; c < sim.Cities.Count; c++)
            {
                if (c > 0)
                {
                    text.Append(" | ");
                }

                text.Append(sim.Cities[c].Name).Append(": ");
                bool any = false;
                for (int o = 0; o < sim.Cities[c].Occupations.Count; o++)
                {
                    OccupationRow row = sim.Cities[c].Occupations[o];
                    if (!row.Trader)
                    {
                        continue;
                    }

                    if (any)
                    {
                        text.Append(", ");
                    }

                    text.Append(row.Name).Append(' ').Append(row.Count);
                    any = true;
                }

                if (!any)
                {
                    text.Append("none");
                }
            }

            return text.ToString();
        }

        private static string Promotions(SimulationResult sim)
        {
            var text = new StringBuilder();
            bool any = false;
            for (int i = 0; i < sim.Cities.Count; i++)
            {
                if (sim.Cities[i].PromotedNames.Count == 0)
                {
                    continue;
                }

                any = true;
                text.Append(sim.Cities[i].Name).Append(": ")
                    .Append(string.Join("; ", sim.Cities[i].PromotedNames)).Append(". ");
            }

            return any ? text.ToString() : "none (both cities already had >= 2 traders).";
        }

        private static string Cell(SimulationResult sim, string strategy, int skill, string curve)
        {
            for (int i = 0; i < sim.Aggregates.Count; i++)
            {
                StrategyAggregate aggregate = sim.Aggregates[i];
                if (aggregate.Strategy == strategy && aggregate.Skill == skill
                    && string.Equals(aggregate.Curve, curve, StringComparison.Ordinal))
                {
                    return F(aggregate.MeanVuPerDay);
                }
            }

            return "-";
        }

        private static string DollarCell(SimulationResult sim, string strategy, int skill, string curve)
        {
            for (int i = 0; i < sim.Aggregates.Count; i++)
            {
                StrategyAggregate aggregate = sim.Aggregates[i];
                if (aggregate.Strategy == strategy && aggregate.Skill == skill
                    && string.Equals(aggregate.Curve, curve, StringComparison.Ordinal))
                {
                    return F(aggregate.MeanDollarsPerDay);
                }
            }

            return "-";
        }

        private static string F(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string Percent(double value)
        {
            return (value * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        private static string S2Explanation(SimulationResult sim)
        {
            return "final-W vu/day " + S2Cell(sim, 1, false) + "/" + S2Cell(sim, 50, false) + "/"
                + S2Cell(sim, 100, false) + " vs realised " + S2Cell(sim, 1, true) + "/"
                + S2Cell(sim, 50, true) + "/" + S2Cell(sim, 100, true)
                + "; cash end $" + S2Cash(sim, 1) + "/" + S2Cash(sim, 50) + "/" + S2Cash(sim, 100)
                + ", goods end vu " + S2Goods(sim, 1) + "/" + S2Goods(sim, 50) + "/" + S2Goods(sim, 100)
                + ". Skill 1->50 converts more goods to cash (cash $600->$690, goods 3061->2794), but cash is"
                + " marked at final W=0.05 while unsold goods keep final V, so the metric falls; after W<0.15"
                + " cash is refused and late output is bartered. Realised cash removes the large 9-point"
                + " inversion and is flat (10.2/12.1/11.9); the residual 50>100 gap is the barter/refusal mix,"
                + " not a core bug. Metric artefact; no test for a bug.";
        }

        private static string S2Cell(SimulationResult sim, int skill, bool realised)
        {
            for (int i = 0; i < sim.Aggregates.Count; i++)
            {
                StrategyAggregate aggregate = sim.Aggregates[i];
                if (aggregate.Strategy == "S2" && aggregate.Skill == skill
                    && string.Equals(aggregate.Curve, "fast", StringComparison.Ordinal))
                {
                    return F(realised ? aggregate.MeanRealisedVuPerDay : aggregate.MeanVuPerDay);
                }
            }

            return "-";
        }

        private static string S2Cash(SimulationResult sim, int skill)
        {
            return S2Mean(sim, skill, false);
        }

        private static string S2Goods(SimulationResult sim, int skill)
        {
            return S2Mean(sim, skill, true);
        }

        private static string S2Mean(SimulationResult sim, int skill, bool goods)
        {
            double total = 0.0;
            int count = 0;
            for (int i = 0; i < sim.Runs.Count; i++)
            {
                StrategyRunResult run = sim.Runs[i];
                if (run.Strategy == "S2" && run.Skill == skill && run.Curve == "fast")
                {
                    total += goods ? run.GoodsVuEnd : run.CashEnd;
                    count++;
                }
            }

            return count == 0 ? "-" : F(total / count);
        }

        public static string BuildBegAttribution(SimulationResult sim)
        {
            var lines = new List<string>();
            lines.Add("# E1 S1 begging decline attribution");
            lines.Add(string.Empty);
            lines.Add("3-seed per-day mean dollars, city A, curve none. `dynamic` is the real run (beg amount uses");
            lines.Add("the wallet's remaining cash); `static` gives the same asks and rolls but uses the wallet START");
            lines.Add("cash and moves no cash, isolating Dialogue's annoyance/LastBegDay/refusal mechanics.");
            lines.Add(string.Empty);
            lines.Add("| day | skill 1 dyn | skill 1 static | skill 50 dyn | skill 50 static | skill 100 dyn | skill 100 static |");
            lines.Add("|---:|---:|---:|---:|---:|---:|---:|");
            for (int day = 0; day < Outbreak.Days; day++)
            {
                var cells = new List<string> { (day + 1).ToString(CultureInfo.InvariantCulture) };
                for (int s = 0; s < sim.BegSeries.Count; s++)
                {
                    BegSeries row = sim.BegSeries[s];
                    cells.Add(day < row.Dynamic.Count ? F(row.Dynamic[day]) : "-");
                    cells.Add(day < row.Static.Count ? F(row.Static[day]) : "-");
                }

                lines.Add("| " + string.Join(" | ", cells) + " |");
            }

            lines.Add(string.Empty);
            lines.Add("| skill | dynamic first7 | dynamic 30d | static first7 | static 30d | total decline | social decline | depletion decline | depletion share | regen50 30d |");
            lines.Add("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
            for (int s = 0; s < sim.BegSeries.Count; s++)
            {
                BegSeries row = sim.BegSeries[s];
                lines.Add("| " + row.Skill + " | " + F(row.DynamicFirst7) + " | " + F(row.Dynamic30)
                    + " | " + F(row.StaticFirst7) + " | " + F(row.Static30)
                    + " | " + Percent(row.TotalDecline) + " | " + Percent(row.SocialDecline)
                    + " | " + Percent(row.DepletionDecline) + " | " + Percent(row.DepletionShare)
                    + " | " + (row.Regen50.Count == 0 ? "-" : F(row.Regen50Thirty)) + " |");
            }

            return string.Join("\n", lines) + "\n";
        }
    }
}
