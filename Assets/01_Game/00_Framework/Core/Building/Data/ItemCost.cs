// One material line in a cost, refund or repair bill: item id plus integer count.
using System;
using System.Globalization;

namespace Zombera.Building
{
    /// <summary>A single material requirement. Counts are integers; refunds may drop zero lines.</summary>
    public readonly struct ItemCost : IEquatable<ItemCost>
    {
        public readonly string ItemId;
        public readonly int Count;

        public ItemCost(string itemId, int count)
        {
            ItemId = itemId;
            Count = count;
        }

        public bool Equals(ItemCost other) =>
            string.Equals(ItemId, other.ItemId, StringComparison.Ordinal) && Count == other.Count;

        public override bool Equals(object obj) => obj is ItemCost other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((ItemId != null ? ItemId.GetHashCode() : 0) * 397) ^ Count;
            }
        }

        public static bool operator ==(ItemCost a, ItemCost b) => a.Equals(b);

        public static bool operator !=(ItemCost a, ItemCost b) => !a.Equals(b);

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "{0} x{1}", ItemId, Count);
    }
}
