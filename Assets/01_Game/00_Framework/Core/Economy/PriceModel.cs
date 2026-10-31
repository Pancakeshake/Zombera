// PLAN section 3 prices: V, A, B, stock factor F, quality, fence discount and dollar rounding.
using System;
using Zombera.Inventory;

namespace Zombera.Economy
{
    public sealed class PriceModel
    {
        private readonly ItemValueTable _values;
        private readonly EconomyTuning _tuning;

        public PriceModel(ItemValueTable values)
            : this(values, EconomyTuning.Default)
        {
        }

        public PriceModel(ItemValueTable values, EconomyTuning tuning)
        {
            _values = values ?? throw new ArgumentNullException(nameof(values));
            _tuning = tuning ?? throw new ArgumentNullException(nameof(tuning));
        }

        public ItemValueTable Values
        {
            get { return _values; }
        }

        public bool IsCash(string defId)
        {
            return string.Equals(defId, EconomyIds.CurrencyCash, StringComparison.Ordinal);
        }

        public bool TryGetItem(string defId, out ItemValue value)
        {
            return _values.TryGet(defId, out value);
        }

        public double StockFactor(int held)
        {
            var factor = Math.Pow(_tuning.StockFactorBase, held);
            return factor < _tuning.StockFactorMin ? _tuning.StockFactorMin : factor;
        }

        public double QualityMultiplier(byte quality)
        {
            return _tuning.QualityMultiplier(quality);
        }

        public double UnitValue(string defId, double collapse01)
        {
            return UnitValue(defId, _tuning.DefaultItemQuality, collapse01);
        }

        public double UnitValue(string defId, byte quality, double collapse01)
        {
            if (IsCash(defId))
            {
                return CashWorth.W(collapse01);
            }

            var item = _values.Get(defId);
            var value = ScarcityModel.UnitValue(item.Value, item.Category, collapse01);
            return value * QualityMultiplier(quality);
        }

        public double Spread(TraderContext context, PlayerTradeSkills skills)
        {
            return TradeSkill.Spread(skills, context);
        }

        public double Ask(string defId, TraderContext context, PlayerTradeSkills skills)
        {
            return Ask(defId, _tuning.DefaultItemQuality, context, skills);
        }

        public double Ask(string defId, byte quality, TraderContext context, PlayerTradeSkills skills)
        {
            var unit = UnitValue(defId, quality, context.Collapse01);
            if (IsCash(defId))
            {
                return unit;
            }

            return unit * (1.0 + Spread(context, skills));
        }

        public double Bid(string defId, TraderContext context, PlayerTradeSkills skills, bool stolen)
        {
            return Bid(defId, _tuning.DefaultItemQuality, context, skills, 0, stolen);
        }

        public double Bid(string defId, TraderContext context, PlayerTradeSkills skills, int held, bool stolen)
        {
            return Bid(defId, _tuning.DefaultItemQuality, context, skills, held, stolen);
        }

        public double Bid(
            string defId,
            byte quality,
            TraderContext context,
            PlayerTradeSkills skills,
            int held,
            bool stolen)
        {
            var unit = UnitValue(defId, quality, context.Collapse01);
            if (IsCash(defId))
            {
                return unit;
            }

            var bid = unit * (1.0 - Spread(context, skills)) * StockFactor(held);
            if (stolen && context.IsTrader)
            {
                bid *= _tuning.FenceMultiplier;
            }

            return bid;
        }

        public double BidTotal(
            string defId,
            byte quality,
            TraderContext context,
            PlayerTradeSkills skills,
            int held,
            int quantity,
            bool stolen)
        {
            if (quantity <= 0)
            {
                return 0.0;
            }

            if (IsCash(defId))
            {
                return quantity * UnitValue(defId, quality, context.Collapse01);
            }

            var start = held < 0 ? 0 : held;
            var total = 0.0;
            for (var i = 0; i < quantity; i++)
            {
                total += Bid(defId, quality, context, skills, start + i, stolen);
            }

            return total;
        }

        public int BuyPriceDollars(string defId, TraderContext context, PlayerTradeSkills skills)
        {
            return BuyPriceDollars(defId, _tuning.DefaultItemQuality, context, skills);
        }

        public int BuyPriceDollars(
            string defId,
            byte quality,
            TraderContext context,
            PlayerTradeSkills skills)
        {
            if (IsCash(defId))
            {
                return 1;
            }

            var ask = Ask(defId, quality, context, skills);
            var dollars = Math.Ceiling(ask / CashWorth.W(context.Collapse01));
            return Math.Max(_tuning.BuyPriceMinimum, ToInt(dollars));
        }

        public int SellPriceDollars(string defId, TraderContext context, PlayerTradeSkills skills, bool stolen)
        {
            return SellPriceDollars(defId, _tuning.DefaultItemQuality, context, skills, 0, stolen);
        }

        public int SellPriceDollars(
            string defId,
            TraderContext context,
            PlayerTradeSkills skills,
            int held,
            bool stolen)
        {
            return SellPriceDollars(defId, _tuning.DefaultItemQuality, context, skills, held, stolen);
        }

        public int SellPriceDollars(
            string defId,
            byte quality,
            TraderContext context,
            PlayerTradeSkills skills,
            int held,
            bool stolen)
        {
            if (IsCash(defId))
            {
                return 1;
            }

            var bid = Bid(defId, quality, context, skills, held, stolen);
            var dollars = Math.Floor(bid / CashWorth.W(context.Collapse01));
            return Math.Max(0, ToInt(dollars));
        }

        public double ValueOfCash(int dollars, double collapse01)
        {
            return dollars * CashWorth.W(collapse01);
        }

        public bool CivilianRefusesCategory(string defId)
        {
            if (IsCash(defId) || !_values.TryGet(defId, out var item))
            {
                return false;
            }

            return item.Category == ItemCategory.Weapon
                || item.Category == ItemCategory.Generic
                || item.Category == ItemCategory.Material;
        }

        public static int ToInt(double value)
        {
            if (value >= int.MaxValue)
            {
                return int.MaxValue;
            }

            if (value <= int.MinValue)
            {
                return int.MinValue;
            }

            return (int)value;
        }
    }
}
