using System;

namespace Zombera.Inventory
{
    public readonly struct ItemStackKey : IEquatable<ItemStackKey>
    {
        public ItemStackKey(string defId, byte quality, long stolenFromOwnerKey)
        {
            DefId = defId ?? string.Empty;
            Quality = quality;
            StolenFromOwnerKey = stolenFromOwnerKey;
        }

        public string DefId { get; }
        public byte Quality { get; }
        public long StolenFromOwnerKey { get; }

        public bool Equals(ItemStackKey other)
        {
            return Quality == other.Quality &&
                   StolenFromOwnerKey == other.StolenFromOwnerKey &&
                   string.Equals(DefId, other.DefId, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is ItemStackKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(DefId);
                hash = (hash * 397) ^ Quality;
                hash = (hash * 397) ^ StolenFromOwnerKey.GetHashCode();
                return hash;
            }
        }

        public override string ToString()
        {
            return DefId + "|" + Quality + "|" + StolenFromOwnerKey;
        }

        public static bool operator ==(ItemStackKey left, ItemStackKey right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(ItemStackKey left, ItemStackKey right)
        {
            return !left.Equals(right);
        }
    }
}
