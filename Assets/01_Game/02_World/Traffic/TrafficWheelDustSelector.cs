using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Pure "which cars get wheel dust" rules: the nearest N moving cars to a reference point, the
    ///     per-car emission rate and the one-shot release decision. No UnityEngine.Object is touched, so the
    ///     EditMode tests and the offline harness exercise the exact code the runtime runs.
    /// </summary>
    public static class TrafficWheelDustSelector
    {
        /// <summary>
        ///     Writes the indices of the nearest <paramref name="maxCars" /> cars whose speed is strictly
        ///     above <paramref name="minimumSpeedMetersPerSecond" /> into <paramref name="destination" />,
        ///     nearest first, and returns how many were written. Allocation-free: the caller reuses every
        ///     array. Ties keep the lower car index, so the same frame always picks the same set.
        /// </summary>
        public static int SelectNearest(
            Vector3[] positions,
            float[] speeds,
            int carCount,
            Vector3 reference,
            int maxCars,
            float minimumSpeedMetersPerSecond,
            int[] destination)
        {
            if (positions == null || speeds == null || destination == null) return 0;

            var limit = Mathf.Min(carCount, Mathf.Min(positions.Length, speeds.Length));
            limit = Mathf.Min(limit, destination.Length);
            if (maxCars <= 0 || limit <= 0) return 0;

            var wanted = Mathf.Min(maxCars, limit);
            var selected = 0;
            for (var i = 0; i < limit; i++)
            {
                if (!(speeds[i] > minimumSpeedMetersPerSecond)) continue;
                var distance = SquaredDistance(positions[i], reference, false);
                selected = InsertCandidate(positions, reference, i, distance, selected, wanted, destination, false);
            }

            return selected;
        }

        /// <summary>
        ///     Same rules as <see cref="SelectNearest" />, but a candidate must also lie within
        ///     <paramref name="maxDistanceMeters" /> of <paramref name="reference" /> in 3D, and that 3D
        ///     distance is the nearest-first order. A limit of zero or less keeps every car. Allocation-free.
        /// </summary>
        public static int SelectNearestWithinDistance(
            Vector3[] positions,
            float[] speeds,
            int carCount,
            Vector3 reference,
            int maxCars,
            float minimumSpeedMetersPerSecond,
            float maxDistanceMeters,
            int[] destination)
        {
            if (positions == null || speeds == null || destination == null) return 0;

            var limit = Mathf.Min(carCount, Mathf.Min(positions.Length, speeds.Length));
            limit = Mathf.Min(limit, destination.Length);
            if (maxCars <= 0 || limit <= 0) return 0;

            var wanted = Mathf.Min(maxCars, limit);
            var squaredLimit = maxDistanceMeters > 0f
                ? maxDistanceMeters * maxDistanceMeters
                : float.PositiveInfinity;
            var selected = 0;
            for (var i = 0; i < limit; i++)
            {
                if (!(speeds[i] > minimumSpeedMetersPerSecond)) continue;

                var distance = SquaredDistance(positions[i], reference, true);
                if (distance > squaredLimit) continue;

                selected = InsertCandidate(positions, reference, i, distance, selected, wanted, destination, true);
            }

            return selected;
        }

        /// <summary>Inserts one moving car into the distance-ordered destination, keeping at most wanted.</summary>
        private static int InsertCandidate(Vector3[] positions, Vector3 reference, int carIndex, float distance,
            int selected, int wanted, int[] destination, bool use3D)
        {
            if (selected >= wanted &&
                distance >= SquaredDistance(positions[destination[wanted - 1]], reference, use3D))
                return selected;

            var slot = selected < wanted ? selected : wanted - 1;
            while (slot > 0 &&
                   distance < SquaredDistance(positions[destination[slot - 1]], reference, use3D))
                slot--;

            if (selected < wanted) selected++;
            for (var move = selected - 1; move > slot; move--)
                destination[move] = destination[move - 1];
            destination[slot] = carIndex;
            return selected;
        }

        /// <summary>Rate 0 at standstill, 1 at (or above) the authored full-rate speed.</summary>
        public static float RateForSpeed(float speedMetersPerSecond, float fullRateSpeedMetersPerSecond)
        {
            if (fullRateSpeedMetersPerSecond <= 0f) return speedMetersPerSecond > 0f ? 1f : 0f;
            return Mathf.Clamp01(speedMetersPerSecond / fullRateSpeedMetersPerSecond);
        }

        /// <summary>
        ///     True only while a car still holds a handle but was not selected this frame. The caller clears
        ///     the handle latch as it releases, so a car that stays out of the set is released exactly once.
        /// </summary>
        public static bool ShouldRelease(bool hasHandle, bool selectedThisFrame)
        {
            return hasHandle && !selectedThisFrame;
        }

        /// <summary>
        ///     The per-car acquire decision: an un-latched car may try when its retry time has passed, and a
        ///     latched car never tries again. <paramref name="now" /> and <paramref name="retryAt" /> are the
        ///     caller's <c>Time.time</c> and the stamp a refused acquire wrote, so the rule stays pure.
        /// </summary>
        public static bool ShouldAttemptAcquire(bool latched, float now, float retryAt)
        {
            return !latched && now >= retryAt;
        }

        private static float SquaredDistance(Vector3 from, Vector3 to, bool use3D)
        {
            var dx = from.x - to.x;
            var dz = from.z - to.z;
            var squared = dx * dx + dz * dz;
            if (!use3D) return squared;

            var dy = from.y - to.y;
            return squared + dy * dy;
        }
    }
}
