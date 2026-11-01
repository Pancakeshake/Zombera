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
        // The six ids below were repointed onto the ids the live item catalog actually authors
        // (Assets/02_Shared/ScriptableObjects/Items); the const names are stable API.
        public const string Log = "mat_wood";
        public const string WoodPlank = "mat_plank";
        public const string Nails = "mat_nails";
        public const string ScrapMetal = "mat_scrap_metal";
        public const string SheetMetal = "mat_metal_sheet";
        public const string Concrete = "mat_stone";
        public const string Brick = "mat_clay";
        public const string Wire = "mat_wire";
        public const string Rope = "mat_rope";
        public const string Glass = "mat_glass";

        // Deliberately the same value as Wire: the tree has no separate barbed-wire item, and the
        // catalogue's barbed_wire row therefore charges mat_wire. Kept as its own const for the row's
        // intent. A per-tier cost row must not spend both consts, or it repeats the same material.
        public const string BarbedWire = "mat_wire";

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
