// Immutable catalogue row for one building piece (PLAN §4.4).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// One catalogue row. Tier-indexed arrays are length <see cref="TierSlots"/> and are read by
    /// absolute tier (index 1..4); index 0 and tiers outside MinTier..MaxTier are empty/zero.
    /// Instances are immutable after construction; arrays handed out are read-only by convention.
    /// </summary>
    public sealed class BuildPieceDef
    {
        /// <summary>Tier arrays are indexed 1..4, so slot 0 is unused.</summary>
        public const int TierSlots = 5;

        public string Id { get; }
        public BuildCategory Category { get; }
        public int MinTier { get; }
        public int MaxTier { get; }
        public Vec3 FootprintMeters { get; }
        public SnapKind SnapKind { get; }
        public string[] Sockets { get; }
        public ItemCost[][] CostByTier { get; }
        public float[] BuildMinutesByTier { get; }
        public float[] MaxHpByTier { get; }
        public MaterialClass[] MaterialClassByTier { get; }
        public int MaxWorkers { get; }
        public string StationTypeId { get; }
        public string ContainerTypeId { get; }
        public float NoiseRadiusMeters { get; }
        public OccluderProfile Occluder { get; }

        /// <summary>PLAN §4.4 field name for the per-tier cost rows.</summary>
        public ItemCost[][] Cost => CostByTier;

        public int TierCount => MaxTier - MinTier + 1;

        /// <summary>Build minutes at the piece's lowest available tier (the catalogue value).</summary>
        public float BaseBuildMinutes => BuildMinutesByTier[MinTier];

        public float BaseMaxHp => MaxHpByTier[MinTier];

        public BuildPieceDef(
            string id,
            BuildCategory category,
            int minTier,
            int maxTier,
            Vec3 footprintMeters,
            SnapKind snapKind,
            string[] sockets,
            ItemCost[][] costByTier,
            float[] buildMinutesByTier,
            float[] maxHpByTier,
            MaterialClass[] materialClassByTier,
            int maxWorkers,
            string stationTypeId,
            string containerTypeId,
            float noiseRadiusMeters,
            OccluderProfile occluder)
        {
            if (string.IsNullOrEmpty(id))
            {
                throw new ArgumentException("Piece id is required.", nameof(id));
            }

            if (minTier < 1 || maxTier > 4 || minTier > maxTier)
            {
                throw new ArgumentOutOfRangeException(nameof(minTier), "Tier range must satisfy 1 <= minTier <= maxTier <= 4.");
            }

            if (footprintMeters.X <= 0f || footprintMeters.Z <= 0f || footprintMeters.Y < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(footprintMeters), "Footprint X/Z must be positive and Y non-negative.");
            }

            if (maxWorkers < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxWorkers), "At least one worker is required.");
            }

            if (noiseRadiusMeters < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(noiseRadiusMeters), "Noise radius cannot be negative.");
            }

            Id = id;
            Category = category;
            MinTier = minTier;
            MaxTier = maxTier;
            FootprintMeters = footprintMeters;
            SnapKind = snapKind;
            Sockets = CopySockets(sockets);
            CostByTier = CopyCostRows(costByTier);
            BuildMinutesByTier = CopyTierArray(buildMinutesByTier, nameof(buildMinutesByTier));
            MaxHpByTier = CopyTierArray(maxHpByTier, nameof(maxHpByTier));
            MaterialClassByTier = CopyMaterialRows(materialClassByTier);
            MaxWorkers = maxWorkers;
            StationTypeId = string.IsNullOrEmpty(stationTypeId) ? null : stationTypeId;
            ContainerTypeId = string.IsNullOrEmpty(containerTypeId) ? null : containerTypeId;
            NoiseRadiusMeters = noiseRadiusMeters;
            Occluder = occluder;

            ValidateTiers();
        }

        public bool SupportsTier(int tier) => tier >= MinTier && tier <= MaxTier;

        /// <summary>Guarded tier lookup; false for an unsupported tier and never a partial row.</summary>
        public bool TryGetTier(int tier, out BuildTierInfo info)
        {
            if (!SupportsTier(tier))
            {
                info = default;
                return false;
            }

            info = new BuildTierInfo(
                tier,
                CostByTier[tier],
                BuildMinutesByTier[tier],
                MaxHpByTier[tier],
                MaterialClassByTier[tier]);
            return true;
        }

        public float MaxHpAt(int tier) => RequireTier(tier).MaxHp;

        public float BuildMinutesAt(int tier) => RequireTier(tier).BuildMinutes;

        public ItemCost[] CostAt(int tier) => RequireTier(tier).Cost;

        public MaterialClass MaterialClassAt(int tier) => RequireTier(tier).MaterialClass;

        /// <summary>
        /// Upgrade work is the delta between the two tiers' minutes (PLAN §4.3/§6.1),
        /// e.g. wall T1 30 -> T2 66 is a 36-minute upgrade.
        /// </summary>
        public float UpgradeMinutes(int fromTier, int toTier)
        {
            if (toTier <= fromTier)
            {
                throw new ArgumentOutOfRangeException(nameof(toTier), "Upgrade target tier must be above the current tier.");
            }

            return RequireTier(toTier).BuildMinutes - RequireTier(fromTier).BuildMinutes;
        }

        public override string ToString() => Id;

        private BuildTierInfo RequireTier(int tier)
        {
            if (!TryGetTier(tier, out var info))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(tier),
                    tier,
                    "Piece '" + Id + "' supports tiers " + MinTier + ".." + MaxTier + ".");
            }

            return info;
        }

        private void ValidateTiers()
        {
            for (var tier = 1; tier <= 4; tier++)
            {
                if (SupportsTier(tier))
                {
                    ValidateAvailableTier(tier);
                }
                else
                {
                    ValidateUnavailableTier(tier);
                }
            }
        }

        private void ValidateAvailableTier(int tier)
        {
            var row = CostByTier[tier];
            if (row == null || row.Length == 0)
            {
                throw new ArgumentException("Piece '" + Id + "' has no cost row for tier " + tier + ".");
            }

            for (var i = 0; i < row.Length; i++)
            {
                if (string.IsNullOrEmpty(row[i].ItemId) || row[i].Count <= 0)
                {
                    throw new ArgumentException("Piece '" + Id + "' has an invalid cost line at tier " + tier + ".");
                }
            }

            if (BuildMinutesByTier[tier] <= 0f)
            {
                throw new ArgumentException("Piece '" + Id + "' has no build minutes at tier " + tier + ".");
            }

            if (MaxHpByTier[tier] <= 0f)
            {
                throw new ArgumentException("Piece '" + Id + "' has no max HP at tier " + tier + ".");
            }
        }

        private void ValidateUnavailableTier(int tier)
        {
            if (CostByTier[tier] != null && CostByTier[tier].Length != 0)
            {
                throw new ArgumentException("Piece '" + Id + "' has a cost row for unavailable tier " + tier + ".");
            }

            if (BuildMinutesByTier[tier] != 0f || MaxHpByTier[tier] != 0f)
            {
                throw new ArgumentException("Piece '" + Id + "' has stats for unavailable tier " + tier + ".");
            }
        }

        private static string[] CopySockets(string[] sockets)
        {
            if (sockets == null || sockets.Length == 0)
            {
                return Array.Empty<string>();
            }

            var copy = new string[sockets.Length];
            for (var i = 0; i < sockets.Length; i++)
            {
                if (string.IsNullOrEmpty(sockets[i]))
                {
                    throw new ArgumentException("Socket ids cannot be empty.", nameof(sockets));
                }

                copy[i] = sockets[i];
            }

            return copy;
        }

        private static ItemCost[][] CopyCostRows(ItemCost[][] rows)
        {
            if (rows == null || rows.Length != TierSlots)
            {
                throw new ArgumentException("Cost rows must be an array of length " + TierSlots + ".", nameof(rows));
            }

            var copy = new ItemCost[TierSlots][];
            copy[0] = Array.Empty<ItemCost>();
            for (var tier = 1; tier < TierSlots; tier++)
            {
                var row = rows[tier];
                if (row == null)
                {
                    throw new ArgumentException("Cost row " + tier + " is null.", nameof(rows));
                }

                copy[tier] = (ItemCost[])row.Clone();
            }

            return copy;
        }

        private static float[] CopyTierArray(float[] values, string name)
        {
            if (values == null || values.Length != TierSlots)
            {
                throw new ArgumentException("Tier array must have length " + TierSlots + ".", name);
            }

            var copy = new float[TierSlots];
            Array.Copy(values, copy, TierSlots);
            copy[0] = 0f;
            return copy;
        }

        private static MaterialClass[] CopyMaterialRows(MaterialClass[] values)
        {
            if (values == null || values.Length != TierSlots)
            {
                throw new ArgumentException("Material tier array must have length " + TierSlots + ".", nameof(values));
            }

            var copy = new MaterialClass[TierSlots];
            Array.Copy(values, copy, TierSlots);
            return copy;
        }
    }

    /// <summary>One validated tier row of a <see cref="BuildPieceDef"/>.</summary>
    public readonly struct BuildTierInfo
    {
        public readonly int Tier;
        public readonly ItemCost[] Cost;
        public readonly float BuildMinutes;
        public readonly float MaxHp;
        public readonly MaterialClass MaterialClass;

        public BuildTierInfo(int tier, ItemCost[] cost, float buildMinutes, float maxHp, MaterialClass materialClass)
        {
            Tier = tier;
            Cost = cost;
            BuildMinutes = buildMinutes;
            MaxHp = maxHp;
            MaterialClass = materialClass;
        }
    }
}
