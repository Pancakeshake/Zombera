// C6 item salvage execution: roll the table, destroy the chosen instance, add the yield through the
// stores. The roll is the same SalvageRules the lab and the C5 preview use.
using System;
using System.Collections.Generic;
using Zombera.Core;

namespace Zombera.Crafting
{
    public struct SalvageOutcome
    {
        public long InstanceId;
        public string DefId;
        public int TotalQuantity;
        public int LineCount;
        public float Xp;
    }

    public static class SalvageExecutor
    {
        /// <summary>
        ///     Rolls one item's yield. Inventory-backed stores commit the take and the yields together.
        /// </summary>
        public static bool TryExecute(
            IItemInstances items,
            ICraftStores stores,
            SalvageTable table,
            long instanceId,
            IReadOnlyList<string> tags,
            string propRole,
            float level,
            IRandomSource random,
            Func<string, int> capFor,
            SalvageYield[] buffer,
            out SalvageOutcome outcome)
        {
            outcome = default;
            ItemInstanceState target;
            if (items == null || stores == null || table == null || buffer == null ||
                !items.TryGetInstance(instanceId, out target))
            {
                return false;
            }

            var result = SalvageRules.Roll(
                table, target.DefId, tags, propRole, target.Condition, level, random, capFor, buffer);
            if (!result.Found)
            {
                return false;
            }

            if (!TryApply(items, stores, instanceId, buffer, result.LineCount))
                return false;

            outcome = new SalvageOutcome
            {
                InstanceId = instanceId,
                DefId = target.DefId,
                TotalQuantity = result.TotalQuantity,
                LineCount = result.LineCount
            };
            return true;
        }

        private static bool TryApply(
            IItemInstances items, ICraftStores stores, long instanceId, SalvageYield[] yields, int lineCount)
        {
            if (stores is InventoryCraftStores inventory && ReferenceEquals(items, stores))
                return inventory.TrySalvageInstance(instanceId, yields, lineCount);

            if (!items.TryTakeInstance(instanceId, 1, out _))
                return false;
            for (var i = 0; i < lineCount; i++)
                if (yields[i].Qty > 0)
                    stores.TryAdd(yields[i].DefId, yields[i].Qty, 1);
            return true;
        }
    }

    /// <summary>Recipe-side helpers: the equivalent craft row, its input cap and the 50% salvage XP.</summary>
    public static class CraftingSalvage
    {
        /// <summary>First non-repair recipe producing <paramref name="defId"/>; null when none.</summary>
        public static RecipeDef FindCraftRecipe(RecipeCatalog catalog, string defId)
        {
            if (catalog == null || string.IsNullOrEmpty(defId))
            {
                return null;
            }

            for (var i = 0; i < catalog.All.Count; i++)
            {
                var recipe = catalog.All[i];
                if (recipe == null || recipe.IsRepair || recipe.Outputs == null)
                {
                    continue;
                }

                for (var o = 0; o < recipe.Outputs.Count; o++)
                {
                    if (string.Equals(recipe.Outputs[o].DefId, defId, StringComparison.Ordinal))
                    {
                        return recipe;
                    }
                }
            }

            return null;
        }

        /// <summary>
        ///     The recipe input requirement for a yielded defId, or 0 when the row has no direct line.
        ///     Tag-input capping is the caller's job (it owns the item-tag vocabulary).
        /// </summary>
        public static int DirectInputCap(RecipeDef recipe, string defId)
        {
            if (recipe == null || recipe.Inputs == null || string.IsNullOrEmpty(defId))
            {
                return 0;
            }

            var cap = 0;
            for (var i = 0; i < recipe.Inputs.Count; i++)
            {
                var line = recipe.Inputs[i];
                if (!line.UsesTag && string.Equals(line.DefId, defId, StringComparison.Ordinal) && line.Qty > cap)
                {
                    cap = line.Qty;
                }
            }

            return cap;
        }

        /// <summary>50% of the equivalent craft XP (PLAN.md §5/§11). Unknown outputs award nothing.</summary>
        public static float XpForSalvage(RecipeCatalog catalog, string defId, float level)
        {
            var recipe = FindCraftRecipe(catalog, defId);
            return recipe == null ? 0f : SalvageRules.SalvageXp(recipe, level, 1f);
        }
    }
}
