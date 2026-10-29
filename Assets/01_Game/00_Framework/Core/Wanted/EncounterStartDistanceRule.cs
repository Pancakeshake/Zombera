// Pure distance rule for joining a pending encounter: the preferred start distance plus the agent's
// arrival slack, never past the encounter manager's EngageRange. No UnityEngine dependency.
using System;

namespace Zombera.Wanted
{
    /// <summary>
    ///     Decides the distance band in which a player-initiated encounter may start. The player's move
    ///     order targets <c>preferred</c> metres from the target, but the agent counts as arrived within its
    ///     own arrival tolerance of that point, so it can stop up to <c>preferred + slack</c> metres away.
    ///     The widened band is clamped to <paramref name="engageRange" />, which is the encounter manager's
    ///     own start limit, so different tuning can never make this check looser than the manager.
    /// </summary>
    public static class EncounterStartDistanceRule
    {
        /// <summary>Largest distance at which the encounter may start.</summary>
        public static float ResolveStartLimit(float preferredDistance, float arrivalSlackMeters, float engageRange)
        {
            if (engageRange <= 0f) return 0f;

            var preferred = Math.Max(0f, preferredDistance);
            var slack = Math.Max(0f, arrivalSlackMeters);
            return Math.Min(preferred + slack, engageRange);
        }

        /// <summary>True when <paramref name="distance" /> is inside the clamped start band.</summary>
        public static bool IsWithinStartDistance(float distance, float preferredDistance,
            float arrivalSlackMeters, float engageRange)
        {
            if (distance < 0f || engageRange <= 0f) return false;

            return distance <= ResolveStartLimit(preferredDistance, arrivalSlackMeters, engageRange);
        }
    }
}
