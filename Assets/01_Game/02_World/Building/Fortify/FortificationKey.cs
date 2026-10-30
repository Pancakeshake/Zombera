// Dictionary key for a fortification: the house's STABLE save key plus the opening kind and stable index
// (PLAN §3.2/§8.3). Never a runtime house id and never WorldEntityId, so a proxy<->real swap cannot orphan a record.

using System;
using Zombera.Building;

namespace Zombera.World.Building
{
    /// <summary>Immutable fortification identity; <see cref="HouseKey" /> is HouseOwnershipStore.BuildStableKey.</summary>
    public readonly struct FortificationKey : IEquatable<FortificationKey>
    {
        public readonly string HouseKey;
        public readonly OpeningKind OpeningKind;
        public readonly int Index;

        public FortificationKey(string houseKey, OpeningKind openingKind, int index)
        {
            HouseKey = houseKey ?? string.Empty;
            OpeningKind = openingKind;
            Index = index;
        }

        public bool IsValid => !string.IsNullOrEmpty(HouseKey) && Index >= 0;

        public bool Equals(FortificationKey other) =>
            Index == other.Index &&
            OpeningKind == other.OpeningKind &&
            string.Equals(HouseKey, other.HouseKey, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is FortificationKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(HouseKey ?? string.Empty);
                hash = (hash * 397) ^ (int)OpeningKind;
                return (hash * 397) ^ Index;
            }
        }

        public override string ToString() => HouseKey + "|" + OpeningKind + "|" + Index;
    }
}
