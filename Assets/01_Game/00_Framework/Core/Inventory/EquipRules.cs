using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public static class EquipRules
    {
        private const string BackpackPrefix = "Backpack";
        private const string StrapsPrefix = "Backpack_Straps";

        private static readonly EquipRule[] _denyRules =
        {
            new EquipRule(
                BackpackPrefix,
                StrapsPrefix,
                "a backpack asset already contains its harness")
        };

        public static IReadOnlyList<EquipRule> BakedDenyList { get { return _denyRules; } }

        public static bool IsDenied(
            ItemDef def,
            EquipSlot target,
            IReadOnlyList<ItemDef> occupying)
        {
            if (def == null || occupying == null || occupying.Count == 0)
            {
                return false;
            }

            if (!EquipSlots.IsGarmentSlot(target))
            {
                return false;
            }

            var candidate = def.RecipeBaseName;
            if (string.IsNullOrEmpty(candidate))
            {
                return false;
            }

            for (var i = 0; i < occupying.Count; i++)
            {
                var other = occupying[i];
                if (other == null || ReferenceEquals(other, def))
                {
                    continue;
                }

                if (PairConflicts(candidate, other.RecipeBaseName))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool PairConflicts(string left, string right)
        {
            return (IsBackpack(left) && IsStraps(right)) ||
                   (IsStraps(left) && IsBackpack(right));
        }

        private static bool IsStraps(string name)
        {
            return !string.IsNullOrEmpty(name) &&
                   name.StartsWith(StrapsPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBackpack(string name)
        {
            return !string.IsNullOrEmpty(name) &&
                   name.StartsWith(BackpackPrefix, StringComparison.OrdinalIgnoreCase) &&
                   !IsStraps(name);
        }
    }
}
