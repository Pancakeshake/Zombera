// Perception skill -> detection multiplier, shared by sight and hearing of NPC humans.
using Zombera.Characters;

namespace Zombera.Perception
{
    public static class PerceptionSkillModel
    {
        /// <summary>Level 1 = 1x baseline, level 100 = <see cref="PerceptionTuning.PerceptionMultiplierAt100"/>.</summary>
        public static float DetectionMultiplier(int perceptionLevel, PerceptionTuning t)
        {
            return PerceptionMath.Lerp(1f, t.PerceptionMultiplierAt100,
                SkillProgressionCurve.Eased(perceptionLevel));
        }
    }
}
