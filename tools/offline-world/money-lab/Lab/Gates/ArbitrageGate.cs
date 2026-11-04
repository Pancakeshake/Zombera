// G2: 100,000 random same-trader round trips on the core price model, plus the expect-fail control wrapper.
using System;
using Zombera.Economy;
using Zombera.Inventory;
using Zombera.Social;

namespace Zombera.MoneyLab
{
    public interface IPriceProbe
    {
        int BuyPrice(ItemValue item, byte quality, TraderContext context, PlayerTradeSkills skills);
        int SellPrice(
            ItemValue item, byte quality, TraderContext context, PlayerTradeSkills skills, int held, bool stolen);
    }

    public sealed class CorePriceProbe : IPriceProbe
    {
        private readonly PriceModel _prices;

        public CorePriceProbe(PriceModel prices)
        {
            _prices = prices;
        }

        public int BuyPrice(ItemValue item, byte quality, TraderContext context, PlayerTradeSkills skills)
        {
            return _prices.BuyPriceDollars(item.DefId, quality, context, skills);
        }

        public int SellPrice(
            ItemValue item, byte quality, TraderContext context, PlayerTradeSkills skills, int held, bool stolen)
        {
            return _prices.SellPriceDollars(item.DefId, quality, context, skills, held, stolen);
        }
    }

    /// <summary>
    /// Lab-only control: EconomyTuning has readonly fields and no base-spread constructor, so a base spread of 0
    /// with a -0.20 floor clamps to 0 and can never produce bid &gt; ask. This wrapper therefore uses spread
    /// -0.20 (the floor binding) to exercise the detector with bid &gt; ask.
    /// </summary>
    public sealed class ControlPriceProbe : IPriceProbe
    {
        public const double Spread = -0.20;

        private readonly PriceModel _prices;

        public ControlPriceProbe(PriceModel prices)
        {
            _prices = prices;
        }

        public int BuyPrice(ItemValue item, byte quality, TraderContext context, PlayerTradeSkills skills)
        {
            double ask = _prices.UnitValue(item.DefId, quality, context.Collapse01) * (1.0 + Spread);
            double dollars = Math.Ceiling(ask / CashWorth.W(context.Collapse01));
            return Math.Max(1, PriceModel.ToInt(dollars));
        }

        public int SellPrice(
            ItemValue item, byte quality, TraderContext context, PlayerTradeSkills skills, int held, bool stolen)
        {
            double factor = Math.Max(0.5, Math.Pow(0.95, held));
            double bid = _prices.UnitValue(item.DefId, quality, context.Collapse01) * (1.0 - Spread) * factor;
            if (stolen && context.IsTrader)
            {
                bid *= 0.60;
            }

            double dollars = Math.Floor(bid / CashWorth.W(context.Collapse01));
            return Math.Max(0, PriceModel.ToInt(dollars));
        }
    }

    public static class ArbitrageGate
    {
        public const int Pairs = 100000;

        public static ArbitrageResult Run(ItemCatalog catalog, IPriceProbe probe, ulong seed)
        {
            var random = new XorShiftSocialRandom(seed);
            var result = new ArbitrageResult { Pairs = Pairs };
            for (int i = 0; i < Pairs; i++)
            {
                ItemValue item = catalog.All[(int)(random.NextFloat01() * catalog.All.Count)];
                byte quality = (byte)(int)(random.NextFloat01() * 5.0);
                bool stolen = random.NextFloat01() < 0.5f;
                int quantity = 1 + (int)(random.NextFloat01() * 20.0);
                int negotiation = 1 + (int)(random.NextFloat01() * 100.0);
                int charm = 1 + (int)(random.NextFloat01() * 100.0);
                double collapse = random.NextFloat01() * 0.75;
                double trust = -100.0 + random.NextFloat01() * 200.0;
                double mood = -100.0 + random.NextFloat01() * 200.0;
                bool trader = random.NextFloat01() < 0.5f;
                var context = new TraderContext(
                    trader,
                    trader ? EconomyTuning.Default.TraderBaseSpread : EconomyTuning.Default.CivilianBaseSpread,
                    false,
                    1.0,
                    trust,
                    mood,
                    collapse,
                    0);
                var skills = new PlayerTradeSkills(negotiation, charm);

                if (trust < EconomyTuning.Default.TrustRefusalThreshold)
                {
                    result.Skipped++;
                    continue;
                }

                bool refundable = trader || (!stolen && !CivilianRefuses(item.Category));
                if (!refundable)
                {
                    continue;
                }

                bool bad = false;
                if (!BuyThenSell(probe, item, quality, stolen, quantity, context, skills))
                {
                    bad = true;
                }
                else
                {
                    result.BuyThenSell++;
                }

                if (!SellThenBuy(probe, item, quality, stolen, quantity, context, skills))
                {
                    bad = true;
                }
                else
                {
                    result.SellThenBuy++;
                }

                if (bad)
                {
                    result.Violations++;
                    Note(result, "round-trip", item, quality, stolen, quantity, negotiation, charm, collapse, trust, mood, trader);
                }
            }

            return result;
        }

        /// <summary>False means the round trip made money (a violation).</summary>
        private static bool BuyThenSell(
            IPriceProbe probe,
            ItemValue item,
            byte quality,
            bool stolen,
            int quantity,
            TraderContext context,
            PlayerTradeSkills skills)
        {
            long dollars = 1000000;
            int held = 0;
            for (int i = 0; i < quantity; i++)
            {
                dollars -= probe.BuyPrice(item, quality, context, skills);
                held++;
            }

            for (int i = 0; i < quantity; i++)
            {
                dollars += probe.SellPrice(item, quality, context, skills, held, stolen);
                held--;
            }

            return dollars <= 1000000;
        }

        /// <summary>False means the round trip made money (a violation); the player starts holding the quantity.</summary>
        private static bool SellThenBuy(
            IPriceProbe probe,
            ItemValue item,
            byte quality,
            bool stolen,
            int quantity,
            TraderContext context,
            PlayerTradeSkills skills)
        {
            long dollars = 1000000;
            int held = 0;
            for (int i = 0; i < quantity; i++)
            {
                dollars += probe.SellPrice(item, quality, context, skills, held, stolen);
                held++;
            }

            for (int i = 0; i < quantity; i++)
            {
                dollars -= probe.BuyPrice(item, quality, context, skills);
                held--;
            }

            return dollars <= 1000000;
        }

        private static bool CivilianRefuses(ItemCategory category)
        {
            return category == ItemCategory.Weapon
                || category == ItemCategory.Generic
                || category == ItemCategory.Material;
        }

        private static void Note(
            ArbitrageResult result,
            string direction,
            ItemValue item,
            byte quality,
            bool stolen,
            int quantity,
            int negotiation,
            int charm,
            double collapse,
            double trust,
            double mood,
            bool trader)
        {
            if (result.FirstViolation != null)
            {
                return;
            }

            result.FirstViolation = direction + " " + item.DefId + " q" + quantity + " quality=" + quality
                + " stolen=" + stolen + " neg=" + negotiation + " charm=" + charm
                + " c=" + collapse.ToString("0.###") + " trust=" + trust.ToString("0.#")
                + " mood=" + mood.ToString("0.#") + " trader=" + trader;
        }
    }
}
