// S4 hauler: buy Food/Medical in the less-collapsed city, sell/barter in the more-collapsed city once a day.
using System;
using System.Collections.Generic;
using Zombera.Economy;
using Zombera.Inventory;
using Zombera.Social;

// ItemCategory is Zombera.Inventory.ItemCategory (reused, not duplicated).

namespace Zombera.MoneyLab
{
    public static class HaulerStrategy
    {
        public const int UnitsPerDay = 10;
        public const int StartingCash = 1000;

        public static StrategyRunResult Run(
            int seed,
            int skill,
            PriceModel prices,
            ItemCatalog catalog)
        {
            World world = WorldFactory.NewWorld(false);
            world.CityA.Curve = CollapseCurve.Slow;
            world.CityB.Curve = CollapseCurve.Fast;
            world.AddStartingCash(StartingCash);
            var transaction = new TradeTransaction();
            var result = new StrategyRunResult
            {
                Strategy = "S4",
                Skill = skill,
                Curve = "A slow / B fast",
                Seed = seed
            };

            var skills = PlayerTradeSkills.Level(skill);
            for (int day = 1; day <= Outbreak.Days; day++)
            {
                world.Audit.BeginDay();
                world.Restock(day);
                world.Audit.AfterRestock();

                double cA = world.CityA.CollapseAt(day);
                double cB = world.CityB.CollapseAt(day);
                if (Math.Abs(cA - cB) > 0.000001)
                {
                    City low = cA < cB ? world.CityA : world.CityB;
                    City high = cA < cB ? world.CityB : world.CityA;
                    var bought = new List<ItemStackKey>();
                    Buy(world, transaction, low, skills, prices, catalog, day, bought);
                    Deliver(world, transaction, high, skills, prices, day, bought);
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

        private static void Buy(
            World world,
            TradeTransaction transaction,
            City city,
            PlayerTradeSkills skills,
            PriceModel prices,
            ItemCatalog catalog,
            int day,
            List<ItemStackKey> bought)
        {
            double collapse = city.CollapseAt(day);
            List<NpcAgent> traders = world.Traders(city);
            for (int unit = 0; unit < UnitsPerDay; unit++)
            {
                ItemValue item = catalog.FoodAndMedical[unit % catalog.FoodAndMedical.Count];
                bool found = false;
                for (int t = 0; t < traders.Count && !found; t++)
                {
                    found = PlayerEconomy.BuyUnit(
                        world, transaction, traders[t], item.DefId, 1, collapse, skills, prices, day);
                }

                if (found)
                {
                    bought.Add(new ItemStackKey(item.DefId, 1, 0));
                }
            }
        }

        private static void Deliver(
            World world,
            TradeTransaction transaction,
            City city,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day,
            List<ItemStackKey> bought)
        {
            double collapse = city.CollapseAt(day);
            bool cashAccepted = CashWorth.AcceptsCash(collapse);
            List<NpcAgent> traders = world.Traders(city);
            for (int i = 0; i < bought.Count; i++)
            {
                ItemStackKey item = bought[i];
                bool sold = cashAccepted && SellForCash(world, transaction, traders, item, collapse, skills, prices, day);
                if (!sold && !cashAccepted)
                {
                    BarterForGoods(world, transaction, traders, item, collapse, skills, prices, day);
                }
            }
        }

        private static bool SellForCash(
            World world,
            TradeTransaction transaction,
            List<NpcAgent> traders,
            ItemStackKey item,
            double collapse,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day)
        {
            for (int t = 0; t < traders.Count; t++)
            {
                if (PlayerEconomy.SellUnit(
                    world, transaction, traders[t], item.DefId, item.Quality, 0, collapse, skills, prices, day))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool BarterForGoods(
            World world,
            TradeTransaction transaction,
            List<NpcAgent> traders,
            ItemStackKey item,
            double collapse,
            PlayerTradeSkills skills,
            PriceModel prices,
            int day)
        {
            for (int t = 0; t < traders.Count; t++)
            {
                NpcAgent trader = traders[t];
                List<ItemInstance> stock = PlayerEconomy.Holdings(trader.Wallet);
                stock.Sort((left, right) => CompareValue(right, left, prices, collapse));
                for (int s = 0; s < stock.Count; s++)
                {
                    ItemInstance take = stock[s];
                    if (prices.TryGetItem(take.DefId, out ItemValue value) && value.Category == ItemCategory.Food)
                    {
                        continue;
                    }

                    if (PlayerEconomy.Barter(
                        world, transaction, trader, item.DefId, item.Quality, 0,
                        take.DefId, (byte)take.Quality, collapse, skills, prices, day))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static int CompareValue(ItemInstance left, ItemInstance right, PriceModel prices, double collapse)
        {
            double leftValue = prices.UnitValue(left.DefId, (byte)left.Quality, collapse);
            double rightValue = prices.UnitValue(right.DefId, (byte)right.Quality, collapse);
            return leftValue.CompareTo(rightValue);
        }
    }
}
