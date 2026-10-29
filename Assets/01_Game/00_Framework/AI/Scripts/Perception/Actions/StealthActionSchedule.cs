// StealthActionSchedule — the pure timing rule of a pending choke window. Kept out of StealthActions so the
// game-clock behaviour is testable without Unity objects: a frozen clock can never make an act due.
namespace Zombera.AI.Perception.Actions
{
    /// <summary>When a pending act's Resolved event becomes due on the perception game clock.</summary>
    public static class StealthActionSchedule
    {
        /// <summary>Resolve time for an act started at <paramref name="startedAt" /> with the given window.</summary>
        public static float ResolveTime(float startedAt, float windowSeconds)
        {
            return startedAt + (windowSeconds > 0f ? windowSeconds : 0f);
        }

        /// <summary>True once the clock reaches the resolve time. A frozen clock is never due.</summary>
        public static bool IsDue(float resolveTime, float gameNow)
        {
            return gameNow >= resolveTime;
        }
    }
}
