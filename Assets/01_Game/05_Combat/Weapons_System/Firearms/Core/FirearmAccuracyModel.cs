// The cone half-angle formula: base spread scaled by skill, movement, stance, fatigue, aim and perception.
using System;

namespace Zombera.Combat.Firearms
{
    public static class FirearmAccuracyModel
    {
        public static float ComputeConeHalfAngleDegrees(
            in FirearmAccuracyInputs inputs,
            FirearmAccuracyTuning tuning)
        {
            if (tuning == null)
            {
                throw new ArgumentNullException(nameof(tuning));
            }

            return Compute(inputs, tuning, inputs.BaseSpreadDegrees, tuning.SkillMultiplier(inputs.Skill01));
        }

        /// <summary>Per-weapon skill curve and base spread; movement/stance/fatigue/aim stay global.</summary>
        public static float ComputeConeHalfAngleDegrees(
            in FirearmAccuracyInputs inputs,
            FirearmAccuracyProfile profile,
            FirearmAccuracyTuning tuning)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            if (tuning == null)
            {
                throw new ArgumentNullException(nameof(tuning));
            }

            var baseSpread = profile.BaseSpreadDegrees > 0f ? profile.BaseSpreadDegrees : inputs.BaseSpreadDegrees;
            return Compute(inputs, tuning, baseSpread, profile.SkillMultiplier(inputs.Skill01));
        }

        private static float Compute(
            in FirearmAccuracyInputs inputs,
            FirearmAccuracyTuning tuning,
            float baseSpreadDegrees,
            float skillMultiplier)
        {
            var move = tuning.MoveMultiplier(inputs.MoveSpeedRatio, inputs.IsSprinting);
            var stance = tuning.StanceMultiplier(inputs.Stance);
            var fatigue = Lerp(tuning.FatigueMultiplierAtZeroStamina, 1f, Clamp01(inputs.StaminaRatio));
            var aim = inputs.IsAiming ? tuning.AimingMultiplier : 1f;
            var perceptionReduction = Clamp01(inputs.Perception01) * tuning.MaxPerceptionReduction;
            var baseSpread = baseSpreadDegrees > 0f ? baseSpreadDegrees : 0f;
            var bloom = inputs.BloomDegrees > 0f ? inputs.BloomDegrees : 0f;

            var cone = baseSpread * skillMultiplier * move * stance * fatigue * aim * (1f - perceptionReduction) + bloom;
            var min = tuning.MinConeHalfAngleDegrees;
            var max = tuning.MaxConeHalfAngleDegrees;
            if (max < min)
            {
                max = min;
            }

            if (cone < min)
            {
                return min;
            }

            return cone > max ? max : cone;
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
