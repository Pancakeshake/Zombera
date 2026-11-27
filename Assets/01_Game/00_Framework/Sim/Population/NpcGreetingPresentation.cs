using System;
using Zombera.Core;

namespace Zombera.World.Population
{
    /// <summary>
    ///     The small, engine-free policy shared by the greeting tick, the bark presenter and their tests:
    ///     game/conversation priority, finite same-floor comparison, and current-body eligibility.
    /// </summary>
    public static class NpcGreetingPresentation
    {
        /// <summary>Gameplay state and an open player conversation outrank only the bark, never the typed event.</summary>
        public static bool AllowsPresentation(GameState state, bool playerConversationOpen)
        {
            return !playerConversationOpen &&
                   (state == GameState.Playing || state == GameState.Paused);
        }

        public static bool SameFloor(float positionAY, float positionBY, float tolerance)
        {
            return IsFinite(positionAY) && IsFinite(positionBY) && IsFinite(tolerance) &&
                   tolerance >= 0f && Math.Abs(positionAY - positionBY) <= tolerance;
        }

        /// <summary>A body without a live transform, an interaction hold, or a fleeing body cannot bark.</summary>
        public static bool IsBodyEligible(bool hasTransform, bool isHeld, bool isFleeing)
        {
            return hasTransform && !isHeld && !isFleeing;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
