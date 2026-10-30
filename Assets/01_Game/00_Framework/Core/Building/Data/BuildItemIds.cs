// Canonical item/station/container ids used by the catalogue (PLAN §4.2/§4.3).
using System;
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>
    /// The closed id sets the catalogue is allowed to reference: the 11 coordination-confirmed
    /// material ids, Crafting's 8 station type ids and the four pending container type ids.
    /// </summary>
    public static class BuildItemIds
    {
        public const string Log = "mat_log";
        public const string WoodPlank = "mat_wood_plank";
        public const string Nails = "mat_nails";
        public const string ScrapMetal = "mat_scrap_metal";
        public const string SheetMetal = "mat_sheet_metal";
        public const string Concrete = "mat_concrete";
        public const string Brick = "mat_brick";
        public const string Wire = "mat_wire";
        public const string Rope = "mat_rope";
        public const string Glass = "mat_glass";
        public const string BarbedWire = "mat_barbed_wire";

        public const string StationWorkbench = "workbench";
        public const string StationCampfire = "campfire";
        public const string StationCookingStove = "cooking_stove";
        public const string StationForge = "forge";
        public const string StationSewingTable = "sewing_table";
        public const string StationChemBench = "chem_bench";
        public const string StationSawhorse = "sawhorse";
        public const string StationAmmoPress = "ammo_press";

        public const string ContainerCrateSmall = "crate_small";
        public const string ContainerShelfWide = "shelf_wide";
        public const string ContainerLockerTall = "locker_tall";
        public const string ContainerStashHidden = "stash_hidden";

        private static readonly string[] MaterialIds =
        {
            Log, WoodPlank, Nails, ScrapMetal, SheetMetal,
            Concrete, Brick, Wire, Rope, Glass, BarbedWire
        };

        private static readonly string[] StationTypeIds =
        {
            StationWorkbench, StationCampfire, StationCookingStove, StationForge,
            StationSewingTable, StationChemBench, StationSawhorse, StationAmmoPress
        };

        private static readonly string[] ContainerTypeIds =
        {
            ContainerCrateSmall, ContainerShelfWide, ContainerLockerTall, ContainerStashHidden
        };

        public static IReadOnlyList<string> AllowedMaterialIds => MaterialIds;

        public static IReadOnlyList<string> CraftingStationTypeIds => StationTypeIds;

        public static IReadOnlyList<string> ContainerTypeIdsList => ContainerTypeIds;

        public static bool IsAllowedMaterial(string itemId) => Contains(MaterialIds, itemId);

        public static bool IsCraftingStation(string stationTypeId) => Contains(StationTypeIds, stationTypeId);

        public static bool IsContainerType(string containerTypeId) => Contains(ContainerTypeIds, containerTypeId);

        private static bool Contains(string[] ids, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            for (var i = 0; i < ids.Length; i++)
            {
                if (string.Equals(ids[i], value, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
