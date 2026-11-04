// Scenario definitions and expectations for the farming balance lab. Numbers here are scenario
// inputs, never rules: every growth, yield, burn, hydration and eat decision comes from Core.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Zombera.Farming;
using Zombera.Needs;

namespace Zombera.OfflineFarming.Lab
{
    internal sealed class ScenarioResult
    {
        public string Name;
        public bool Passed;
        public string Key;
        public string Detail;
    }

    internal sealed class SweepRow
    {
        public int PlotsPerPerson;
        public float MeanPercent;
        public float MinPercent;
        public int Deaths;
    }

    internal sealed partial class ScenarioRunner
    {
        private const double NoFoodTargetDays = 66.0;
        private const double NoWaterTargetDays = 4.25;
        private const double TargetBand = 0.05;
        private const double StartingFoodDays = 6.0;
        private const double StartingFoodKcalPerDay = 2000.0;
        private const string StartingFoodItemId = "food_canned";

        private static readonly string[] AllCrops = { "potato", "carrot", "corn", "tomato" };

        private static readonly string StartingFoodText =
            "6 game days of starting food per person (food_canned, 2,000 kcal/day)";

        private readonly LabData _data;
        private readonly int _seed;

        public ScenarioRunner(LabData data, int seed)
        {
            _data = data;
            _seed = seed;
        }

        public List<ScenarioResult> RunAll()
        {
            var results = new List<ScenarioResult>();
            results.Add(NoFood());
            results.Add(NoWater());
            results.Add(LootOnly());
            results.Add(PlotsNeeded());
            results.Add(PlotsNeededDry());
            results.Add(PlotsLevel100());
            results.Add(CropMix());
            results.Add(HalfRations());
            results.Add(SeedSustainable());
            results.Add(ControlMustFail());
            return results;
        }

        private ScenarioResult NoFood()
        {
            var spec = NewSpec("no-food", 100);
            var run = Run(spec);
            var lower = NoFoodTargetDays * (1.0 - TargetBand);
            var upper = NoFoodTargetDays * (1.0 + TargetBand);

            var sb = new StringBuilder();
            sb.AppendLine("| Person | Death day | Inside " + F(lower, 2) + "–" + F(upper, 2) + " |");
            sb.AppendLine("|---|---:|:---:|");
            var sum = 0.0;
            var allDead = true;
            var allInside = true;
            for (var i = 0; i < run.People.Count; i++)
            {
                var day = run.People[i].DeathDay;
                var dead = day >= 0.0;
                var inside = dead && day >= lower && day <= upper;
                allDead &= dead;
                allInside &= inside;
                if (dead)
                {
                    sum += day;
                }

                sb.AppendLine("| P" + (i + 1) + " | " + (dead ? F(day, 2) : "alive") + " | " + (inside ? "yes" : "**no**") + " |");
            }

            var mean = allDead ? sum / run.People.Count : double.NaN;
            sb.AppendLine("| **All** | **" + (allDead ? "mean " + F(mean, 2) + " d" : "not all dead") + "** | " + (allDead && allInside ? "**PASS**" : "**FAIL**") + " |");

            return new ScenarioResult
            {
                Name = "no-food",
                Passed = allDead && allInside,
                Key = (allDead ? "mean death day " + F(mean, 2) + " d" : "not all dead") + " (target " + F(lower, 2) + "–" + F(upper, 2) + ")",
                Detail = sb.ToString()
            };
        }

        private ScenarioResult NoWater()
        {
            var spec = NewSpec("no-water", 20);
            spec.UnlimitedWater = false;
            spec.WaterItems = 0;
            spec.StartingFood.Add(new FoodStock { ItemId = "food_rice_bag", Unlimited = true });
            var run = Run(spec);
            var lower = NoWaterTargetDays * (1.0 - TargetBand);
            var upper = NoWaterTargetDays * (1.0 + TargetBand);

            var sb = new StringBuilder();
            sb.AppendLine("| Person | Death day | Inside " + F(lower, 2) + "–" + F(upper, 2) + " |");
            sb.AppendLine("|---|---:|:---:|");
            var sum = 0.0;
            var allDead = true;
            var allInside = true;
            for (var i = 0; i < run.People.Count; i++)
            {
                var day = run.People[i].DeathDay;
                var dead = day >= 0.0;
                var inside = dead && day >= lower && day <= upper;
                allDead &= dead;
                allInside &= inside;
                if (dead)
                {
                    sum += day;
                }

                sb.AppendLine("| P" + (i + 1) + " | " + (dead ? F(day, 2) : "alive") + " | " + (inside ? "yes" : "**no**") + " |");
            }

            var mean = allDead ? sum / run.People.Count : double.NaN;
            sb.AppendLine("| **All** | **" + (allDead ? "mean " + F(mean, 2) + " d" : "not all dead") + "** | " + (allDead && allInside ? "**PASS**" : "**FAIL**") + " |");

            return new ScenarioResult
            {
                Name = "no-water",
                Passed = allDead && allInside,
                Key = (allDead ? "mean death day " + F(mean, 2) + " d" : "not all dead") + " (target " + F(lower, 2) + "–" + F(upper, 2) + ")",
                Detail = sb.ToString()
            };
        }

