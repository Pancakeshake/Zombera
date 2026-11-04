// M4 Traps folder rules, split out so CraftingItemCatalog.cs stays under the 500-line cap.
using System.Collections.Generic;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed partial class CraftingItemTable
    {
        private static void ValidateTraps(CraftingItem item, string prefix, List<string> errors)
        {
            RequirePrefix(item, "trap_", prefix, errors);
            RequireItemType(item, 0, "ItemType.Generic", prefix, errors);
            RequireStackable(item, true, prefix, errors);
            RequireZero(item.MaxDurability, "maxDurability", prefix, errors);
            RequireZero(item.ToolTier, "toolTier", prefix, errors);
            RequireHeal(item, false, prefix, errors);
        }
    }
}
