// Trample policy: canter-plus speed, the padded front half of the footprint, speed-scaled damage and cost.
using System;

namespace Zombera.Riding
{
    /// <summary>
    ///     Pure trample rules for a galloping or cantering horse. A trample is never a crash: it only damages
    ///     the victim, knocks them back and takes a tenth of the horse's speed. No UnityEngine, no allocation.
    /// </summary>
    public static class TrampleRules
    {
        /// <summary>Canter and gallop only; below the tuning speed the scan is skipped entirely.</summary>
        public static bool CanTrample(HorseGait gait, float speed, HorseTuning tuning)
        {
            return tuning != null
                   && gait >= HorseGait.Canter
                   && speed >= tuning.TrampleMinimumSpeed;
        }

        /// <summary>Speed-scaled damage: m/s x <see cref="HorseTuning.TrampleDamagePerMps" />.</summary>
        public static float Damage(float speed, HorseTuning tuning)
        {
            if (tuning == null || speed <= 0f)
            {
                return 0f;
            }

            var perMps = tuning.TrampleDamagePerMps;
            return perMps > 0f ? speed * perMps : 0f;
        }

        /// <summary>
        ///     True only inside the front half of the padded oriented footprint. The rear half is a pass-over,
        ///     not a trample, so a body behind the horse is never hit.
        /// </summary>
        public static bool InFrontHalf(
            float pointX,
            float pointZ,
            float centreX,
            float centreZ,
            float yawDegrees,
            float halfWidth,
            float halfLength,
            float padding)
        {
            var deltaX = pointX - centreX;
            var deltaZ = pointZ - centreZ;
            var radians = yawDegrees * 0.017453292f;
            var sin = MathF.Sin(radians);
            var cos = MathF.Cos(radians);
            var alongForward = (deltaX * sin) + (deltaZ * cos);
            var alongRight = (deltaX * cos) - (deltaZ * sin);
            var pad = MathF.Max(0f, padding);
            var limitRight = MathF.Max(0f, halfWidth) + pad;
            var limitForward = MathF.Max(0f, halfLength) + pad;

            return alongForward >= 0f
                   && alongForward <= limitForward
                   && MathF.Abs(alongRight) <= limitRight;
        }

        /// <summary>Every hit costs the horse <see cref="HorseTuning.TrampleSpeedLossFraction" /> of its speed.</summary>
        public static float SpeedAfterHit(float speed, HorseTuning tuning)
        {
            if (tuning == null || speed <= 0f)
            {
                return 0f;
            }

            var loss = tuning.TrampleSpeedLossFraction;
            if (loss < 0f)
            {
                loss = 0f;
            }
            else if (loss > 1f)
            {
                loss = 1f;
            }

            return speed * (1f - loss);
        }

        /// <summary>Wanted knockback speed along the horse's velocity: impact speed x the tuning factor.</summary>
        public static float KnockbackSpeed(float speed, HorseTuning tuning)
        {
            if (tuning == null || speed <= 0f)
            {
                return 0f;
            }

            var factor = tuning.TrampleKnockbackPerMps;
            return speed * (factor > 0f ? factor : 0f);
        }

        /// <summary>All four filters the trample scan applies to one nearby unit.</summary>
        public static bool IsValidHit(bool alive, bool isRider, bool isFriendly, bool cooling)
        {
            return alive && !isRider && !isFriendly && !cooling;
        }
    }
}
