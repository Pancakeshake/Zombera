// Serializable tuning for the cone formula; will be embedded in weapon ScriptableObjects.
using System;

namespace Zombera.Combat.Firearms
{
    [Serializable]
    public sealed class FirearmAccuracyTuning
    {
        public float SkillMultiplierAtSkill0 = 2.0f;
        public float SkillMultiplierAtSkill1 = 0.45f;
        public float MoveMultiplierStill = 1.0f;
        public float MoveMultiplierWalk = 1.8f;
        public float MoveMultiplierSprint = 2.6f;
        public float StanceMultiplierUpright = 1.0f;
        public float StanceMultiplierCrouching = 0.75f;
        public float StanceMultiplierCrawling = 0.6f;
        public float FatigueMultiplierAtZeroStamina = 1.35f;
        public float AimingMultiplier = 0.7f;
        public float MaxPerceptionReduction = 0.10f;
        public float MinConeHalfAngleDegrees = 0.05f;
        public float MaxConeHalfAngleDegrees = 20.0f;

        public float SkillMultiplier(float skill01)
        {
            return Lerp(SkillMultiplierAtSkill0, SkillMultiplierAtSkill1, Clamp01(skill01));
        }

        public float MoveMultiplier(float moveSpeedRatio, bool isSprinting)
        {
            var ratio = Clamp01(moveSpeedRatio);
            var moving = Lerp(MoveMultiplierStill, MoveMultiplierWalk, ratio);
            return isSprinting ? MoveMultiplierSprint : moving;
        }

        public float StanceMultiplier(FirearmStance stance)
        {
            switch (stance)
            {
                case FirearmStance.Crouching:
                    return StanceMultiplierCrouching;
                case FirearmStance.Crawling:
                    return StanceMultiplierCrawling;
                default:
                    return StanceMultiplierUpright;
            }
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