        private ScenarioResult LootOnly()
        {
            var spec = NewSpec("loot-only", 100);
            spec.WatchItem = "food_canned";
            spec.StartingFood.Add(new FoodStock { ItemId = "food_canned", Quantity = 40 });
            var run = Run(spec);

            var dayThirty = FindDay(run, 30);
            var emptyDay = FindWatchEmptyDay(run);
            var percentAtThirty = dayThirty == null ? 0f : dayThirty.MeanHealthyPercent;
            var aliveAtThirty = dayThirty == null ? 0 : dayThirty.Alive;
            var ranOut = emptyDay > 0;
            var fell = percentAtThirty < 99f;
            var nobodyDead = aliveAtThirty == spec.People;

            var sb = new StringBuilder();
            sb.AppendLine("| Measure | Value | Expectation | Result |");
            sb.AppendLine("|---|---:|---|:---:|");
            sb.AppendLine("| Canned empty day | " + (ranOut ? F(emptyDay, 0) : "never") + " | runs out | " + (ranOut ? "yes" : "**no**") + " |");
            sb.AppendLine("| Day-30 mean weight | " + F(percentAtThirty, 1) + "% | falls below 99% | " + (fell ? "yes" : "**no**") + " |");
            sb.AppendLine("| Deaths by day 30 | " + (spec.People - aliveAtThirty) + " | 0 | " + (nobodyDead ? "yes" : "**no**") + " |");
            sb.AppendLine("| **Verdict** | | | " + (ranOut && fell && nobodyDead ? "**PASS**" : "**FAIL**") + " |");

            return new ScenarioResult
            {
                Name = "loot-only",
                Passed = ranOut && fell && nobodyDead,
                Key = "canned empty day " + (ranOut ? F(emptyDay, 0) : "never") + "; day-30 weight " + F(percentAtThirty, 1) + "%; deaths by 30 = " + (spec.People - aliveAtThirty),
                Detail = sb.ToString()
            };
        }

        private ScenarioResult PlotsNeeded()
        {
            var rows = Sweep(1, true, true, false);
            var lowest = LowestHolding98(rows);
            var passed = lowest == 4 || lowest == 5;
            var detail = "Potato only, roasted, Farming 1, watered, 60 days, average activity, 4 people, "
                + StartingFoodText + ".\n\n"
                + SweepTable(rows)
                + "\nLowest count holding at least 98% of healthy: **" + (lowest < 0 ? "none in 1–10" : lowest.ToString(CultureInfo.InvariantCulture)) + "**.\n";

            return new ScenarioResult
            {
                Name = "plots-needed",
                Passed = passed,
                Key = "lowest plots/person holding 98% = " + (lowest < 0 ? "none in 1–10" : lowest.ToString(CultureInfo.InvariantCulture)) + " (target 4 or 5)",
                Detail = detail
            };
        }

        private ScenarioResult PlotsNeededDry()
        {
            var roasted = Sweep(1, false, true, false);
            var raw = Sweep(1, false, false, false);
            var detail = "Unwatered potato, 60 days, average activity, 4 people, " + StartingFoodText + ". Reported only.\n\n"
                + "**Roasted**\n\n" + SweepTable(roasted)
                + "\n**Raw**\n\n" + SweepTable(raw);

            return new ScenarioResult
            {
                Name = "plots-needed-dry",
                Passed = true,
                Key = "reported only — lowest roasted " + LowestLabel(roasted) + ", raw " + LowestLabel(raw),
                Detail = detail
            };
        }

        private ScenarioResult PlotsLevel100()
        {
            var levelOne = Sweep(1, true, true, false);
            var levelHundred = Sweep(100, true, true, false);
            var lowestOne = LowestHolding98(levelOne);
            var lowestHundred = LowestHolding98(levelHundred);
            var passed = lowestHundred > 0 && lowestOne > 0 && lowestHundred < lowestOne;
            var detail = "Same as plots-needed at Farming 100, including " + StartingFoodText + ".\n\n"
                + "**Farming 100**\n\n" + SweepTable(levelHundred)
                + "\nLowest at level 1: **" + LowestText(lowestOne) + "**, at level 100: **" + LowestText(lowestHundred) + "**.\n";

            return new ScenarioResult
            {
                Name = "plots-level-100",
                Passed = passed,
                Key = "lowest at level 100 = " + LowestText(lowestHundred) + " vs level 1 = " + LowestText(lowestOne),
                Detail = detail
            };
        }

        private ScenarioSpec NewSpec(string name, int days)
        {
            return new ScenarioSpec
            {
                Name = name,
                Days = days,
                People = 4,
                UnlimitedWater = true
            };
        }

        private SimulationResult Run(ScenarioSpec spec)
        {
            return new Simulation(spec, _data).Run();
        }

