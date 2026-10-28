// Scope: pure, allocation-free aim-cone target selection for direct attacks.

#region

using System.Collections.Generic;
using UnityEngine;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>
    ///     Picks the best candidate inside a horizontal aim cone and reach. Scores by angle first, then by
    ///     distance, so "in front of the crosshair" beats "nearby but off to the side".
    /// </summary>
    public static class DirectControlTargeting
    {
        private const float DistanceEpsilon = 0.000001f;
        private const float AngleEpsilon = 0.0001f;

        /// <summary>
        ///     The reach a click may actually use: the configured cone reach capped by the combat range at which
        ///     a hit can land. Picking further than the combat range only produces swings that resolve as misses.
        ///     A non-positive <paramref name="combatRange" /> means "unknown" (no encounter manager), so the
        ///     configured reach stands rather than silently disabling attacks.
        /// </summary>
        public static float EffectiveReach(float configured, float combatRange)
        {
            var configuredReach = Mathf.Max(0f, configured);
            if (combatRange <= 0f) return configuredReach;

            return Mathf.Min(configuredReach, combatRange);
        }

        /// <returns>Index into <paramref name="candidates" />, or -1 when none qualifies.</returns>
        public static int PickTarget(Vector3 origin, Vector3 forward, IReadOnlyList<Vector3> candidates,
            float reach, float coneDegrees)
        {
            if (candidates == null || candidates.Count == 0) return -1;

            var aim = new Vector3(forward.x, 0f, forward.z);
            if (aim.sqrMagnitude < 0.0001f) aim = Vector3.forward;
            else aim.Normalize();

            var maxReach = Mathf.Max(0f, reach);
            var maxReachSqr = maxReach * maxReach;
            var halfCone = Mathf.Clamp(coneDegrees, 0f, 180f) * 0.5f;
            var minDot = Mathf.Cos(halfCone * Mathf.Deg2Rad);

            var bestIndex = -1;
            var bestAngle = float.MaxValue;
            var bestDistance = float.MaxValue;

            for (var i = 0; i < candidates.Count; i++)
            {
                var toCandidate = new Vector3(
                    candidates[i].x - origin.x, 0f, candidates[i].z - origin.z);
                var distanceSqr = toCandidate.sqrMagnitude;
                if (distanceSqr > maxReachSqr + DistanceEpsilon) continue;

                var distance = Mathf.Sqrt(distanceSqr);
                float angle;

                if (distanceSqr < DistanceEpsilon)
                {
                    // A candidate on the origin has no direction; it is dead ahead by definition.
                    angle = 0f;
                    distance = 0f;
                }
                else
                {
                    var dot = Vector3.Dot(toCandidate / distance, aim);
                    if (dot < minDot - AngleEpsilon) continue;

                    angle = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f)) * Mathf.Rad2Deg;
                }

                if (!IsBetterCandidate(angle, distance, bestAngle, bestDistance)) continue;

                bestIndex = i;
                bestAngle = angle;
                bestDistance = distance;
            }

            return bestIndex;
        }

        private static bool IsBetterCandidate(float angle, float distance, float bestAngle, float bestDistance)
        {
            if (angle < bestAngle - AngleEpsilon) return true;
            if (angle > bestAngle + AngleEpsilon) return false;

            return distance < bestDistance - DistanceEpsilon;
        }
    }
}
