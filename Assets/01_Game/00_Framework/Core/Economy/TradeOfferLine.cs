// One offer line: the exact stack key (defId + quality + stolen owner) and how many units.
using System;
using Zombera.Inventory;

namespace Zombera.Economy
{
    public readonly struct TradeOfferLine
    {
        public readonly string DefId;
        public readonly int Quantity;
        public readonly ItemStackKey Key;

        public TradeOfferLine(string defId, int quantity, byte quality, long stolenFromOwnerKey)
        {
            DefId = defId ?? string.Empty;
            Quantity = quantity;
            if (string.Equals(DefId, EconomyIds.CurrencyCash, StringComparison.Ordinal))
            {
                quality = EconomyIds.CurrencyCashQuality;
                stolenFromOwnerKey = 0;
            }

            Key = new ItemStackKey(DefId, quality, stolenFromOwnerKey);
        }

        public TradeOfferLine(in ItemStackKey key, int quantity)
            : this(key.DefId, quantity, key.Quality, key.StolenFromOwnerKey)
        {
        }

        public TradeOfferLine(string defId, int quantity)
            : this(defId, quantity, 1, 0)
        {
        }

        public TradeOfferLine(string defId, int quantity, long stolenFromOwnerKey)
            : this(defId, quantity, 1, stolenFromOwnerKey)
        {
        }
    }
}
