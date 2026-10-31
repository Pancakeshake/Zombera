// Job content for the four construction types (PLAN §6.1): type id, grid column, work amount,
// worker cap and the required-item bag. The owner id is the StructureId, so a job survives a tier
// change and a save round trip without carrying a second identity.
using System;
using System.Globalization;
using Zombera.Jobs;

namespace Zombera.Building
{
    /// <summary>
    /// Builds the <see cref="JobSpec"/> the board posts for a construction job. Nothing here touches
    /// Unity or Inventory; the required-item bag is the §6.1 cost list encoded as "itemId:count".
    /// </summary>
    public static class ConstructionJobSpec
    {
        public const string BuildTypeId = "build";
        public const string UpgradeTypeId = "upgrade";
        public const string DeconstructTypeId = "deconstruct";
        public const string RepairTypeId = "repair";

        /// <summary>Squad Jobs' Engineering skill key (PLAN §6.1 / D2).</summary>
        public const string SkillKey = "engineering";

        private const int MaxWorkersCap = 8;

        public static string TypeIdOf(ConstructionJobType jobType)
        {
            switch (jobType)
            {
                case ConstructionJobType.Build:
                    return BuildTypeId;
                case ConstructionJobType.Upgrade:
                    return UpgradeTypeId;
                case ConstructionJobType.Deconstruct:
                    return DeconstructTypeId;
                case ConstructionJobType.Repair:
                    return RepairTypeId;
                default:
                    throw new ArgumentOutOfRangeException(nameof(jobType), jobType, "Unknown construction job type.");
            }
        }

        /// <summary>build/upgrade/deconstruct share Construct; repair has its own Repair column.</summary>
        public static string ColumnIdOf(ConstructionJobType jobType) =>
            jobType == ConstructionJobType.Repair ? JobColumns.Repair : JobColumns.Construct;

        /// <summary>Maps a board type id back to its job type (used when rebuilding the poster after a load).</summary>
        public static bool TryParseTypeId(string typeId, out ConstructionJobType jobType)
        {
            switch (typeId)
            {
                case BuildTypeId:
                    jobType = ConstructionJobType.Build;
                    return true;
                case UpgradeTypeId:
                    jobType = ConstructionJobType.Upgrade;
                    return true;
                case DeconstructTypeId:
                    jobType = ConstructionJobType.Deconstruct;
                    return true;
                case RepairTypeId:
                    jobType = ConstructionJobType.Repair;
                    return true;
                default:
                    jobType = ConstructionJobType.Build;
                    return false;
            }
        }

        /// <summary>
        /// PLAN §6.6: the Inventory container and the Crafting station are registered when a piece is
        /// completed. A repair or a deconstruct must not register them a second time.
        /// </summary>
        public static bool RegistersWorldServicesOnComplete(ConstructionJobType jobType) =>
            jobType == ConstructionJobType.Build;

        /// <summary>
        /// One spec at the piece's §6.1 work amount. <paramref name="worldCentre"/> is the world-space
        /// ground point of the piece; the job position is a point on the 0.6 m outer ring, never the centre.
        /// </summary>
        public static JobSpec Create(
            ConstructionJobType jobType,
            StructureRecord record,
            BuildPieceDef def,
            Vec3 worldCentre,
            float yawDegrees)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            var targetTier = TargetTierOf(jobType, record.Tier, def);
            var cost = ConstructionJobRules.ReservedMaterials(jobType, def, record.Tier, targetTier, record.Hp);
            var position = ConstructionWorkPoint.DefaultRingPoint(def, worldCentre, yawDegrees);

            return new JobSpec
            {
                TypeId = TypeIdOf(jobType),
                ColumnId = ColumnIdOf(jobType),
                Position = position,
                RectSize = JobVec2.Zero,
                Radius = ConstructionWorkPoint.Radius(def),
                WorkAmount = ConstructionJobRules.WorkAmount(jobType, def, record.Tier, targetTier, record.Hp),
                SkillKey = SkillKey,
                MinLevel = 0,
                RequiredItems = EncodeCost(cost),
                StationId = null,
                OwnerKind = (byte)OwnerKind.Structure,
                OwnerId = record.StructureId.Value,
                MaxWorkers = ClampWorkers(ConstructionJobRules.MaxWorkers(jobType, def)),
                Noise = NoiseClass.Normal,
                Outdoor = true,
                Repeat = false,
                HandlerAwardsXp = false,
                PriorityBias = 0
            };
        }

        /// <summary>Upgrade targets tier + 1; every other type stays on the record's tier.</summary>
        public static int TargetTierOf(ConstructionJobType jobType, int currentTier, BuildPieceDef def)
        {
            if (jobType != ConstructionJobType.Upgrade)
            {
                return currentTier;
            }

            if (def == null)
            {
                throw new ArgumentNullException(nameof(def));
            }

            return Math.Min(currentTier + 1, def.MaxTier);
        }

        /// <summary>Encodes a cost row as "itemId:count" lines for <see cref="JobSpec.RequiredItems"/>.</summary>
        public static string[] EncodeCost(ItemCost[] cost)
        {
            if (cost == null || cost.Length == 0)
            {
                return Array.Empty<string>();
            }

            var lines = new string[cost.Length];
            for (var i = 0; i < cost.Length; i++)
            {
                lines[i] = cost[i].ItemId + ":" + cost[i].Count.ToString(CultureInfo.InvariantCulture);
            }

            return lines;
        }

        /// <summary>Reads back the cost bag; invalid or empty lines are skipped.</summary>
        public static ItemCost[] DecodeCost(string[] lines)
        {
            if (lines == null || lines.Length == 0)
            {
                return Array.Empty<ItemCost>();
            }

            var cost = new ItemCost[lines.Length];
            var count = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                if (!TryReadLine(lines[i], out var line))
                {
                    continue;
                }

                cost[count] = line;
                count++;
            }

            if (count == 0)
            {
                return Array.Empty<ItemCost>();
            }

            if (count == cost.Length)
            {
                return cost;
            }

            var trimmed = new ItemCost[count];
            Array.Copy(cost, trimmed, count);
            return trimmed;
        }

        private static bool TryReadLine(string text, out ItemCost cost)
        {
            cost = default;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            var separator = text.LastIndexOf(':');
            if (separator <= 0 || separator >= text.Length - 1)
            {
                return false;
            }

            var itemId = text.Substring(0, separator);
            var countText = text.Substring(separator + 1);
            if (!int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
            {
                return false;
            }

            cost = new ItemCost(itemId, count);
            return true;
        }

        private static int ClampWorkers(int workers)
        {
            if (workers < 1)
            {
                return 1;
            }

            return workers > MaxWorkersCap ? MaxWorkersCap : workers;
        }
    }
}
