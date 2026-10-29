// Stealth skill curves: visibility/noise multipliers and the "unseen near an observer" XP reward.
using System;
using Zombera.Characters;

namespace Zombera.Perception
{
    public static class StealthSkillModel
    {
        /// <summary>Shared front-loaded skill curve in [0, 1] over levels 1..100.</summary>
        public static float SkillT(int level)
        {
            return SkillProgressionCurve.Eased(level);
        }

        public static float VisibilityMultiplier(int level, PerceptionTuning t)
        {
            return PerceptionMath.Lerp(1f, t.StealthVisibilityAt100, SkillT(level));
        }

        public static float NoiseMultiplier(int level, PerceptionTuning t)
        {
            return PerceptionMath.Lerp(1f, t.StealthNoiseAt100, SkillT(level));
        }

        /// <summary>XP for staying unseen near an observer; zero when far away or once noticed.</summary>
        public static float UndetectedXp(float seconds, bool nearObserver, AwarenessState worst, PerceptionTuning t)
        {
            if (!nearObserver || worst != AwarenessState.Unaware) return 0f;
            return MathF.Max(0f, seconds) * t.StealthXpPerSecondUndetected;
        }
    }
}
