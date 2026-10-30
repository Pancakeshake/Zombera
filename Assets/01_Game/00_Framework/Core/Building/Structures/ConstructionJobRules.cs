// Work, materials and worker rules for the four job types (PLAN §6.1, §6.3).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Maps a job type to the exact §6.1 workAmount, reserved material list and worker cap.
    /// All arithmetic is delegated to Data (BuildTierTable / RepairCost), so the formulas live once.
    /// </summary>
    public static class ConstructionJobRules
    {
        /// <summary>Work amount in game-minutes at skill 0 (PLAN §6.1).</summary>
        public static float WorkAmount(
            ConstructionJobType jobType,
            BuildPieceDef def,
            int currentTier,
            int targetTier,
            float currentHp)
        {
            RequireDef(def);
            switch (jobType)
            {
                case ConstructionJobType.Build:
                    return def.BuildMinutesAt(currentTier);
                case ConstructionJobType.Upgrade:
                    return def.UpgradeMinutes(currentTier, targetTier);
                case ConstructionJobType.Deconstruct:
                    return BuildTierTable.DeconstructMinutes(def, currentTier);
                case ConstructionJobType.Repair:
                    return RepairCost.MinutesFromHp(def, currentTier, currentHp);
                default:
                    throw new ArgumentOutOfRangeException(nameof(jobType), jobType, "Unknown construction job type.");
            }
        }

        /// <summary>Materials reserved while the job runs; deconstruct reserves nothing.</summary>
        public static ItemCost[] ReservedMaterials(
            ConstructionJobType jobType,
            BuildPieceDef def,
            int currentTier,
            int targetTier,
            float currentHp)
        {
            RequireDef(def);
            switch (jobType)
            {
                case ConstructionJobType.Build:
                    return CloneCost(def.CostAt(currentTier));
                case ConstructionJobType.Upgrade:
                    return CloneCost(def.CostAt(targetTier));
                case ConstructionJobType.Deconstruct:
                    return Array.Empty<ItemCost>();
                case ConstructionJobType.Repair:
                    return RepairCost.FromHp(def, currentTier, currentHp);
                default:
                    throw new ArgumentOutOfRangeException(nameof(jobType), jobType, "Unknown construction job type.");
            }
        }

        /// <summary>Worker cap for the job (PLAN §6.1).</summary>
        public static int MaxWorkers(ConstructionJobType jobType, BuildPieceDef def)
        {
            RequireDef(def);
            switch (jobType)
            {
                case ConstructionJobType.Upgrade:
                    return Math.Min(StructureTuning.UpgradeMaxWorkers, def.MaxWorkers);
                case ConstructionJobType.Deconstruct:
                    return StructureTuning.DeconstructMaxWorkers;
                default:
                    return def.MaxWorkers;
            }
        }

        private static ItemCost[] CloneCost(ItemCost[] cost)
        {
            if (cost == null || cost.Length == 0)
            {
                return Array.Empty<ItemCost>();
            }

            return (ItemCost[])cost.Clone();
        }

        private static void RequireDef(BuildPieceDef def)
        {
            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }
        }
    }
}
