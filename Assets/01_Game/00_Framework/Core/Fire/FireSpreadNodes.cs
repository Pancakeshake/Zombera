// Scope: F0 fire core - turns one building piece into a FireSpreadNode (stable id, material flammability, rain wetness).
using Zombera.Building;

namespace Zombera.Fire
{
    public static class FireSpreadNodes
    {
        /// <summary>Folds a structure id into the node id the roll hashes; the same structure keeps it across save and reload.</summary>
        public static int FoldId(long structureId) => (int)(structureId ^ (structureId >> 32));

        /// <summary>Rain wets a piece only when its fire is not sheltered.</summary>
        public static float WetnessOf(bool sheltered, float rain01)
        {
            if (sheltered || rain01 <= 0f) return 0f;
            return rain01 > 1f ? 1f : rain01;
        }

        public static FireSpreadNode Make(FireSpreadTuning tuning, long structureId, float x, float z,
            MaterialClass material, bool sheltered, float rain01, bool burning)
        {
            return new FireSpreadNode
            {
                Id = FoldId(structureId),
                X = x,
                Z = z,
                Flammability01 = tuning.FlammabilityOf(material),
                Wetness01 = WetnessOf(sheltered, rain01),
                Burning = burning,
            };
        }
    }
}
