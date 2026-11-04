// S5 fines: an arrest every 5 days at 1..3 stars, 50 x stars paid to sink:police; jail when cash/W cannot pay.
using System;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.MoneyLab
{
    public static class FinesStrategy
    {
        public const int StartingCash = 500;

        public static StrategyRunResult Run(int seed, int skill, CollapseCurve curve, PriceModel prices)
        {
            World world = WorldFactory.NewWorld(false);
            world.CityA.Curve = curve;
            world.CityB.Curve = curve;
            world.AddStartingCash(StartingCash);
            var result = new StrategyRunResult
            {
                Strategy = "S5",
                Skill = skill,
                Curve = Outbreak.Name(curve),
                Seed = seed
            };

            for (int day = 1; day <= Outbreak.Days; day++)
            {
                world.Audit.BeginDay();
                world.Restock(day);
                world.Audit.AfterRestock();

                if (day % 5 == 0)
                {
                    int stars = ((day / 5 - 1) % 3) + 1;
                    ResolveArrest(world, day, stars, result);
                }

                world.Audit.EndDay(day);
            }

            result.TotalDollars = PlayerEconomy.Cash(world.Player) - StartingCash;
            result.DollarsPerDay = result.TotalDollars / Outbreak.Days;
            result.NetWorthEnd = PlayerEconomy.NetWorth(world.Player, prices, world.CityA.CollapseAt(Outbreak.Days));
            result.VuPerDay = (result.NetWorthEnd - StartingCash) / Outbreak.Days;
            BegStrategy.FillAudit(world, result);
            return result;
        }

        private static void ResolveArrest(World world, int day, int stars, StrategyRunResult result)
        {
            int fine = 50 * stars;
            double collapse = world.CityA.CollapseAt(day);
            if (!CashWorth.AcceptsCash(collapse) || PlayerEconomy.Cash(world.Player) < fine)
            {
                result.Jailed++;
                return;
            }

            var tx = new ItemTransaction();
            tx.Add(world.Player, world.Sink, PlayerEconomy.CashKey, fine, 0);
            ItemTransactionResult applied = world.Audit.Apply(tx, world.Player, world.Sink);
            if (applied == ItemTransactionResult.Ok)
            {
                result.FinesDollars += fine;
            }
        }
    }
}
