// G4 + chart feed: 30 restock-only days per curve, daily medians of trader cash and template stock.
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.MoneyLab
{
    public static class OutbreakCensus
    {
        public static List<CurveCensus> Run(out int g4Violations, out string firstViolation)
        {
            g4Violations = 0;
            firstViolation = null;
            var curves = new[] { CollapseCurve.None, CollapseCurve.Slow, CollapseCurve.Fast };
            var result = new List<CurveCensus>();
            for (int c = 0; c < curves.Length; c++)
            {
                result.Add(RunCurve(curves[c], ref g4Violations, ref firstViolation));
            }

            return result;
        }

        private static CurveCensus RunCurve(
            CollapseCurve curve,
            ref int g4Violations,
            ref string firstViolation)
        {
            var cash = new List<double>[Outbreak.Days];
            var lines = new List<double>[Outbreak.Days];
            var units = new List<double>[Outbreak.Days];
            for (int day = 0; day < Outbreak.Days; day++)
            {
                cash[day] = new List<double>();
                lines[day] = new List<double>();
                units[day] = new List<double>();
            }

            for (int seed = 1; seed <= 3; seed++)
            {
                World world = WorldFactory.NewWorld(false);
                world.CityA.Curve = curve;
                world.CityB.Curve = curve;
                var beforeCash = new Dictionary<NpcAgent, int>();
                var beforeLines = new Dictionary<NpcAgent, int>();
                var beforeUnits = new Dictionary<NpcAgent, int>();
                List<NpcAgent> traders = AllTraders(world);
                for (int day = 1; day <= Outbreak.Days; day++)
                {
                    Capture(traders, beforeCash, beforeLines, beforeUnits);
                    world.Restock(day);
                    AuditRestock(traders, beforeCash, beforeLines, beforeUnits, world, day, ref g4Violations, ref firstViolation);
                    for (int i = 0; i < traders.Count; i++)
                    {
                        NpcAgent trader = traders[i];
                        cash[day - 1].Add(trader.Wallet.Cash);
                        TemplateStats(trader.Wallet, out int lineCount, out int unitCount);
                        lines[day - 1].Add(lineCount);
                        units[day - 1].Add(unitCount);
                    }
                }
            }

            var census = new CurveCensus { Curve = Outbreak.Name(curve), StopDay = Outbreak.StopDay(curve) };
            for (int day = 1; day <= Outbreak.Days; day++)
            {
                census.Days.Add(new DayCensusRow
                {
                    Day = day,
                    Collapse = Outbreak.CollapseAt(curve, day),
                    MedianTraderCash = Median(cash[day - 1]),
                    MedianStockLines = Median(lines[day - 1]),
                    MedianStockUnits = Median(units[day - 1])
                });
            }

            return census;
        }

        private static List<NpcAgent> AllTraders(World world)
        {
            var traders = new List<NpcAgent>();
            traders.AddRange(world.Traders(world.CityA));
            traders.AddRange(world.Traders(world.CityB));
            return traders;
        }

        private static void Capture(
            List<NpcAgent> traders,
            Dictionary<NpcAgent, int> cash,
            Dictionary<NpcAgent, int> lines,
            Dictionary<NpcAgent, int> units)
        {
            cash.Clear();
            lines.Clear();
            units.Clear();
            for (int i = 0; i < traders.Count; i++)
            {
                NpcAgent trader = traders[i];
                TemplateStats(trader.Wallet, out int lineCount, out int unitCount);
                cash[trader] = trader.Wallet.Cash;
                lines[trader] = lineCount;
                units[trader] = unitCount;
            }
        }

        private static void AuditRestock(
            List<NpcAgent> traders,
            Dictionary<NpcAgent, int> cash,
            Dictionary<NpcAgent, int> lines,
            Dictionary<NpcAgent, int> units,
            World world,
            int day,
            ref int violations,
            ref string first)
        {
            for (int i = 0; i < traders.Count; i++)
            {
                NpcAgent trader = traders[i];
                City city = Contains(world.CityA, trader) ? world.CityA : world.CityB;
                if (city.CollapseAt(day) < EconomyTuning.Default.RestockCollapseStop)
                {
                    continue;
                }

                TemplateStats(trader.Wallet, out int lineCount, out int unitCount);
                bool grew = trader.Wallet.Cash > cash[trader]
                    || lineCount > lines[trader]
                    || unitCount > units[trader];
                if (!grew)
                {
                    continue;
                }

                violations++;
                if (first == null)
                {
                    first = "day " + day + " " + city.Name + " " + trader.WalletKey
                        + " cash " + cash[trader] + "->" + trader.Wallet.Cash
                        + " lines " + lines[trader] + "->" + lineCount
                        + " units " + units[trader] + "->" + unitCount;
                }
            }
        }

        private static bool Contains(City city, NpcAgent agent)
        {
            for (int i = 0; i < city.Agents.Count; i++)
            {
                if (ReferenceEquals(city.Agents[i], agent))
                {
                    return true;
                }
            }

            return false;
        }

        public static void TemplateStats(NpcWallet wallet, out int lines, out int units)
        {
            lines = 0;
            units = 0;
            IReadOnlyList<NpcWalletLine> rows = wallet.Lines;
            for (int i = 0; i < rows.Count; i++)
            {
                NpcWalletLine line = rows[i];
                if (line.Removed || line.Quantity <= 0 || line.Source != WalletLineSource.Template)
                {
                    continue;
                }

                lines++;
                units += line.Quantity;
            }
        }

        public static double Median(List<double> values)
        {
            if (values.Count == 0)
            {
                return 0.0;
            }

            var copy = new List<double>(values);
            copy.Sort();
            int middle = copy.Count / 2;
            if (copy.Count % 2 == 1)
            {
                return copy[middle];
            }

            return (copy[middle - 1] + copy[middle]) * 0.5;
        }
    }
}
