// Row-construction helpers shared by the catalogue data partials.
using System;

namespace Zombera.Building
{
    public sealed partial class BuildCatalog
    {
        private static readonly string[] NoSockets = Array.Empty<string>();
        private static readonly string[] SideSockets = { BuildSocketIds.Left, BuildSocketIds.Right };
        private static readonly string[] BaseTopSockets = { BuildSocketIds.Base, BuildSocketIds.Top };

        /// <summary>
        /// Builds one row. <paramref name="tiers"/> are supplied in ascending tier order starting at
        /// <paramref name="minTier"/>; per-tier minutes scale with that piece's max-HP curve.
        /// </summary>
        private static BuildPieceDef Def(
            string id,
            BuildCategory category,
            int minTier,
            int maxTier,
            float footprintX,
            float footprintY,
            float footprintZ,
            SnapKind snapKind,
            string[] sockets,
            int maxWorkers,
            float noiseRadiusMeters,
            string stationTypeId,
            string containerTypeId,
            OccluderProfile occluder,
            float baseBuildMinutes,
            params TierSpec[] tiers)
        {
            var expected = maxTier - minTier + 1;
            if (tiers == null || tiers.Length != expected || expected < 1)
            {
                throw new ArgumentException("Piece '" + id + "' tier count does not match its tier range.", nameof(tiers));
            }

            var costs = new ItemCost[BuildPieceDef.TierSlots][];
            var minutes = new float[BuildPieceDef.TierSlots];
            var maxHp = new float[BuildPieceDef.TierSlots];
            var materials = new MaterialClass[BuildPieceDef.TierSlots];
            for (var tier = 1; tier < BuildPieceDef.TierSlots; tier++)
            {
                costs[tier] = Array.Empty<ItemCost>();
            }

            var baseHp = tiers[0].MaxHp;
            for (var i = 0; i < tiers.Length; i++)
            {
                var tier = minTier + i;
                costs[tier] = tiers[i].Cost;
                maxHp[tier] = tiers[i].MaxHp;
                materials[tier] = BuildTierTable.MaterialClassForTier(tier);
                minutes[tier] = BuildTierTable.BuildMinutesForTier(baseBuildMinutes, baseHp, tiers[i].MaxHp);
            }

            return new BuildPieceDef(
                id,
                category,
                minTier,
                maxTier,
                new Vec3(footprintX, footprintY, footprintZ),
                snapKind,
                sockets,
                costs,
                minutes,
                maxHp,
                materials,
                maxWorkers,
                stationTypeId,
                containerTypeId,
                noiseRadiusMeters,
                occluder);
        }

        private static TierSpec Tier(float maxHp, params ItemCost[] cost) => new TierSpec(maxHp, cost);

        private static ItemCost C(string itemId, int count) => new ItemCost(itemId, count);

        private readonly struct TierSpec
        {
            public readonly float MaxHp;
            public readonly ItemCost[] Cost;

            public TierSpec(float maxHp, ItemCost[] cost)
            {
                if (cost == null || cost.Length == 0)
                {
                    throw new ArgumentException("A tier needs at least one cost line.", nameof(cost));
                }

                MaxHp = maxHp;
                Cost = cost;
            }
        }
    }
}
