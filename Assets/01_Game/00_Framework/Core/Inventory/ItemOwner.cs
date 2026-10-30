using System;
using System.Globalization;

namespace Zombera.Inventory
{
    public readonly struct ItemOwner : IEquatable<ItemOwner>
    {
        private const long PersonKind = 1L;
        private const string HouseholdPrefix = "household:";
        private const string FactionPrefix = "faction:";
        private const ulong FnvOffset = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        private ItemOwner(OwnerKind kind, string key, int personId, long stolenKey)
        {
            Kind = kind;
            Key = key ?? string.Empty;
            PersonId = personId;
            StolenKey = stolenKey;
        }

        public static ItemOwner None
        {
            get { return new ItemOwner(OwnerKind.None, string.Empty, 0, 0L); }
        }

        public static ItemOwner Player
        {
            get { return new ItemOwner(OwnerKind.Player, "player", 0, 0L); }
        }

        public static ItemOwner Household(string houseStableKey)
        {
            var key = houseStableKey ?? string.Empty;
            return new ItemOwner(OwnerKind.Household, key, 0, Hash(HouseholdPrefix + key));
        }

        public static ItemOwner Person(int personId)
        {
            // Mirrors Stealth's PerceptionKeys.Person packing: kind 1 in the high 32 bits.
            var stolenKey = (PersonKind << 32) | (uint)personId;
            return new ItemOwner(
                OwnerKind.Person,
                personId.ToString(CultureInfo.InvariantCulture),
                personId,
                stolenKey);
        }

        public static ItemOwner Faction(string factionId)
        {
            var key = factionId ?? string.Empty;
            return new ItemOwner(OwnerKind.Faction, key, 0, Hash(FactionPrefix + key));
        }

        public OwnerKind Kind { get; }
        public string Key { get; }
        public int PersonId { get; }
        public long StolenKey { get; }

        public bool Equals(ItemOwner other)
        {
            return Kind == other.Kind &&
                   PersonId == other.PersonId &&
                   StolenKey == other.StolenKey &&
                   string.Equals(Key, other.Key, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is ItemOwner other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Kind;
                hash = (hash * 397) ^ PersonId;
                hash = (hash * 397) ^ StolenKey.GetHashCode();
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Key);
                return hash;
            }
        }

        public override string ToString()
        {
            return Kind + ":" + Key;
        }

        public static bool operator ==(ItemOwner left, ItemOwner right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(ItemOwner left, ItemOwner right)
        {
            return !left.Equals(right);
        }

        private static long Hash(string value)
        {
            // FNV-1a64 over "household:"+key / "faction:"+key; each UTF-16 char contributes
            // its low byte then its high byte. The result is never 0 (0 means "clean").
            var hash = FnvOffset;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                hash ^= (byte)(c & 0xFF);
                hash *= FnvPrime;
                hash ^= (byte)(c >> 8);
                hash *= FnvPrime;
            }

            return hash == 0UL ? 1L : (long)hash;
        }
    }
}
