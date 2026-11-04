// Deterministic summary JSON: fixed key order, invariant formatting, no timestamps.
using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Zombera.NpcDialogueLab.Lab;

namespace Zombera.MoneyLab
{
    public static class SummaryWriter
    {
        /// <summary>Payload hashed by G5; excludes the gate block and the hashes themselves.</summary>
        public static string SimulationJson(SimulationResult sim)
        {
            var json = new JsonOut();
            json.BeginObject();
            json.Name("run").Str("e1");
            WriteIntArray(json, "seeds", Simulator.Seeds);
            WriteIntArray(json, "skills", Simulator.Skills);
            WriteWorld(json, sim);
            WriteG1(json, sim);
            WriteBegSeries(json, sim);
            WriteArbitrage(json, "g2", sim.Arbitrage);
            WriteArbitrage(json, "g2Control", sim.ArbitrageControl);
            WriteG3(json, sim);
            WriteG4(json, sim);
            WriteG6(json, sim);
            WriteCraft(json, sim);
            WriteRuns(json, sim);
            WriteAggregates(json, sim);
            WriteCensus(json, sim);
            WriteStrings(json, "assumptions", sim.Assumptions);
            WriteStrings(json, "shims", sim.Shims);
            json.EndObject();
            return json.Finish();
        }

        public static string SummaryJson(SimulationResult sim)
        {
            var json = new JsonOut();
            json.BeginObject();
            json.Name("run").Str("e1");
            json.Name("spec").Str("PLAN section 8 E1");
            WriteIntArray(json, "seeds", Simulator.Seeds);
            WriteIntArray(json, "skills", Simulator.Skills);
            WriteWorld(json, sim);
            WriteG1(json, sim);
            WriteBegSeries(json, sim);
            WriteArbitrage(json, "g2", sim.Arbitrage);
            WriteArbitrage(json, "g2Control", sim.ArbitrageControl);
            WriteG3(json, sim);
            WriteG4(json, sim);
            json.Name("g5").BeginObject();
            json.Name("simulationHash").Str(sim.SimulationHash);
            json.Name("secondSimulationHash").Str(sim.SecondSimulationHash);
            json.Name("pass").Bool(string.Equals(sim.SimulationHash, sim.SecondSimulationHash, StringComparison.Ordinal));
            json.EndObject();
            WriteG6(json, sim);
            WriteCraft(json, sim);
            json.Name("gates").BeginArray();
            for (int i = 0; i < sim.Gates.Count; i++)
            {
                GateResult gate = sim.Gates[i];
                json.BeginObject();
                json.Name("id").Str(gate.Id);
                json.Name("name").Str(gate.Name);
                json.Name("pass").Bool(gate.Pass);
                json.Name("detail").Str(gate.Detail);
                json.EndObject();
            }

            json.EndArray();
            json.Name("allGatesPass").Bool(Gates.AllPass(sim));
            WriteRuns(json, sim);
            WriteAggregates(json, sim);
            WriteCensus(json, sim);
            WriteStrings(json, "assumptions", sim.Assumptions);
            WriteStrings(json, "shims", sim.Shims);
            json.EndObject();
            return json.Finish();
        }

