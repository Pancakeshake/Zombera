using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Pure traffic-budget rules: how many cars the outbreak allows, which lane points are candidates,
    ///     and when an existing car is returned to the pool. No scene access, so every rule is testable.
    /// </summary>
    public static class TrafficSpawnPolicy
    {
        /// <summary>
        ///     Active-car budget for an outbreak progress in [0,1]: day 1 keeps every car, full outbreak
        ///     leaves an abandoned city. Rounded DOWN so the budget never exceeds the serialized maximum.
        /// </summary>
        public static int ResolveTargetCount(int maxActiveCars, float outbreakProgress01)
        {
            return ResolveTargetCount(maxActiveCars, null, outbreakProgress01);
        }

        /// <summary>
        ///     The same floor(max × (1 − progress)) budget, unless the population layer asked for an exact
        ///     count: a non-null <paramref name="desiredCount" /> wins (clamped to the cap) and does not
        ///     thin with the outbreak.
        /// </summary>
        public static int ResolveTargetCount(int maxActiveCars, int? desiredCount, float outbreakProgress01)
        {
            var maximum = Mathf.Max(0, maxActiveCars);
            if (desiredCount.HasValue) return Mathf.Clamp(desiredCount.Value, 0, maximum);
            if (maximum == 0) return 0;

            var progress = float.IsNaN(outbreakProgress01) ? 1f : Mathf.Clamp01(outbreakProgress01);
            return Mathf.Clamp(Mathf.FloorToInt(maximum * (1f - progress)), 0, maximum);
        }

        /// <summary>True when a point's horizontal distance from the focus lies inside the spawn ring.</summary>
        public static bool IsInsideSpawnRing(float distanceFromFocusMeters, float ringInnerMeters,
            float ringOuterMeters)
        {
            var inner = Mathf.Max(0f, ringInnerMeters);
            var outer = Mathf.Max(inner, ringOuterMeters);
            return distanceFromFocusMeters >= inner && distanceFromFocusMeters <= outer;
        }

        /// <summary>Horizontal (XZ) distance between two world points; Y is ignored on purpose.</summary>
        public static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        ///     True when a car at <paramref name="distanceFromFocusMeters" /> must return to the pool. Every
        ///     car beyond the hard radius goes; a car beyond the soft radius goes only while the budget is
        ///     over target, so a car already in view is never popped out to make room.
        /// </summary>
        public static bool ShouldDespawn(float distanceFromFocusMeters, bool aboveTarget, float softRadiusMeters,
            float hardRadiusMeters)
        {
            var soft = Mathf.Max(0f, softRadiusMeters);
            var hard = Mathf.Max(soft, hardRadiusMeters);
            if (distanceFromFocusMeters >= hard) return true;
            return aboveTarget && distanceFromFocusMeters >= soft;
        }

        /// <summary>
        ///     Rejects a spawn candidate whose lane point already holds a car inside
        ///     <paramref name="minimumSeparationMeters" />, so a new car never appears on top of an old one.
        /// </summary>
        public static bool IsClearOfOtherCars(Vector3 candidate, Vector3[] otherPositions, int otherCount,
            float minimumSeparationMeters)
        {
            if (otherPositions == null || otherCount <= 0) return true;

            var separation = Mathf.Max(0f, minimumSeparationMeters);
            var separationSq = separation * separation;
            var count = Mathf.Min(otherCount, otherPositions.Length);
            for (var i = 0; i < count; i++)
            {
                var dx = candidate.x - otherPositions[i].x;
                var dz = candidate.z - otherPositions[i].z;
                if (dx * dx + dz * dz < separationSq) return false;
            }

            return true;
        }
    }
}
