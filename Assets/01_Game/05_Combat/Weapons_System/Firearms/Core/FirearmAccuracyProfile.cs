// Per-weapon accuracy profile: own skill curve, hit-chance cap and pellet pattern.
using System;

namespace Zombera.Combat.Firearms
{
    /// <summary>
    /// How the cone multiplier travels from skill 0 to skill 1. Hit rate falls roughly as 1/m^2
    /// while the target is smaller than the cone, so interpolating an inverse power of the
    /// multiplier keeps hit rate closer to linear in the (already eased) skill value.
    /// </summary>
    public enum SkillResponse
    {
        LinearMultiplier = 0,
        InverseSquareRootMultiplier = 1,
        InverseMultiplier = 2,
        InverseSquareMultiplier = 3
    }

    [Serializable]
    public sealed class FirearmAccuracyProfile
    {
        public float BaseSpreadDegrees = 2.0f;
        public float SkillMultiplierAtSkill0 = 2.0f;
        public float SkillMultiplierAtSkill1 = 0.05f;
        public SkillResponse SkillResponse = SkillResponse.InverseSquareRootMultiplier;
        public float MaxHitChance01 = 0.9f;
        public int PelletCount = 1;
        public float PelletPatternDegrees = 0f;
        public float PelletPatternMultiplierAtSkill1 = 1.0f;

        public int EffectivePelletCount => PelletCount > 0 ? PelletCount : 1;

        /// <summary>
        /// Cone multiplier at an eased skill value (0 = untrained, 1 = mastered). Endpoints are
        /// returned verbatim so skill-1 and skill-100 cones stay identical to the linear model.
        /// </summary>
        public float SkillMultiplier(float easedSkill01)
        {
            var t = Clamp01(easedSkill01);
            if (t <= 0f)
            {
                return SkillMultiplierAtSkill0;
            }

            if (t >= 1f)
            {
                return SkillMultiplierAtSkill1;
            }

            switch (SkillResponse)
            {
                case SkillResponse.LinearMultiplier:
                    return Lerp(SkillMultiplierAtSkill0, SkillMultiplierAtSkill1, t);
                case SkillResponse.InverseSquareRootMultiplier:
                    return InverseInterpolate(SkillMultiplierAtSkill0, SkillMultiplierAtSkill1, t, 0.5f);
                case SkillResponse.InverseMultiplier:
                    return InverseInterpolate(SkillMultiplierAtSkill0, SkillMultiplierAtSkill1, t, 1f);
                default:
                    return InverseInterpolate(SkillMultiplierAtSkill0, SkillMultiplierAtSkill1, t, 2f);
            }
        }

        /// <summary>Pellet-pattern half-angle at this eased skill (1.0 at skill 0 keeps the fixed choke).</summary>
        public float PelletPatternDegreesAt(float easedSkill01)
        {
            if (!(PelletPatternDegrees > 0f))
            {
                return 0f;
            }

            var factor = Lerp(1f, PelletPatternMultiplierAtSkill1, Clamp01(easedSkill01));
            return PelletPatternDegrees * factor;
        }

        private static float InverseInterpolate(float from, float to, float t, float power)
        {
            var fromInverse = InversePower(from, power);
            var toInverse = InversePower(to, power);
            var inverse = Lerp(fromInverse, toInverse, t);
            if (!(inverse > 0f))
            {
                return 0f;
            }

            return (float)Math.Pow(inverse, -1.0 / power);
        }

        private static float InversePower(float value, float power)
        {
            if (!(value > 0f))
            {
                return 0f;
            }

            return (float)Math.Pow(value, -power);
        }

        private static float Lerp(float from, float to, float t)
        {
            return from + (to - from) * t;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }
    }
}
