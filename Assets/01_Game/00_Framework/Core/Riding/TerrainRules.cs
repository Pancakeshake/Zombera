// Terrain gating: block order, inclusive limits and the linear slope/water speed falloff.
using System;

namespace Zombera.Riding
{
    /// <summary>Pure terrain evaluation; no allocations, no UnityEngine.</summary>
    public static class TerrainRules
    {
        /// <summary>
        ///     Blocks on the first failing feature in NoGround, Building, Obstacle, Tree, Water, Slope order.
        ///     A value exactly on a slow-from or limit is allowed; slope and water multipliers multiply.
        /// </summary>
        public static TerrainVerdict Evaluate(in TerrainSample sample, HorseTuning tuning)
        {
            if (tuning == null)
            {
                return Blocked(BlockReason.NoGround);
            }

            if (!sample.GroundKnown)
            {
                return Blocked(BlockReason.NoGround);
            }

            if (sample.InsideBuilding)
            {
                return Blocked(BlockReason.Building);
            }

            if (sample.ObstacleBlocked)
            {
                return Blocked(BlockReason.Obstacle);
            }

            if (sample.TreeBlocked)
            {
                return Blocked(BlockReason.Tree);
            }

            var water = MathF.Max(0f, sample.WaterDepth);
            if (water > tuning.WaterLimitMeters)
            {
                return Blocked(BlockReason.Water);
            }

            var slope = MathF.Abs(sample.SlopeDegrees);
            if (slope > tuning.SlopeLimitDegrees)
            {
                return Blocked(BlockReason.Slope);
            }

            var waterMultiplier = LinearMultiplier(
                water,
                tuning.WaterSlowFromMeters,
                tuning.WaterLimitMeters,
                tuning.WaterMinimumMultiplier);
            var slopeMultiplier = LinearMultiplier(
                slope,
                tuning.SlopeSlowFromDegrees,
                tuning.SlopeLimitDegrees,
                tuning.SlopeMinimumMultiplier);

            return new TerrainVerdict
            {
                SpeedMultiplier = waterMultiplier * slopeMultiplier,
                Blocked = false,
                Reason = BlockReason.None
            };
        }

        /// <summary>1 up to <paramref name="slowFrom" />, linear down to the minimum at the limit.</summary>
        private static float LinearMultiplier(float value, float slowFrom, float limit, float minimum)
        {
            if (value <= slowFrom || limit <= slowFrom)
            {
                return 1f;
            }

            if (value >= limit)
            {
                return minimum;
            }

            var t = (value - slowFrom) / (limit - slowFrom);
            return 1f + ((minimum - 1f) * t);
        }

        private static TerrainVerdict Blocked(BlockReason reason)
        {
            return new TerrainVerdict { SpeedMultiplier = 0f, Blocked = true, Reason = reason };
        }
    }
}
