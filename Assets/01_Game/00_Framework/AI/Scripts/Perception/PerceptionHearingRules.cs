// Combines the straight-line wall test with the NavMesh detour into one sound transmission (diffraction).
namespace Zombera.AI.Perception
{
    /// <summary>
    ///     A wall-sealed straight line must not make a noise inaudible around a corner, so the detour ratio
    ///     <c>straight / pathLength</c> competes with the through-wall value and the best of the two wins.
    /// </summary>
    public static class PerceptionHearingRules
    {
        /// <summary>
        ///     <paramref name="straightTransmission" /> is the through-wall product (1 = no wall). A path that is
        ///     no longer than the straight line adds nothing; an unusable path (0 or negative) keeps the walls.
        /// </summary>
        public static float Combine(float straightTransmission, float straightDistance, float pathLength)
        {
            var straight = Clamp01(straightTransmission);
            if (pathLength <= 0.01f || straightDistance <= 0f) return straight;

            var diffraction = Clamp01(straightDistance / pathLength);
            return diffraction > straight ? diffraction : straight;
        }

        private static float Clamp01(float value)
        {
            if (value <= 0f) return 0f;
            if (value >= 1f) return 1f;
            return value;
        }
    }
}
