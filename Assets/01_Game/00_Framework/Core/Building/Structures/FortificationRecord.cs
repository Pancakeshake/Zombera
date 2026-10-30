// Persisted fortification link (PLAN §8.3): a house stable key plus an opening kind and index.
namespace Zombera.Building
{
    /// <summary>
    /// The house-side identity of a fortification. <see cref="HouseKey"/> is
    /// <c>HouseOwnershipStore.BuildStableKey</c>; it is deliberately not a runtime house id.
    /// </summary>
    public sealed class FortificationRecord
    {
        public string HouseKey { get; set; }

        /// <summary>0 door, 1 window, 2 wall panel (PLAN §8.3).</summary>
        public OpeningKind OpeningKind { get; set; }

        /// <summary>Door index, window index or wall segment index.</summary>
        public int Index { get; set; }

        public StructureId StructureId { get; set; }

        public byte Tier { get; set; }

        public float Hp { get; set; }

        public FortificationRecord()
        {
            HouseKey = string.Empty;
        }

        public FortificationRecord(
            string houseKey,
            OpeningKind openingKind,
            int index,
            StructureId structureId,
            byte tier,
            float hp)
        {
            HouseKey = houseKey ?? string.Empty;
            OpeningKind = openingKind;
            Index = index;
            StructureId = structureId;
            Tier = tier;
            Hp = hp;
        }
    }
}
