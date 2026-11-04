// Scenario group: crop production, rations, seed sustainability and the deliberate control.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Zombera.Farming;
using Zombera.Needs;

namespace Zombera.OfflineFarming.Lab
{
    internal sealed partial class ScenarioRunner
    {
        private ScenarioResult CropMix()
        {
            const int plots = 10;
            const int days = 60;
            var cooked = new Dictionary<string, double>(StringComparer.Ordinal);
            var raw = new Dictionary<string, double>(StringComparer.Ordinal);
            var sb = new StringBuilder();
            sb.AppendLine("| Crop | Cooked kcal/plot/day | vs potato | Raw-eaten kcal/plot/day | vs potato | Inside 1/3–3× potato |");
            sb.AppendLine("|---|---:|---:|---:|---:|:---:|");

            var potato = 0.0;
            var potatoRaw = 0.0;
            for (var i = 0; i < AllCrops.Length; i++)
            {
                var crop = AllCrops[i];
                var run = ProductionRun(Repeat(crop, plots), days);
                var calories = run.CookedKcal / (plots * (double)days);
                var rawCalories = run.HarvestedRawKcal / (plots * (double)days);
                cooked[crop] = calories;
                raw[crop] = rawCalories;
                if (i == 0)
                {
                    potato = calories;
                    potatoRaw = rawCalories;
                }
            }

            var passed = true;
            for (var i = 0; i < AllCrops.Length; i++)
            {
                var crop = AllCrops[i];
                var ratio = potato > 0.0 ? cooked[crop] / potato : 0.0;
                var rawRatio = potatoRaw > 0.0 ? raw[crop] / potatoRaw : 0.0;
                var inside = ratio >= 1.0 / 3.0 && ratio <= 3.0;
                passed &= inside;
                sb.AppendLine("| " + crop + " | " + F(cooked[crop], 1) + " | " + F(ratio, 2) + "× | "
                    + F(raw[crop], 1) + " | " + F(rawRatio, 2) + "× | " + (inside ? "yes" : "**no**") + " |");
            }

            var mixedRun = ProductionRun(MixedPlan(plots, AllCrops, _seed), days);
            var mixed = mixedRun.CookedKcal / (plots * (double)days);
            var mixedRaw = mixedRun.HarvestedRawKcal / (plots * (double)days);
            var mixedRatio = potato > 0.0 ? mixed / potato : 0.0;
            var mixedRawRatio = potatoRaw > 0.0 ? mixedRaw / potatoRaw : 0.0;
            sb.AppendLine("| even mix | " + F(mixed, 1) + " | " + F(mixedRatio, 2) + "× | "
                + F(mixedRaw, 1) + " | " + F(mixedRawRatio, 2) + "× | — |");
            sb.AppendLine("| **Verdict** | | | | | " + (passed ? "**PASS**" : "**FAIL**") + " |");

            var detail = "Crop alone on 10 watered plots for 60 days, cooked instantly with the recipe ratios; no people eating."
                + " Raw-eaten values the same harvest at each crop's foods.json kcal.\n\n" + sb;

            return new ScenarioResult
            {
                Name = "crop-mix",
                Passed = passed,
                Key = "potato " + F(potato, 1) + " cooked, " + F(potatoRaw, 1) + " raw kcal/plot/day; ratios "
                    + RatioSummary(cooked, potato),
                Detail = detail
            };
        }

