using System;
using System.Collections.Generic;
using Zombera.AI;

namespace Zombera.Inventory.Bridges
{
    /// <summary>
    /// Corpse garments from UMA Zombies' runtime <see cref="BakedBodyOutfits" /> table.
    /// Hair and Beard are skipped here as well as by <see cref="CorpseLootPlanner" />: they are
    /// non-equip slots and must never become loot. The race suffix is the table's own value.
    /// </summary>
    public sealed class BakedBodyCorpseOutfitSource : ICorpseOutfitSource
    {
        private readonly List<BakedBodyOutfitSlot> _slots = new List<BakedBodyOutfitSlot>(8);

        public bool TryGetOutfit(string bodyId, List<CorpseOutfitSlot> into, out string raceSuffix)
        {
            if (into == null)
            {
                raceSuffix = string.Empty;
                return false;
            }

            if (!BakedBodyOutfits.TryGetOutfit(bodyId, _slots, out raceSuffix))
            {
                into.Clear();
                return false;
            }

            CopyEquipSlots(_slots, into);
            return true;
        }

        /// <summary>Pure copy used by the adapter and its EditMode test.</summary>
        public static void CopyEquipSlots(
            IReadOnlyList<BakedBodyOutfitSlot> slots,
            List<CorpseOutfitSlot> into)
        {
            if (into == null)
            {
                return;
            }

            into.Clear();
            if (slots == null)
            {
                return;
            }

            for (var i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (IsSkipped(slot.slot))
                {
                    continue;
                }

                into.Add(new CorpseOutfitSlot(slot.slot, slot.recipeName, slot.recipeBase));
            }
        }

        public static bool IsSkipped(string slot)
        {
            return string.Equals(slot, "Hair", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(slot, "Beard", StringComparison.OrdinalIgnoreCase);
        }
    }
}
