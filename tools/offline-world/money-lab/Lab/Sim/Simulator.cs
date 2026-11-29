// Runs every strategy x skill x curve x seed in a fixed order and aggregates the results.
using System;
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.Perception;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public static class Simulator
    {
        public static readonly int[] Skills = { 1, 50, 100 };
        public static readonly int[] Seeds = { 1, 2, 3 };
        public static readonly CollapseCurve[] Curves =
        {
            CollapseCurve.None, CollapseCurve.Slow, CollapseCurve.Fast
        };

        public static SimulationResult RunAll(
            ItemCatalog catalog,
            PriceModel prices,
            SocialOptionDefinition beg,
            PerceptionTuning perception)
        {
            WorldFactory.Build();
            var result = new SimulationResult();
            AddCities(result);
            AddAssumptions(result);

            for (int c = 0; c < Curves.Length; c++)
            {
                for (int s = 0; s < Skills.Length; s++)
                {
                    for (int seed = 1; seed <= 3; seed++)
                    {
                        result.Runs.Add(BegStrategy.Run(seed, Skills[s], Curves[c], prices, beg));
                    }
                }
            }

            for (int c = 0; c < Curves.Length; c++)
            {
                for (int s = 0; s < Skills.Length; s++)
                {
                    for (int seed = 1; seed <= 3; seed++)
                    {
                        result.Runs.Add(ScavengeStrategy.Run(seed, Skills[s], Curves[c], prices, catalog));
                    }
                }
            }

            for (int c = 0; c < Curves.Length; c++)
            {
                for (int s = 0; s < Skills.Length; s++)
                {
                    for (int seed = 1; seed <= 3; seed++)
                    {
                        result.Runs.Add(PickpocketStrategy.Run(seed, Skills[s], Curves[c], prices, perception));
                    }
                }
            }

            for (int s = 0; s < Skills.Length; s++)
            {
                for (int seed = 1; seed <= 3; seed++)
                {
                    result.Runs.Add(HaulerStrategy.Run(seed, Skills[s], prices, catalog));
                }
            }

            for (int c = 0; c < Curves.Length; c++)
            {
                for (int s = 0; s < Skills.Length; s++)
                {
                    for (int seed = 1; seed <= 3; seed++)
                    {
                        result.Runs.Add(FinesStrategy.Run(seed, Skills[s], Curves[c], prices));
                    }
                }
            }

            Aggregate(result);
            result.BegMeans = BegMeans(result);
            result.BegSeries = BuildBegSeries(result, prices, beg);
            result.Arbitrage = ArbitrageGate.Run(catalog, new CorePriceProbe(prices), 0xE1A1UL);
            result.ArbitrageControl = ArbitrageGate.Run(catalog, new ControlPriceProbe(prices), 0xE1C1UL);
            result.Census = OutbreakCensus.Run(out int g4Violations, out string firstG4);
            result.G4Violations = g4Violations;
            result.G4First = firstG4;
            SumAudit(result);
            CraftProbe.Run(result);
            result.Exploit = ExploitSearch.Run(prices);
            return result;
        }

        public static SimulationResult RunAgain(
            ItemCatalog catalog,
            PriceModel prices,
            SocialOptionDefinition beg,
            PerceptionTuning perception)
        {
            return RunAll(catalog, prices, beg, perception);
        }

        private static void Aggregate(SimulationResult result)
        {
            var keys = new List<string>();
            var map = new Dictionary<string, List<StrategyRunResult>>(StringComparer.Ordinal);
            for (int i = 0; i < result.Runs.Count; i++)
            {
                StrategyRunResult run = result.Runs[i];
                string key = run.Strategy + "|" + run.Skill + "|" + run.Curve;
                if (!map.TryGetValue(key, out List<StrategyRunResult> list))
                {
                    list = new List<StrategyRunResult>();
                    map[key] = list;
                    keys.Add(key);
                }

                list.Add(run);
            }

            for (int i = 0; i < keys.Count; i++)
            {
                List<StrategyRunResult> list = map[keys[i]];
                var aggregate = new StrategyAggregate { Strategy = list[0].Strategy, Skill = list[0].Skill, Curve = list[0].Curve };
                double vu = 0.0;
                double dollars = 0.0;
                double realised = 0.0;
                double jailed = 0.0;
                double fines = 0.0;
                for (int j = 0; j < list.Count; j++)
                {
                    vu += list[j].VuPerDay;
                    dollars += list[j].DollarsPerDay;
                    realised += list[j].RealisedVuPerDay;
                    jailed += list[j].Jailed;
                    fines += list[j].FinesDollars;
                }

                aggregate.MeanVuPerDay = vu / list.Count;
                aggregate.MeanDollarsPerDay = dollars / list.Count;
                aggregate.MeanRealisedVuPerDay = realised / list.Count;
                aggregate.MeanJailed = jailed / list.Count;
                aggregate.MeanFinesDollars = fines / list.Count;
                result.Aggregates.Add(aggregate);
            }
        }

        private static double[] BegMeans(SimulationResult result)
        {
            var means = new double[3];
            for (int s = 0; s < Skills.Length; s++)
            {
                for (int i = 0; i < result.Runs.Count; i++)
                {
                    StrategyRunResult run = result.Runs[i];
                    if (run.Strategy == "S1" && run.Seed == 1 && run.Skill == Skills[s]
                        && run.Curve == Outbreak.Name(CollapseCurve.None))
                    {
                        means[s] = run.First7DollarsPerDay;
                        break;
                    }
                }
            }

            return means;
        }

        private static List<BegSeries> BuildBegSeries(
            SimulationResult result,
            PriceModel prices,
            SocialOptionDefinition beg)
        {
            var series = new List<BegSeries>(Skills.Length);
            var anyDepletionDominates = false;
            for (int s = 0; s < Skills.Length; s++)
            {
                var row = new BegSeries { Skill = Skills[s] };
                row.Dynamic = DayMeans(DynamicRuns(result, Skills[s]));
                var staticRuns = new List<StrategyRunResult>(Seeds.Length);
                for (int seed = 1; seed <= 3; seed++)
                {
                    staticRuns.Add(BegStrategy.RunStatic(seed, Skills[s], CollapseCurve.None, prices, beg));
                }

                row.Static = DayMeans(staticRuns);
                row.DynamicFirst7 = Average(row.Dynamic, 7);
                row.Dynamic30 = Average(row.Dynamic, Outbreak.Days);
                row.StaticFirst7 = Average(row.Static, 7);
                row.Static30 = Average(row.Static, Outbreak.Days);
                row.TotalDecline = RelativeDecline(row.DynamicFirst7, row.Dynamic30);
                row.SocialDecline = RelativeDecline(row.StaticFirst7, row.Static30);
                row.DepletionDecline = row.TotalDecline - row.SocialDecline;
                row.DepletionShare = row.TotalDecline > 0.000001
                    ? row.DepletionDecline / row.TotalDecline
                    : 0.0;
                if (row.DepletionShare > 0.5)
                {
                    anyDepletionDominates = true;
                }

                series.Add(row);
            }

            if (anyDepletionDominates)
            {
                var faster = new EconomyTuning(0.95, 0.50, 0.50);
                for (int s = 0; s < series.Count; s++)
                {
                    var runs = new List<StrategyRunResult>(Seeds.Length);
                    for (int seed = 1; seed <= 3; seed++)
                    {
                        runs.Add(BegStrategy.Run(
                            seed, series[s].Skill, CollapseCurve.None, prices, beg, faster));
                    }

                    series[s].Regen50 = DayMeans(runs);
                    series[s].Regen50First7 = Average(series[s].Regen50, 7);
                    series[s].Regen50Thirty = Average(series[s].Regen50, Outbreak.Days);
                }
            }

            return series;
        }

        private static List<StrategyRunResult> DynamicRuns(SimulationResult result, int skill)
        {
            var runs = new List<StrategyRunResult>();
            for (int i = 0; i < result.Runs.Count; i++)
            {
                StrategyRunResult run = result.Runs[i];
                if (run.Strategy == "S1" && run.Skill == skill
                    && string.Equals(run.Curve, "none", StringComparison.Ordinal))
                {
                    runs.Add(run);
                }
            }

            return runs;
        }

        private static List<double> DayMeans(List<StrategyRunResult> runs)
        {
            var sums = new double[Outbreak.Days];
            var counts = new int[Outbreak.Days];
            for (int i = 0; i < runs.Count; i++)
            {
                List<double> days = runs[i].DailyDollars;
                for (int d = 0; d < days.Count && d < Outbreak.Days; d++)
                {
                    sums[d] += days[d];
                    counts[d]++;
                }
            }

            var means = new List<double>(Outbreak.Days);
            for (int d = 0; d < Outbreak.Days; d++)
            {
                means.Add(counts[d] == 0 ? 0.0 : sums[d] / counts[d]);
            }

            return means;
        }

        private static double Average(List<double> values, int days)
        {
            if (values.Count == 0 || days <= 0)
            {
                return 0.0;
            }

            double total = 0.0;
            int count = days < values.Count ? days : values.Count;
            for (int i = 0; i < count; i++)
            {
                total += values[i];
            }

            return total / count;
        }

        private static double RelativeDecline(double first7, double mean30)
        {
            return first7 > 0.000001 ? 1.0 - mean30 / first7 : 0.0;
        }

        private static void AddCities(SimulationResult result)
        {
            AddCity(result, WorldFactory.CityA);
            AddCity(result, WorldFactory.CityB);
        }

        private static void AddCity(SimulationResult result, CityRoster roster)
        {
            var city = new CitySummary
            {
                Name = roster.Settlement.Name,
                SettlementId = roster.Settlement.Id,
                AssignedHouses = roster.Settlement.AssignedHouses,
                PoolSize = roster.People.Count,
                Traders = roster.TraderCount,
                Promoted = roster.PromotedNames.Count,
                CenterX = roster.Settlement.CenterX,
                CenterZ = roster.Settlement.CenterZ
            };
            city.PromotedNames.AddRange(roster.PromotedNames);
            AddOccupations(city, roster);
            result.Cities.Add(city);
        }

        private static void AddOccupations(CitySummary city, CityRoster roster)
        {
            var map = new Dictionary<string, OccupationRow>(StringComparer.Ordinal);
            for (int i = 0; i < roster.People.Count; i++)
            {
                RosterEntry entry = roster.People[i];
                string name = entry.Person.Profile.Occupation ?? string.Empty;
                string key = (entry.IsTrader ? "1|" : "0|") + name;
                if (!map.TryGetValue(key, out OccupationRow row))
                {
                    row = new OccupationRow { Name = name, Trader = entry.IsTrader };
                    map[key] = row;
                }

                row.Count++;
            }

            city.Occupations.AddRange(map.Values);
            city.Occupations.Sort(CompareOccupations);
        }

        private static int CompareOccupations(OccupationRow left, OccupationRow right)
        {
            int byCount = right.Count.CompareTo(left.Count);
            if (byCount != 0)
            {
                return byCount;
            }

            int byTrader = right.Trader.CompareTo(left.Trader);
            return byTrader != 0 ? byTrader : string.CompareOrdinal(left.Name, right.Name);
        }

        private static void SumAudit(SimulationResult result)
        {
            for (int i = 0; i < result.Runs.Count; i++)
            {
                StrategyRunResult run = result.Runs[i];
                result.OkApplications += run.OkApplications;
                result.FailedApplications += run.FailedApplications;
                result.RestockRegen += run.RestockRegen;
                result.ConservationViolations += run.ConservationViolations;
                result.NegativeViolations += run.NegativeViolations;
                result.RollbackViolations += run.RollbackViolations;
                result.RestockFormulaViolations += run.RestockFormulaViolations;
                if (result.FirstViolation == null && run.FirstViolation != null)
                {
                    result.FirstViolation = run.Strategy + "/" + run.Skill + "/" + run.Curve + "/" + run.Seed
                        + ": " + run.FirstViolation;
                }
            }
        }

        private static void AddAssumptions(SimulationResult result)
        {
            result.Assumptions.Add("S1 amount uses the victim's REMAINING wallet cash; every other rule is Dialogue's EconomyRun (30 asks/day, nearest first, real SocialCheckModel + SocialConsequenceApplier).");
            result.Assumptions.Add("S1-static is a lab-only control: the same asks/rolls, amount uses the wallet START cash and no cash moves, isolating depletion from annoyance/LastBegDay/refusals.");
            result.Assumptions.Add("A 50%/day regen run is made only when wallet depletion owns >50% of the S1 decline; the core default stays 25%.");
            result.Assumptions.Add("S1 calibrates on city A (Deadspring), curve none, days 1-7, seed 1; the 30 nearest include Commercial traders, so their till is part of the amount (the gate still matches).");
            result.Assumptions.Add("S2 scavenge yields 1200 vu/day at quality 1; 1200 is Dialogue's SCAVENGE_REFERENCE assumption (60 x20), not a measured rate. Crafting's 47 new ids are priced for trading but are not in S2's loot pool.");
            result.Assumptions.Add("S2 reports both final-W vu/day (cash x W(end) + goods x V(end)) and realised vu/day (cash x W on the day received); barter output is not cash and stays in goods.");
            result.Assumptions.Add("S1/S2/S3/S5 act in city A; city B wallets still restock under the same curve. S4 is the only cross-city strategy (A slow, B fast).");
            result.Assumptions.Add("City B's pool is the next-nearest 200 people after city A's 200 (no duplicate person); Blackspring has only 104 assigned houses, so its pool reaches unregistered houses.");
            result.Assumptions.Add("S3 pickpocket uses Stealth's real ThieveryModel with light 0.5, behind the victim, no bystanders, victim Perception from PersonSkills; stolen goods fence at B x 0.60.");
            result.Assumptions.Add("S4 starts with $1000 and hauls up to 10 Food/Medical units/day; travel risk is not modelled; when W(c) < 0.15 it barters because cash is refused.");
            result.Assumptions.Add("S5 starts with $500; an arrest occurs on days 5,10,15,20,25,30 at stars 1,2,3,1,2,3; a failed payment is a jail, not debt.");
            result.Assumptions.Add("Net worth is cash x W(home city) + goods at mid V(home city); the home city is A for every strategy, including S4.");
            result.Assumptions.Add("G2 assumes unlimited NPC cash and stock so it tests the price model, not liquidity; it compares the round trip's ending cash to its starting cash.");
            result.Assumptions.Add("G2-control: EconomyTuning's fields are readonly and it has no base-spread constructor; base spread 0 with a -0.20 floor clamps to 0 and cannot make bid>ask, so the control wraps the formulas with spread -0.20 (the floor binding).");
            result.Assumptions.Add("G4 is measured across the restock tick, before player actions, because player purchases legitimately raise a trader's cash.");
            result.Assumptions.Add("The cash chart tracks the 10 nearest city-A traders in S2 skill 50; the stock chart is the restock-only census run.");
            result.Assumptions.Add("Craft margin = sum(sell(output, Normal))/sum(buy(input)) at skill 50, collapse 0, trader; tag inputs resolve to the cheapest priced def carrying the tag.");
        }
    }
}
