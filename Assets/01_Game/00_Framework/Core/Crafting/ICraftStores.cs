// LOCAL seam mirroring Inventory's agreed ItemStoreSet (bag-first, atomic) from PLAN.md §3/§13.
// C2 swaps this interface for Inventory's real type; crafting code must not grow past these five calls.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    /// <summary>One taken instance group; quality tier travels with the def so roll inputs can average it.</summary>
    [Serializable]
    public struct TakenItem
    {
        public string DefId;
        public int Qty;
        public int QualityTier;

        public static TakenItem Create(string defId, int qty, int qualityTier)
        {
            return new TakenItem { DefId = defId, Qty = qty, QualityTier = qualityTier };
        }
    }

    /// <summary>
    /// Bag-first store set. <see cref="TryTakeAll"/> is all-or-nothing: on false the stores must be
    /// unchanged, which is what lets the job handler consume inputs exactly once.
    /// </summary>
    public interface ICraftStores
    {
        bool CanTakeAll(IReadOnlyList<IngredientLine> lines);

        bool TryTakeAll(IReadOnlyList<IngredientLine> lines, List<TakenItem> taken);

        bool TryAdd(string defId, int qty, int qualityTier);

        int CountTag(string tag);

        int Count(string defId);
    }
}
