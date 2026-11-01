// Fixed v1 job-column table: ids, default skill keys, type-id mapping and posture/noise column facts.
using System;

namespace Zombera.Jobs
{
    public static class JobColumns
    {
        public const int Count = 11;

        public const string Guard = "guard";
        public const string Patrol = "patrol";
        public const string Medic = "medic";
        public const string Construct = "construct";
        public const string Repair = "repair";
        public const string Landscape = "landscape";
        public const string Craft = "craft";
        public const string Cook = "cook";
        public const string Haul = "haul";
        public const string Scavenge = "scavenge";
        public const string Farm = "farm";

        // Reserved for later phases; deliberately absent from the grid.
        public const string Scout = "scout";

        public const int GuardIndex = 0;
        public const int PatrolIndex = 1;
        public const int MedicIndex = 2;
        public const int ConstructIndex = 3;
        public const int RepairIndex = 4;
        public const int LandscapeIndex = 5;
        public const int CraftIndex = 6;
        public const int CookIndex = 7;
        public const int HaulIndex = 8;
        public const int ScavengeIndex = 9;
        public const int FarmIndex = 10;

        private static readonly string[] ColumnIds =
        {
            Guard, Patrol, Medic, Construct, Repair, Landscape, Craft, Cook, Haul, Scavenge, Farm
        };

        // Base Building may later swap the Engineering key; this is the one table that decides it.
        private static readonly string[] SkillKeys =
        {
            "vigilance", "vigilance", "medical", "engineering", "engineering",
            "landscaping", "crafting", "cooking", "strength", "scavenging", "farming"
        };

        public static string IdAt(int columnIndex) => (uint)columnIndex < Count ? ColumnIds[columnIndex] : null;

        public static string SkillKeyAt(int columnIndex) => (uint)columnIndex < Count ? SkillKeys[columnIndex] : null;

        public static int IndexOf(string columnId)
        {
            switch (columnId)
            {
                case Guard: return GuardIndex;
                case Patrol: return PatrolIndex;
                case Medic: return MedicIndex;
                case Construct: return ConstructIndex;
                case Repair: return RepairIndex;
                case Landscape: return LandscapeIndex;
                case Craft: return CraftIndex;
                case Cook: return CookIndex;
                case Haul: return HaulIndex;
                case Scavenge: return ScavengeIndex;
                case Farm: return FarmIndex;
                default: return -1;
            }
        }

        public static string SkillKeyOf(string columnId)
        {
            var index = IndexOf(columnId);
            return index >= 0 ? SkillKeys[index] : null;
        }

        public static bool IsNoisyOutdoor(string columnId) =>
            columnId == Construct || columnId == Landscape || columnId == Scavenge;

        public static bool PausesOnAlert(string columnId) => columnId != Guard && columnId != Medic;

        public static bool IsGuardOrPatrol(string columnId) => columnId == Guard || columnId == Patrol;

        public static string ColumnOfType(string typeId)
        {
            switch (typeId)
            {
                case "build":
                case "upgrade":
                case "deconstruct":
                    return Construct;
                case "repair":
                    return Repair;
                case "landscape":
                    return Landscape;
                case "craft":
                    return Craft;
                case "cook":
                case "butcher":
                    return Cook;
                case "haul":
                case "fetch_water":
                    return Haul;
                case "plant":
                case "water":
                case "harvest":
                    return Farm;
                case "loot":
                case "search":
                    return Scavenge;
                case "guard":
                    return Guard;
                case "patrol":
                    return Patrol;
                case "treat":
                case "rescue":
                    return Medic;
                default:
                    return null;
            }
        }
    }
}
