// The eight station type ids plus the hand-craft sentinel (PLAN.md §8). Pure data.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public static class StationTypes
    {
        public const string None = "none";
        public const string Workbench = "workbench";
        public const string Campfire = "campfire";
        public const string CookingStove = "cooking_stove";
        public const string Forge = "forge";
        public const string SewingTable = "sewing_table";
        public const string ChemBench = "chem_bench";
        public const string Sawhorse = "sawhorse";
        public const string AmmoPress = "ammo_press";

        private static readonly string[] StationIds =
        {
            Workbench,
            Campfire,
            CookingStove,
            Forge,
            SewingTable,
            ChemBench,
            Sawhorse,
            AmmoPress
        };

        public static IReadOnlyList<string> All
        {
            get { return StationIds; }
        }

        public static bool IsKnown(string typeId)
        {
            if (string.IsNullOrEmpty(typeId))
            {
                return false;
            }

            if (string.Equals(typeId, None, StringComparison.Ordinal))
            {
                return true;
            }

            for (var i = 0; i < StationIds.Length; i++)
            {
                if (string.Equals(StationIds[i], typeId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Highest legal tier: 3 for workbench/forge, 1 for every other known station, 0 unknown.</summary>
        public static int MaxTier(string typeId)
        {
            if (string.Equals(typeId, Workbench, StringComparison.Ordinal) ||
                string.Equals(typeId, Forge, StringComparison.Ordinal))
            {
                return 3;
            }

            return IsKnown(typeId) ? 1 : 0;
        }

        public static bool IsCookStation(string typeId)
        {
            return string.Equals(typeId, Campfire, StringComparison.Ordinal) ||
                   string.Equals(typeId, CookingStove, StringComparison.Ordinal);
        }

        /// <summary>Only these three stations raise a stealth light while a craft job is ticked there.</summary>
        public static bool CanBeLit(string typeId)
        {
            return string.Equals(typeId, Campfire, StringComparison.Ordinal) ||
                   string.Equals(typeId, CookingStove, StringComparison.Ordinal) ||
                   string.Equals(typeId, Forge, StringComparison.Ordinal);
        }
    }
}