        private SimulationResult ProductionRun(string[] plan, int days)
        {
            var spec = new ScenarioSpec
            {
                Name = "production",
                People = 0,
                CropPlan = plan,
                Days = days,
                Watered = true,
                Cook = true,
                UnlimitedWater = true
            };

            return Run(spec);
        }

        private List<SweepRow> Sweep(int farmingLevel, bool watered, bool cook, bool halfYield)
        {
            var rows = new List<SweepRow>();
            for (var plotsPerPerson = 1; plotsPerPerson <= 10; plotsPerPerson++)
            {
                var spec = new ScenarioSpec
                {
                    Name = "sweep",
                    People = 4,
                    CropPlan = Repeat("potato", 4 * plotsPerPerson),
                    FarmingLevel = farmingLevel,
                    Watered = watered,
                    Cook = cook,
                    HalfYield = halfYield,
                    Days = 60,
                    UnlimitedWater = true
                };
                AddStartingFood(spec);

                var run = Run(spec);
                var minimum = float.MaxValue;
                var sum = 0f;
                for (var i = 0; i < run.People.Count; i++)
                {
                    var percent = run.People[i].Alive ? BodyModel.PercentOfHealthy(run.People[i].Body) : 0f;
                    sum += percent;
                    if (percent < minimum)
                    {
                        minimum = percent;
                    }
                }

                rows.Add(new SweepRow
                {
                    PlotsPerPerson = plotsPerPerson,
                    MeanPercent = sum / run.People.Count,
                    MinPercent = minimum,
                    Deaths = run.Deaths
                });
            }

            return rows;
        }

        /// <summary>
        /// Six game days of food per person so the first harvest wait is not measured as a farm
        /// shortfall. Quantity is in food_canned units at the shipped 400 kcal each.
        /// </summary>
        private void AddStartingFood(ScenarioSpec spec)
        {
            FoodValue canned;
            if (!_data.Foods.TryGet(StartingFoodItemId, out canned) || canned.Kcal <= 0f)
            {
                return;
            }

            var quantity = spec.People * StartingFoodDays * StartingFoodKcalPerDay / (double)canned.Kcal;
            spec.StartingFood.Add(new FoodStock { ItemId = StartingFoodItemId, Quantity = quantity });
        }

        private static int LowestHolding98(List<SweepRow> rows)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Deaths == 0 && rows[i].MeanPercent >= 98f)
                {
                    return rows[i].PlotsPerPerson;
                }
            }

            return -1;
        }

        private static string SweepTable(List<SweepRow> rows)
        {
            var sb = new StringBuilder();
            sb.AppendLine("| Plots/person | End weight % (mean) | Min person % | Deaths | Holds ≥98% |");
            sb.AppendLine("|---:|---:|---:|---:|:---:|");
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var holds = row.Deaths == 0 && row.MeanPercent >= 98f;
                sb.AppendLine("| " + row.PlotsPerPerson + " | " + F(row.MeanPercent, 2) + " | " + F(row.MinPercent, 2) + " | " + row.Deaths + " | " + (holds ? "yes" : "no") + " |");
            }

            return sb.ToString();
        }

        private static DaySnapshot FindDay(SimulationResult run, int day)
        {
            for (var i = 0; i < run.Days.Count; i++)
            {
                if (run.Days[i].Day == day)
                {
                    return run.Days[i];
                }
            }

            return null;
        }

        private static double FindWatchEmptyDay(SimulationResult run)
        {
            for (var i = 0; i < run.Days.Count; i++)
            {
                if (run.Days[i].WatchQuantity == 0.0)
                {
                    return run.Days[i].Day;
                }
            }

            return -1.0;
        }

        private static string[] Repeat(string cropId, int count)
        {
            var plan = new string[count];
            for (var i = 0; i < count; i++)
            {
                plan[i] = cropId;
            }

            return plan;
        }

        /// <summary>Fixed-seed shuffle decides only which crop gets the odd plots in an even mix.</summary>
        private static string[] MixedPlan(int count, string[] crops, int seed)
        {
            var order = new List<string>(crops);
            var random = new Random(seed);
            for (var i = order.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                var swap = order[i];
                order[i] = order[j];
                order[j] = swap;
            }

            var plan = new string[count];
            for (var i = 0; i < count; i++)
            {
                plan[i] = order[i % order.Count];
            }

            return plan;
        }

        private static string RatioSummary(Dictionary<string, double> values, double potato)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < AllCrops.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(", ");
                }

                sb.Append(AllCrops[i]).Append(' ').Append(F(values[AllCrops[i]] / potato, 2)).Append('×');
            }

            return sb.ToString();
        }

        private static string LowestLabel(List<SweepRow> rows)
        {
            return LowestText(LowestHolding98(rows));
        }

        private static string LowestText(int lowest)
        {
            return lowest < 0 ? "none in 1–10" : lowest.ToString(CultureInfo.InvariantCulture);
        }

        private static string F(double value, int digits)
        {
            return value.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
    }
}
