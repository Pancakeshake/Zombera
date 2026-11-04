// E1 entry: run the whole simulation twice for determinism, evaluate the gates, write summary.json.
using System;
using System.Diagnostics;
using System.IO;
using Zombera.Economy;
using Zombera.Perception;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public static class E1Run
    {
        public static int Execute(string outDir)
        {
            var watch = Stopwatch.StartNew();
            WorldFactory.Build();
            ItemValueTable values = ItemValueTable.Parse(File.ReadAllText(LabPaths.ItemValuesPath));
            var prices = new PriceModel(values);
            var catalog = new ItemCatalog(values);
            var beg = SocialOptionCatalog.Parse(File.ReadAllText(LabPaths.OptionsPath)).Get(SocialOptionId.Beg);
            PerceptionTuning perception = PerceptionTuning.CreateDefault();
            Console.WriteLine("world built in " + watch.ElapsedMilliseconds + " ms; items=" + values.Count
                + "; city A traders=" + WorldFactory.CityA.TraderCount
                + "; city B traders=" + WorldFactory.CityB.TraderCount);
            PrintOccupations("A", WorldFactory.CityA);
            PrintOccupations("B", WorldFactory.CityB);

            var simWatch = Stopwatch.StartNew();
            SimulationResult sim = Simulator.RunAll(catalog, prices, beg, perception);
            Console.WriteLine("simulation A in " + simWatch.ElapsedMilliseconds + " ms; runs=" + sim.Runs.Count);
            sim.SimulationHash = SummaryWriter.Sha256(SummaryWriter.SimulationJson(sim));

            var secondWatch = Stopwatch.StartNew();
            SimulationResult second = Simulator.RunAgain(catalog, prices, beg, perception);
            sim.SecondSimulationHash = SummaryWriter.Sha256(SummaryWriter.SimulationJson(second));
            Console.WriteLine("simulation B in " + secondWatch.ElapsedMilliseconds + " ms");

            Gates.Evaluate(sim);
            BegDiagnostics.RunAndWrite(LabPaths.E1dOutDir, beg, sim);
            string summary = SummaryWriter.SummaryJson(sim);
            File.WriteAllText(Path.Combine(outDir, "summary.json"), summary);
            string report = ReportWriter.Build(sim);
            File.WriteAllText(Path.Combine(outDir, "report.md"), report);
            File.WriteAllText(
                Path.Combine(outDir, "beg-attribution.md"),
                ReportWriter.BuildBegAttribution(sim));
            File.WriteAllText(
                Path.Combine(outDir, "craft-margins.md"),
                CraftProbe.BuildMarkdown(sim));
            Charts.DrawAll(outDir, sim, prices);
            Console.WriteLine("wrote summary.json (" + summary.Length + " bytes), report.md ("
                + report.Split('\n').Length + " lines) and 5 charts to " + outDir);

            for (int i = 0; i < sim.Gates.Count; i++)
            {
                GateResult gate = sim.Gates[i];
                Console.WriteLine((gate.Pass ? "PASS " : "FAIL ") + gate.Id + " " + gate.Name + " :: " + gate.Detail);
            }

            Console.WriteLine("beg first7 means: " + sim.BegMeans[0].ToString("0.####") + " / "
                + sim.BegMeans[1].ToString("0.####") + " / " + sim.BegMeans[2].ToString("0.####"));
            for (int i = 0; i < sim.BegSeries.Count; i++)
            {
                var row = sim.BegSeries[i];
                Console.WriteLine("S1 skill " + row.Skill + ": dyn 30d=" + row.Dynamic30.ToString("0.##")
                    + " static 30d=" + row.Static30.ToString("0.##")
                    + " decline total=" + (row.TotalDecline * 100.0).ToString("0.#") + "%"
                    + " social=" + (row.SocialDecline * 100.0).ToString("0.#") + "%"
                    + " depletionShare=" + (row.DepletionShare * 100.0).ToString("0.#") + "%");
            }
            Console.WriteLine("G2 violations=" + sim.Arbitrage.Violations + " control=" + sim.ArbitrageControl.Violations);
            Console.WriteLine("total " + watch.ElapsedMilliseconds + " ms; all gates " + (Gates.AllPass(sim) ? "PASS" : "FAIL"));
            return Gates.AllPass(sim) ? 0 : 1;
        }

        private static void PrintOccupations(string city, CityRoster roster)
        {
            var counts = new System.Collections.Generic.Dictionary<string, int>(
                System.StringComparer.Ordinal);
            for (int i = 0; i < roster.People.Count; i++)
            {
                var entry = roster.People[i];
                string name = (entry.IsTrader ? "T:" : "c:") + (entry.Person.Profile.Occupation ?? string.Empty);
                counts.TryGetValue(name, out int count);
                counts[name] = count + 1;
            }

            var parts = new System.Collections.Generic.List<string>();
            foreach (var pair in counts)
            {
                parts.Add(pair.Key + "=" + pair.Value);
            }

            parts.Sort(System.StringComparer.Ordinal);
            Console.WriteLine("city " + city + " traders by occupation: " + string.Join(", ", parts));
        }
    }
}
