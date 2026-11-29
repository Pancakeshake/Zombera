// S2 scavenge-and-sell: 1200 vu/day of random goods, sold to the nearest trader that will buy (barter when cash is refused).
using System;
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.Inventory;
using Zombera.Social;

// ItemCategory is Zombera.Inventory.ItemCategory (reused, not duplicated).

namespace Zombera.MoneyLab
{
    public static class ScavengeStrategy
    {
        public static StrategyRunResult Run(
            int seed,
            int skill,
            CollapseCurve curve,
            PriceModel prices,
            ItemCatalog catalog)
        {
            World world = WorldFactory.NewWorld(false);
            world.CityA.Curve = curve;
            world.CityB.Curve = curve;
            var random = new XorShiftSocialRandom(SocialHash.Seed((ulong)seed, 2000 + skill));
            var transaction = new TradeTransaction();
            var result = new StrategyRunResult
            {
                Strategy = "S2",
                Skill = skill,
                Curve = Outbreak.Name(curve),
                Seed = seed
            };

            var skills = PlayerTradeSkills.Level(skill);
            double totalDollars = 0.0;
            double realisedVu = 0.0;
            for (int day = 1; day <= Outbreak.Days; day++)
            {
                world.Audit.BeginDay();
                world.Restock(day);
                world.Audit.AfterRestock();

                ScavengeGenerator.Generate(catalog, world, seed, day, random);
                double dayDollars = SellDay(world, transaction, skills, prices, day);
                totalDollars += dayDollars;
                realisedVu += dayDollars * CashWorth.W(world.CityA.CollapseAt(day));

                world.Audit.EndDay(day);
                result.DailyTraderCash.Add(MedianTraderCash(world.CityA));
            }

            result.TotalDollars = totalDollars;
            result.DollarsPerDay = totalDollars / Outbreak.Days;
            result.RealisedVu = realisedVu;
            result.RealisedVuPerDay = realisedVu / Outbreak.Days;
            result.NetWorthEnd = PlayerEconomy.NetWorth(world.Player, prices, world.CityA.CollapseAt(Outbreak.Days));
            result.CashEnd = PlayerEconomy.Cash(world.Player);
            result.GoodsVuEnd = result.NetWorthEnd
                - result.CashEnd * CashWorth.W(world.CityA.CollapseAt(Outbreak.Days));
            result.VuPerDay = result.NetWorthEnd / Outbreak.Days;
            BegStrategy.FillAudit(world, result);
            return result;
        }

        private static double SellDay(
            World world,
            TradeTransaction transaction,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day)
        {
            int beforeCash = PlayerEconomy.Cash(world.Player);
            double collapse = world.CityA.CollapseAt(day);
            bool cashAccepted = CashWorth.AcceptsCash(collapse);
            List<NpcAgent> traders = world.Traders(world.CityA);
            List<ItemInstance> holdings = PlayerEconomy.Holdings(world.Player);
            for (int i = 0; i < holdings.Count; i++)
            {
                ItemInstance item = holdings[i];
                int remaining = item.Quantity;
                while (remaining > 0)
                {
                    bool moved = cashAccepted
                        ? TrySellOnce(world, transaction, traders, item, collapse, skills, prices, day)
                        : TryBarterOnce(world, transaction, traders, item, collapse, skills, prices, day);
                    if (!moved)
                    {
                        break;
                    }

                    remaining--;
                }
            }

            return PlayerEconomy.Cash(world.Player) - beforeCash;
        }

        private static bool TrySellOnce(
            World world,
            TradeTransaction transaction,
            List<NpcAgent> traders,
            ItemInstance item,
            double collapse,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day)
        {
            for (int t = 0; t < traders.Count; t++)
            {
                NpcAgent trader = traders[t];
                if (item.StolenFromOwnerKey != 0 && trader.Roster.OwnerKey == item.StolenFromOwnerKey)
                {
                    continue;
                }

                if (PlayerEconomy.SellUnit(
                    world, transaction, trader, item.DefId, (byte)item.Quality, item.StolenFromOwnerKey,
                    collapse, skills, prices, day))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryBarterOnce(
            World world,
            TradeTransaction transaction,
            List<NpcAgent> traders,
            ItemInstance item,
            double collapse,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day)
        {
            for (int t = 0; t < traders.Count; t++)
            {
                NpcAgent trader = traders[t];
                List<ItemInstance> stock = PlayerEconomy.Holdings(trader.Wallet);
                for (int s = 0; s < stock.Count; s++)
                {
                    ItemInstance food = stock[s];
                    if (!IsFood(prices, food.DefId))
                    {
                        continue;
                    }

                    if (PlayerEconomy.Barter(
                        world, transaction, trader, item.DefId, (byte)item.Quality, item.StolenFromOwnerKey,
                        food.DefId, (byte)food.Quality, collapse, skills, prices, day))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsFood(PriceModel prices, string defId)
        {
            return prices.TryGetItem(defId, out ItemValue value) && value.Category == ItemCategory.Food;
        }

        private static double MedianTraderCash(City city)
        {
            var values = new List<double>();
            int seen = 0;
            for (int i = 0; i < city.Agents.Count && seen < 10; i++)
            {
                if (!city.Agents[i].IsTrader)
                {
                    continue;
                }

                values.Add(city.Agents[i].Wallet.Cash);
                seen++;
            }

            return OutbreakCensus.Median(values);
        }
    }
}