        public static string Sha256(string text)
        {
            using (var sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var builder = new StringBuilder(bytes.Length * 2);
                for (int i = 0; i < bytes.Length; i++)
                {
                    builder.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }
        }

        private static void WriteWorld(JsonOut json, SimulationResult sim)
        {
            json.Name("world").BeginObject();
            json.Name("poolSize").Int(WorldFactory.PoolSize);
            json.Name("houses").Str(LabPaths.HousesPath);
            json.Name("cities").BeginArray();
            for (int i = 0; i < sim.Cities.Count; i++)
            {
                CitySummary city = sim.Cities[i];
                json.BeginObject();
                json.Name("name").Str(city.Name);
                json.Name("settlementId").Str(city.SettlementId);
                json.Name("assignedHouses").Int(city.AssignedHouses);
                json.Name("poolSize").Int(city.PoolSize);
                json.Name("traders").Int(city.Traders);
                json.Name("promoted").Int(city.Promoted);
                json.Name("promotedNames").BeginArray();
                for (int p = 0; p < city.PromotedNames.Count; p++)
                {
                    json.Str(city.PromotedNames[p]);
                }

                json.EndArray();
                json.Name("occupations").BeginArray();
                for (int o = 0; o < city.Occupations.Count; o++)
                {
                    OccupationRow row = city.Occupations[o];
                    json.BeginObject();
                    json.Name("occupation").Str(row.Name);
                    json.Name("trader").Bool(row.Trader);
                    json.Name("count").Int(row.Count);
                    json.EndObject();
                }

                json.EndArray();
                json.Name("centerXZ").BeginArray();
                json.Double(city.CenterX, "0.##");
                json.Double(city.CenterZ, "0.##");
                json.EndArray();
                json.EndObject();
            }

            json.EndArray();
            json.EndObject();
        }

        private static void WriteG1(JsonOut json, SimulationResult sim)
        {
            json.Name("g1").BeginObject();
            json.Name("curve").Str("none");
            json.Name("days").Int(7);
            json.Name("seed").Int(1);
            json.Name("means").BeginArray();
            for (int i = 0; i < sim.BegMeans.Length; i++)
            {
                json.Double(Clean(sim.BegMeans[i]), "0.####");
            }

            json.EndArray();
            json.Name("targets").BeginArray();
            for (int i = 0; i < sim.BegTargets.Length; i++)
            {
                json.Double(sim.BegTargets[i], "0.##");
            }

            json.EndArray();
            json.Name("pass").Bool(G1Pass(sim));
            json.EndObject();
        }

        private static bool G1Pass(SimulationResult sim)
        {
            for (int i = 0; i < sim.BegMeans.Length; i++)
            {
                if (Math.Abs(sim.BegMeans[i] / sim.BegTargets[i] - 1.0) > Gates.Tolerance)
                {
                    return false;
                }
            }

            return true;
        }

        private static void WriteBegSeries(JsonOut json, SimulationResult sim)
        {
            json.Name("begSeries").BeginArray();
            for (int i = 0; i < sim.BegSeries.Count; i++)
            {
                BegSeries row = sim.BegSeries[i];
                json.BeginObject();
                json.Name("skill").Int(row.Skill);
                json.Name("dynamic30").Double(Clean(row.Dynamic30), "0.####");
                json.Name("static30").Double(Clean(row.Static30), "0.####");
                json.Name("dynamicFirst7").Double(Clean(row.DynamicFirst7), "0.####");
                json.Name("staticFirst7").Double(Clean(row.StaticFirst7), "0.####");
                json.Name("totalDecline").Double(Clean(row.TotalDecline), "0.####");
                json.Name("socialDecline").Double(Clean(row.SocialDecline), "0.####");
                json.Name("depletionDecline").Double(Clean(row.DepletionDecline), "0.####");
                json.Name("depletionShare").Double(Clean(row.DepletionShare), "0.####");
                WriteDoubles(json, "dynamicDaily", row.Dynamic);
                WriteDoubles(json, "staticDaily", row.Static);
                WriteDoubles(json, "regen50Daily", row.Regen50);
                json.Name("regen50_30").Double(Clean(row.Regen50Thirty), "0.####");
                json.EndObject();
            }

            json.EndArray();
        }

        private static void WriteDoubles(JsonOut json, string name, System.Collections.Generic.List<double> values)
        {
            json.Name(name).BeginArray();
            for (int i = 0; i < values.Count; i++)
            {
                json.Double(Clean(values[i]), "0.####");
            }

            json.EndArray();
        }

        private static void WriteG3(JsonOut json, SimulationResult sim)
        {
            json.Name("g3").BeginObject();
            json.Name("okApplications").Int(sim.OkApplications);
            json.Name("failedApplications").Int(sim.FailedApplications);
            json.Name("restockRegen").Int((int)sim.RestockRegen);
            json.Name("conservationViolations").Int(sim.ConservationViolations);
            json.Name("negativeViolations").Int(sim.NegativeViolations);
            json.Name("rollbackViolations").Int(sim.RollbackViolations);
            json.Name("restockFormulaViolations").Int(sim.RestockFormulaViolations);
            json.Name("firstViolation").Str(sim.FirstViolation ?? string.Empty);
            json.EndObject();
        }

        private static void WriteG4(JsonOut json, SimulationResult sim)
        {
            json.Name("g4").BeginObject();
            json.Name("violations").Int(sim.G4Violations);
            json.Name("first").Str(sim.G4First ?? string.Empty);
            json.EndObject();
        }

        private static void WriteG6(JsonOut json, SimulationResult sim)
        {
            json.Name("g6").BeginObject();
            json.Name("capMultiple").Int(2);
            json.Name("rows").BeginArray();
            for (int i = 0; i < Simulator.Skills.Length; i++)
            {
                double beg = Gates.MeanVu(sim, "S1", Simulator.Skills[i], "none");
                json.BeginObject();
                json.Name("skill").Int(Simulator.Skills[i]);
                json.Name("s1VuPerDay").Double(Clean(beg), "0.####");
                json.Name("sameTraderTradeVuPerDay").Double(0.0, "0.####");
                json.Name("capVuPerDay").Double(Clean(2.0 * beg), "0.####");
                json.EndObject();
            }

            json.EndArray();
            json.EndObject();
        }

        private static void WriteArbitrage(JsonOut json, string name, ArbitrageResult result)
        {
            json.Name(name).BeginObject();
            json.Name("pairs").Int(result.Pairs);
            json.Name("buyThenSell").Int(result.BuyThenSell);
            json.Name("sellThenBuy").Int(result.SellThenBuy);
            json.Name("skipped").Int(result.Skipped);
            json.Name("violations").Int(result.Violations);
            json.Name("firstViolation").Str(result.FirstViolation ?? string.Empty);
            json.EndObject();
        }

        private static void WriteCraft(JsonOut json, SimulationResult sim)
        {
            json.Name("craftMargins").BeginObject();
            json.Name("note").Str(sim.CraftMarginNote);
            json.Name("moneyPrinters").BeginArray();
            for (int i = 0; i < sim.CraftPrinters.Count; i++)
            {
                json.Str(sim.CraftPrinters[i]);
            }

            json.EndArray();
            json.Name("recipes").BeginArray();
            for (int i = 0; i < sim.CraftMargins.Count; i++)
            {
                CraftMarginRow row = sim.CraftMargins[i];
                json.BeginObject();
                json.Name("recipeId").Str(row.RecipeId);
                json.Name("station").Str(row.Station);
                json.Name("buy").Double(Clean(row.Buy), "0.##");
                json.Name("sell").Double(Clean(row.Sell), "0.##");
                json.Name("margin").Double(Clean(row.Ratio), "0.####");
                json.Name("flag").Str(row.Flag);
                json.EndObject();
            }

            json.EndArray();
            json.EndObject();
        }

        private static void WriteRuns(JsonOut json, SimulationResult sim)
        {
            json.Name("runs").BeginArray();
            for (int i = 0; i < sim.Runs.Count; i++)
            {
                StrategyRunResult run = sim.Runs[i];
                json.BeginObject();
                json.Name("strategy").Str(run.Strategy);
                json.Name("skill").Int(run.Skill);
                json.Name("curve").Str(run.Curve);
                json.Name("seed").Int(run.Seed);
                json.Name("vuPerDay").Double(Clean(run.VuPerDay), "0.####");
                json.Name("dollarsPerDay").Double(Clean(run.DollarsPerDay), "0.####");
                json.Name("first7DollarsPerDay").Double(Clean(run.First7DollarsPerDay), "0.####");
                json.Name("totalDollars").Double(Clean(run.TotalDollars), "0.##");
                json.Name("netWorthEnd").Double(Clean(run.NetWorthEnd), "0.##");
                json.Name("cashEnd").Double(Clean(run.CashEnd), "0.##");
                json.Name("goodsVuEnd").Double(Clean(run.GoodsVuEnd), "0.##");
                json.Name("realisedVu").Double(Clean(run.RealisedVu), "0.##");
                json.Name("realisedVuPerDay").Double(Clean(run.RealisedVuPerDay), "0.####");
                json.Name("jailed").Int(run.Jailed);
                json.Name("finesDollars").Int(run.FinesDollars);
                json.Name("asks").Int(run.Asks);
                json.Name("successes").Int(run.Successes);
                json.Name("critFails").Int(run.CritFails);
                json.Name("okApplications").Int(run.OkApplications);
                json.Name("failedApplications").Int(run.FailedApplications);
                json.Name("conservationViolations").Int(run.ConservationViolations);
                json.Name("negativeViolations").Int(run.NegativeViolations);
                json.Name("rollbackViolations").Int(run.RollbackViolations);
                json.Name("restockFormulaViolations").Int(run.RestockFormulaViolations);
                json.EndObject();
            }

            json.EndArray();
        }

        private static void WriteAggregates(JsonOut json, SimulationResult sim)
        {
            json.Name("aggregates").BeginArray();
            for (int i = 0; i < sim.Aggregates.Count; i++)
            {
                StrategyAggregate aggregate = sim.Aggregates[i];
                json.BeginObject();
                json.Name("strategy").Str(aggregate.Strategy);
                json.Name("skill").Int(aggregate.Skill);
                json.Name("curve").Str(aggregate.Curve);
                json.Name("meanVuPerDay").Double(Clean(aggregate.MeanVuPerDay), "0.####");
                json.Name("meanDollarsPerDay").Double(Clean(aggregate.MeanDollarsPerDay), "0.####");
                json.Name("meanRealisedVuPerDay").Double(Clean(aggregate.MeanRealisedVuPerDay), "0.####");
                json.Name("meanJailed").Double(Clean(aggregate.MeanJailed), "0.##");
                json.Name("meanFinesDollars").Double(Clean(aggregate.MeanFinesDollars), "0.##");
                json.EndObject();
            }

            json.EndArray();
        }

        private static void WriteCensus(JsonOut json, SimulationResult sim)
        {
            json.Name("census").BeginArray();
            for (int i = 0; i < sim.Census.Count; i++)
            {
                CurveCensus curve = sim.Census[i];
                json.BeginObject();
                json.Name("curve").Str(curve.Curve);
                json.Name("stopDay").Int(curve.StopDay);
                json.Name("days").BeginArray();
                for (int d = 0; d < curve.Days.Count; d++)
                {
                    DayCensusRow day = curve.Days[d];
                    json.BeginObject();
                    json.Name("day").Int(day.Day);
                    json.Name("collapse").Double(Clean(day.Collapse), "0.####");
                    json.Name("medianTraderCash").Double(Clean(day.MedianTraderCash), "0.##");
                    json.Name("medianStockLines").Double(Clean(day.MedianStockLines), "0.##");
                    json.Name("medianStockUnits").Double(Clean(day.MedianStockUnits), "0.##");
                    json.EndObject();
                }

                json.EndArray();
                json.EndObject();
            }

            json.EndArray();
        }

        private static void WriteIntArray(JsonOut json, string name, int[] values)
        {
            json.Name(name).BeginArray();
            for (int i = 0; i < values.Length; i++)
            {
                json.Int(values[i]);
            }

            json.EndArray();
        }

        private static void WriteStrings(JsonOut json, string name, System.Collections.Generic.List<string> values)
        {
            json.Name(name).BeginArray();
            for (int i = 0; i < values.Count; i++)
            {
                json.Str(values[i]);
            }

            json.EndArray();
        }

        private static double Clean(double value)
        {
            return Math.Abs(value) < 0.00005 ? 0.0 : value;
        }
    }
}