        private ScenarioResult HalfRations()
        {
            var spec = NewSpec("half-rations", 60);
            spec.Ration = RationPolicy.Half;
            spec.StartingFood.Add(new FoodStock { ItemId = "food_rice_bag", Unlimited = true });
            var run = Run(spec);

            var startKg = (double)spec.HealthyKg;
            var endKg = run.MeanEndKg();
            var rate = (startKg - endKg) / spec.Days;
            var passed = rate >= 0.2 && rate <= 0.35;

            var sb = new StringBuilder();
            sb.AppendLine("| Measure | Value | Expectation | Result |");
            sb.AppendLine("|---|---:|---|:---:|");
            sb.AppendLine("| Mean start weight | " + F(startKg, 2) + " kg | — | — |");
            sb.AppendLine("| Mean end weight | " + F(endKg, 2) + " kg (" + F(run.MeanEndPercent(), 1) + "%) | — | — |");
            sb.AppendLine("| Loss per day | " + F(rate, 3) + " kg/day | 0.20–0.35 | " + (passed ? "**PASS**" : "**FAIL**") + " |");
            sb.AppendLine("| Deaths | " + run.Deaths + " | 0 | " + (run.Deaths == 0 ? "yes" : "**no**") + " |");

            return new ScenarioResult
            {
                Name = "half-rations",
                Passed = passed && run.Deaths == 0,
                Key = F(rate, 3) + " kg/day (target 0.20–0.35), end " + F(endKg, 2) + " kg",
                Detail = sb.ToString()
            };
        }

        private ScenarioResult SeedSustainable()
        {
            var plan = new List<string>();
            for (var i = 0; i < AllCrops.Length; i++)
            {
                plan.Add(AllCrops[i]);
                plan.Add(AllCrops[i]);
            }

            var spec = NewSpec("seed-sustainable", 60);
            spec.CropPlan = plan.ToArray();
            spec.TrackSeeds = true;
            spec.StartingSeeds = 4;
            var run = Run(spec);

            var sb = new StringBuilder();
            sb.AppendLine("| Crop | Seeds at start | Lowest seeds held | Seeds at day 60 | Never 0 |");
            sb.AppendLine("|---|---:|---:|---:|:---:|");
            var passed = true;
            var worst = int.MaxValue;
            for (var i = 0; i < AllCrops.Length; i++)
            {
                CropDef def;
                _data.Crops.TryGet(AllCrops[i], out def);
                int endCount;
                run.Seeds.TryGetValue(def.SeedItemId, out endCount);
                int minimum;
                run.MinSeeds.TryGetValue(def.SeedItemId, out minimum);
                var neverZero = minimum > 0;
                passed &= neverZero;
                if (minimum < worst)
                {
                    worst = minimum;
                }

                sb.AppendLine("| " + AllCrops[i] + " | " + spec.StartingSeeds + " | " + minimum + " | " + endCount + " | " + (neverZero ? "yes" : "**no**") + " |");
            }

            sb.AppendLine("| **Verdict** | | | | " + (passed ? "**PASS**" : "**FAIL**") + " |");

            return new ScenarioResult
            {
                Name = "seed-sustainable",
                Passed = passed,
                Key = "lowest seed count over 60 days = " + (worst == int.MaxValue ? "n/a" : worst.ToString(CultureInfo.InvariantCulture)) + " (must stay above 0)",
                Detail = "Two plots per crop, 4 seeds per crop, replanting every harvest.\n\n" + sb
            };
        }

        private ScenarioResult ControlMustFail()
        {
            var rows = Sweep(1, true, true, true);
            var lowest = LowestHolding98(rows);
            var targetHeld = lowest == 4 || lowest == 5;
            var detail = "Control: the same plots-needed sweep (including " + StartingFoodText
                + ") with each harvest halved. The 4-or-5 assertion must fail here.\n\n"
                + SweepTable(rows)
                + "\nLowest count holding 98% with halved yield: **" + LowestText(lowest) + "**. 4-or-5 target: "
                + (targetHeld ? "**HELD — lab is broken**" : "**failed as required**") + ".\n";

            return new ScenarioResult
            {
                Name = "control-must-fail",
                Passed = !targetHeld,
                Key = "halved-yield lowest = " + LowestText(lowest) + "; 4-or-5 target " + (targetHeld ? "HELD (lab broken)" : "failed as required"),
                Detail = detail
            };
        }
    }
}
