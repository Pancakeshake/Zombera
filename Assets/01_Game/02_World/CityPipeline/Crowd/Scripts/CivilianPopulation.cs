using UnityEngine;
using Zombera.Systems;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     Pure population rules for the crowd: how many civilians may be materialized, where they
    ///     may appear and when they give up and leave.
    /// </summary>
    public static class CivilianPopulation
    {
        /// <summary>
        ///     Busy on day 1, thinning continuously through the outbreak ramp and empty at full
        ///     outbreak, when every civilian has turned.
        /// </summary>
        public static int ResolveTargetCount(int maxCivilians, float outbreakProgress)
        {
            return ResolveTargetCount(maxCivilians, null, outbreakProgress);
        }

        /// <summary>
        ///     The same outbreak budget, unless the population layer asked for an exact count: a non-null
        ///     <paramref name="desiredCount" /> wins (clamped to the cap) and does not thin with the outbreak,
        ///     so a runtime population service can hold a fixed crowd near a city centre.
        /// </summary>
        public static int ResolveTargetCount(int maxCivilians, int? desiredCount, float outbreakProgress)
        {
            var maximum = Mathf.Max(0, maxCivilians);
            if (desiredCount.HasValue) return Mathf.Clamp(desiredCount.Value, 0, maximum);

            var aliveFraction = 1f - Mathf.Clamp01(outbreakProgress);
            return Mathf.Clamp(Mathf.RoundToInt(maximum * aliveFraction), 0, maximum);
        }

        /// <summary>
        ///     Outbreak progress as the CROWD reads it. <see cref="OutbreakGate.OutbreakProgress" />
        ///     fails OPEN to 1 (full outbreak) when the scene has no <c>DayNightController</c>, which
        ///     is right for zombies—a missing clock must not delete them—but backwards for civilians:
        ///     progress 1 means "every civilian has turned", so a clockless world would silently have
        ///     no crowd at all. The crowd therefore fails CLOSED to 0 (pre-outbreak, full population)
        ///     until a clock exists. A world that really has fully turned has a clock and still reaches 0.
        /// </summary>
        public static float ResolveCrowdProgress(
            bool hasClock,
            int day,
            float dayFraction01,
            int outbreakStartDay,
            float rampDays)
        {
            if (!hasClock) return 0f;
            return OutbreakGateRules.ResolveOutbreakProgress(day, dayFraction01, outbreakStartDay, rampDays);
        }

        /// <summary>
        ///     Picks one uniformly random precomputed sidewalk spawn point that lies inside the spawn ring
        ///     around <paramref name="focusXZ" />. False means the ring contains no sidewalk point at all.
        /// </summary>
        /// <remarks>
        ///     The candidates are sampled along sidewalk SEGMENTS every 4 m when the graph is built (see
        ///     <see cref="SidewalkSpawnIndex" />) and stored in a coarse grid, so a query looks only at the
        ///     cells over the annulus and allocates nothing. Sampling vertices is what made a standing
        ///     player's ring empty: the nearest vertex was 176 m away even though a sidewalk crossed it.
        ///     Reservoir sampling keeps the choice uniform without a list.
        /// </remarks>
        public static bool TryFindSpawnPoint(
            SidewalkGraph graph,
            Vector2 focusXZ,
            float minMeters,
            float maxMeters,
            System.Random rng,
            out SidewalkSpawnPoint spawnPoint)
        {
            spawnPoint = default;
            if (graph == null || graph.PathCount == 0) return false;
            return graph.SpawnIndex.TryFindCandidate(focusXZ, minMeters, maxMeters, rng, out spawnPoint);
        }

        /// <summary>True when a sidewalk point sits inside the spawn ring around the player.</summary>
        public static bool IsWithinSpawnRing(float distanceMeters, float minMeters, float maxMeters)
        {
            var low = Mathf.Min(minMeters, maxMeters);
            var high = Mathf.Max(minMeters, maxMeters);
            return distanceMeters >= low && distanceMeters <= high;
        }

        /// <summary>
        ///     A civilian beyond the despawn radius always leaves; a civilian over the target count
        ///     leaves sooner so the crowd thins around the player instead of behind them.
        /// </summary>
        public static bool ShouldLeave(
            float distanceToFocusMeters,
            bool aboveTarget,
            float despawnDistanceMeters,
            float aboveTargetLeaveDistanceMeters)
        {
            var limit = aboveTarget
                ? Mathf.Min(despawnDistanceMeters, aboveTargetLeaveDistanceMeters)
                : Mathf.Max(despawnDistanceMeters, aboveTargetLeaveDistanceMeters);

            return distanceToFocusMeters > limit;
        }
    }
}
