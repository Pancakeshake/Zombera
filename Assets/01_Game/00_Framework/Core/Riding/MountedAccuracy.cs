// Mounted accuracy: speed ratio, linear gun/bow falloff and a wrap-safe firing-arc test.
using System;

namespace Zombera.Riding
{
    /// <summary>Pure mounted-accuracy helpers; no allocation and no UnityEngine.</summary>
    public static class MountedAccuracy
    {
        /// <summary>Half the firing arc either side of the mount's nose; outside it a mounted weapon refuses.</summary>
        public const float FiringHalfArcDegrees = 110f;

        /// <summary>Mount speed over gallop top speed, clamped to 0..1; a non-positive top yields 0.</summary>
        public static float SpeedRatio(float mountSpeed, float gallopTopSpeed)
        {
            if (gallopTopSpeed <= 0f || mountSpeed <= 0f)
            {
                return 0f;
            }

            var ratio = mountSpeed / gallopTopSpeed;
            return ratio > 1f ? 1f : ratio;
        }

        /// <summary>1 when stationary, the skill's gallop spread at full speed, linear between.</summary>
        public static float GunSpreadMultiplier(float ratio, in RidingSkillEffects effects)
        {
            return Lerp(1f, effects.GunSpreadMultiplierAtGallop, Clamp01(ratio));
        }

        /// <summary>
        ///     The same gun-spread falloff read from the mount's own speed. The rider's controller velocity is
        ///     zero while its agent is off, so the mount speed is the only honest input.
        /// </summary>
        public static float MountedSpreadMultiplier(
            float mountSpeed,
            float gallopTopSpeed,
            in RidingSkillEffects effects)
        {
            return GunSpreadMultiplier(SpeedRatio(mountSpeed, gallopTopSpeed), in effects);
        }

        /// <summary>1 when stationary, the skill's gallop hit multiplier at full speed, linear between.</summary>
        public static float BowHitMultiplier(float ratio, in RidingSkillEffects effects)
        {
            return Lerp(1f, effects.BowHitMultiplierAtGallop, Clamp01(ratio));
        }

        /// <summary>True when the aim yaw is inside the arc, edges included, with yaw wrap handled.</summary>
        public static bool IsWithinFiringArc(float horseYawDegrees, float aimYawDegrees, float halfArcDegrees)
        {
            if (halfArcDegrees < 0f)
            {
                return false;
            }

            var delta = WrapDegrees(aimYawDegrees - horseYawDegrees);
            return MathF.Abs(delta) <= halfArcDegrees;
        }

        private static float WrapDegrees(float degrees)
        {
            var wrapped = degrees % 360f;
            if (wrapped > 180f)
            {
                return wrapped - 360f;
            }

            return wrapped < -180f ? wrapped + 360f : wrapped;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }

        private static float Lerp(float from, float to, float t)
        {
            return from + ((to - from) * t);
        }
    }
}
