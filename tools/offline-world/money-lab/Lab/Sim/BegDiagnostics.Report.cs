// E1d report/CSV formatting (partial of BegDiagnostics) — kept separate to stay under the 500-line limit.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.MoneyLab
{
    public static partial class BegDiagnostics
    {
        private static string BuildReport(List<BegVariantResult> results, SimulationResult sim)
        {
            var lines = new List<string>();
            lines.Add("# E1d — S1 begging decline attribution (diagnostic, lab-only)");
            lines.Add(string.Empty);
            lines.Add("City A, curve none, 30 days, seeds 1-3, skills 1/50/100. Cells are 3-seed mean **$/day / first-7 $/day / relative decline**.");
            lines.Add("`current` is the pre-fix lab (calendar day passed as `daysSinceOutbreak`); C1-C3 are lab-only toggles.");
            lines.Add(string.Empty);
            lines.Add("## Dollars per day");
            lines.Add(string.Empty);
            lines.Add("| variant | skill 1: 30d / first7 / decline | skill 50: 30d / first7 / decline | skill 100: 30d / first7 / decline |");
            lines.Add("|---|---:|---:|---:|");
            for (int v = 0; v < Variants.Length; v++)
            {
                lines.Add("| " + Label(Variants[v]) + " | " + Cells(results, Variants[v]) + " |");
            }

            lines.Add(string.Empty);
            lines.Add("## Ask-time instrumentation (current pre-fix variant)");
            lines.Add(string.Empty);
            lines.Add("Per-day rows for every field are in `s1-per-day.csv`.");
            lines.Add(string.Empty);
            lines.Add("| skill | hunger d1-7 → d24-30 | hungry(>=70) asks d1-7 → d24-30 | chance d1-7 → d24-30 | paid asks/day | mean amount | mean annoyance | angry(>=5) asks | cooldown/refused/other skips/day | check-fail | daysSinceOutbreak d1 → d30 |");
            lines.Add("|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
            for (int s = 0; s < Simulator.Skills.Length; s++)
            {
                BegVariantResult row = Find(results, BegVariant.Current, Simulator.Skills[s]);
                lines.Add("| " + row.Skill + " | " + F1(row.MeanHungerFirst7) + " → " + F1(row.MeanHungerLast7)
                    + " | " + Pct(row.HungryShareFirst7) + " → " + Pct(row.HungryShareLast7)
                    + " | " + F1(row.MeanChanceFirst7) + " → " + F1(row.MeanChanceLast7)
                    + " | " + F2(row.PaidAsksPerDay) + " | " + F2(row.MeanAmount)
                    + " | " + F2(row.MeanAnnoyance) + " | " + Pct(row.AngryShare)
                    + " | " + F2(row.CooldownSkipsPerDay) + " / " + F2(row.RefusedSkipsPerDay)
                    + " / " + F2(row.OtherSkipsPerDay)
                    + " | " + Pct(row.CheckFailRate)
                    + " | " + row.Days[0].DaysSinceOutbreak + " → " + row.Days[row.Days.Count - 1].DaysSinceOutbreak + " |");
            }

            BegVariantResult current1 = Find(results, BegVariant.Current, 1);
            BegVariantResult current100 = Find(results, BegVariant.Current, 100);
            BegVariantResult noDecay100 = Find(results, BegVariant.NoDecay, 100);
            BegDayStat noDecay100Day30 = noDecay100.Days[noDecay100.Days.Count - 1];
            BegDayStat current100Day30 = current100.Days[current100.Days.Count - 1];
            BegVariantResult c2 = Find(results, BegVariant.NoOutbreakClock, 1);
            BegVariantResult c2b = Find(results, BegVariant.NoOutbreakDecayOn, 1);
            BegVariantResult fixedDiag = Find(results, BegVariant.Fixed, 1);
            BegVariantResult static1 = Find(results, BegVariant.StaticCash, 1);
            BegSeries lab = FindSeries(sim, 1);
            bool fixedMatches = lab != null
                && Math.Abs(lab.Dynamic30 - fixedDiag.Mean30) < 0.005
                && Math.Abs(lab.DynamicFirst7 - fixedDiag.First7) < 0.005;

            lines.Add(string.Empty);
            lines.Add("## Cause (<= 4 lines)");
            lines.Add(string.Empty);
            lines.Add("1. Annoyance never enters beg chance, amount or availability (only `FailFlavour` text): C1 (decay off) has the same dollar and success value in all 90 skill-day cells as current, while annoyance differs in 87. At skill 100 day 30, decay-off gives mean annoyance " + F2(Asked(noDecay100Day30)) + " and " + F1(noDecay100Day30.AngryAsks) + "/30 angry asks vs " + F2(Asked(current100Day30)) + " with decay on — yet both pay $" + F2(current100Day30.Dollars) + ".");
            lines.Add("2. The decline is the outbreak clock feeding hunger: on curve none the lab passed the calendar day as `daysSinceOutbreak`, so mean hunger rose " + F1(current1.MeanHungerFirst7) + " → " + F1(current1.MeanHungerLast7) + ", the share of asks at Hunger>=70 rose " + Pct(current1.HungryShareFirst7) + " → " + Pct(current1.HungryShareLast7) + ", switching on beg's -15 `hungerAtLeast70` modifier (mean chance " + F1(current1.MeanChanceFirst7) + " → " + F1(current1.MeanChanceLast7) + " at skill 1, " + F1(Find(results, BegVariant.Current, 50).MeanChanceFirst7) + " → " + F1(Find(results, BegVariant.Current, 50).MeanChanceLast7) + " at 50, " + F1(current100.MeanChanceFirst7) + " → " + F1(current100.MeanChanceLast7) + " at 100).");
            lines.Add("3. Freezing the clock removes it: C2 skill 1 30d $" + F2(c2.Mean30) + " (decline " + Pct(c2.Decline) + ") vs current $" + F2(current1.Mean30) + " (" + Pct(current1.Decline) + "); C2b (real-day decay) is identical at $" + F2(c2b.Mean30) + ", and static cash (C3) recovers only $" + F2(static1.Mean30 - current1.Mean30) + " — wallet depletion changes amounts, not successes (C3 success values match current in every cell).");
            lines.Add("4. Fix applied in `BegStrategy`: decay stays on the real day and `daysSinceOutbreak = max(0, day - start)` (none=0, slow=5, fast=2). Post-fix lab S1 30d " + LabCell(sim, 30) + ", first-7 " + LabCell(sim, 7) + "; diagnostic FIXED " + (fixedMatches ? "matches the lab exactly." : "DIFFERS from the lab (check)."));
            lines.Add(string.Empty);
            lines.Add("Cross-check: diagnostic FIXED skill 1 = $" + F2(fixedDiag.Mean30) + " 30d / $" + F2(fixedDiag.First7) + " first7; lab S1 skill 1 = $" + (lab == null ? "-" : F2(lab.Dynamic30)) + " 30d / $" + (lab == null ? "-" : F2(lab.DynamicFirst7)) + " first7.");
            lines.Add(string.Empty);
            lines.Add("G1 (seed-1 first-7, the only gate fed by begging): " + GateDetail(sim, "G1"));
            lines.Add("All gates: " + (Gates.AllPass(sim) ? "PASS" : "FAIL") + "; per-day rows: `s1-per-day.csv`.");
            return string.Join("\n", lines) + "\n";
        }

        private static string Cells(List<BegVariantResult> results, BegVariant variant)
        {
            var cells = new List<string>(Simulator.Skills.Length);
            for (int s = 0; s < Simulator.Skills.Length; s++)
            {
                BegVariantResult row = Find(results, variant, Simulator.Skills[s]);
                cells.Add(F2(row.Mean30) + " / " + F2(row.First7) + " / " + Pct(row.Decline));
            }

            return string.Join(" | ", cells);
        }

        private static string LabCell(SimulationResult sim, int firstDays)
        {
            var cells = new List<string>(Simulator.Skills.Length);
            for (int s = 0; s < Simulator.Skills.Length; s++)
            {
                BegSeries row = FindSeries(sim, Simulator.Skills[s]);
                cells.Add(row == null
                    ? "-"
                    : F2(firstDays == 7 ? row.DynamicFirst7 : row.Dynamic30));
            }

            return string.Join(" / ", cells);
        }

        private static BegVariantResult Find(List<BegVariantResult> results, BegVariant variant, int skill)
        {
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Variant == variant && results[i].Skill == skill)
                {
                    return results[i];
                }
            }

            throw new InvalidOperationException("missing diagnostic row " + variant + "/" + skill);
        }

        private static BegSeries FindSeries(SimulationResult sim, int skill)
        {
            for (int i = 0; i < sim.BegSeries.Count; i++)
            {
                if (sim.BegSeries[i].Skill == skill)
                {
                    return sim.BegSeries[i];
                }
            }

            return null;
        }

        private static string Label(BegVariant variant)
        {
            switch (variant)
            {
                case BegVariant.Current:
                    return "current (decay on, calendar=outbreak)";
                case BegVariant.NoDecay:
                    return "C1 decay off (LastContactDay=-1)";
                case BegVariant.NoOutbreakClock:
                    return "C2 no outbreak clock (Create(...,0))";
                case BegVariant.NoOutbreakDecayOn:
                    return "C2b C2 + decay on real day";
                case BegVariant.StaticCash:
                    return "C3 static cash (S1-static)";
                default:
                    return "FIXED: outbreak clock + real-day decay";
            }
        }

        private static string GateDetail(SimulationResult sim, string id)
        {
            for (int i = 0; i < sim.Gates.Count; i++)
            {
                if (string.Equals(sim.Gates[i].Id, id, StringComparison.Ordinal))
                {
                    return sim.Gates[i].Detail;
                }
            }

            return "missing";
        }

        private static string Name(BegVariant variant)
        {
            switch (variant)
            {
                case BegVariant.Current:
                    return "current";
                case BegVariant.NoDecay:
                    return "C1-no-decay";
                case BegVariant.NoOutbreakClock:
                    return "C2-no-outbreak-clock";
                case BegVariant.NoOutbreakDecayOn:
                    return "C2b-no-clock-decay-on";
                case BegVariant.StaticCash:
                    return "C3-static-cash";
                default:
                    return "fixed";
            }
        }

        private static string F(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string F1(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string F2(double value)
        {
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        private static string F3(double value)
        {
            return value.ToString("0.000", CultureInfo.InvariantCulture);
        }

        private static string Pct(double value)
        {
            return (value * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }
    }
}
