// Pure truth table for the encounter-through-wall guard: a zombie may only start an encounter with a unit it can
// actually perceive (Alerted) or is already chasing. Kept Unity-free so the table is unit-tested.
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    /// <summary>Encounter-start gate derived from the perception host's state.</summary>
    public static class PerceptionEncounterGuard
    {
        /// <summary>True when the encounter may be requested for this target.</summary>
        public static bool Allows(AwarenessState state, bool chasingSameTarget)
        {
            return state == AwarenessState.Alerted || chasingSameTarget;
        }
    }
}
