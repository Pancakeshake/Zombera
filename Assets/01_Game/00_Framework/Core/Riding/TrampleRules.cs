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

        /// <summary>
        /// True when the padded front half, slid at a fixed yaw from (fromX, fromZ) to (toX, toZ), covers the
        /// point at any moment of the move. A capped frame runs 8 fixed steps, which carries a gallop further
        /// than the front half, so the post-step pose alone lets a body pass under the horse untouched.
        /// A zero move is the same as <see cref="InFrontHalf"/>.
        /// </summary>
        public static bool InFrontHalfSwept(
            float pointX,
            float pointZ,
            float fromX,
            float fromZ,
            float toX,
            float toZ,
            float yawDegrees,
            float halfWidth,
            float halfLength,
            float padding)
        {
            var radians = yawDegrees * 0.017453292f;
            var sin = MathF.Sin(radians);
            var cos = MathF.Cos(radians);
            var deltaX = pointX - fromX;
            var deltaZ = pointZ - fromZ;
            var moveX = toX - fromX;
            var moveZ = toZ - fromZ;
            var pad = MathF.Max(0f, padding);
            var limitRight = MathF.Max(0f, halfWidth) + pad;
            var limitForward = MathF.Max(0f, halfLength) + pad;
            var enter = 0f;
            var exit = 1f;
            var right = ClipBand((deltaX * cos) - (deltaZ * sin), (moveX * cos) - (moveZ * sin), -limitRight, limitRight, ref enter, ref exit);
            return right && ClipBand((deltaX * sin) + (deltaZ * cos), (moveX * sin) + (moveZ * cos), 0f, limitForward, ref enter, ref exit);
        }

        // Narrows [enter, exit] to the move fractions t where low <= offset - t * move <= high.
        private static bool ClipBand(float offset, float move, float low, float high, ref float enter, ref float exit)
        {
            if (MathF.Abs(move) < 1e-6f)
            {
                return offset >= low && offset <= high;
            }

            var first = (offset - high) / move;
            var second = (offset - low) / move;
            enter = MathF.Max(enter, MathF.Min(first, second));
            exit = MathF.Min(exit, MathF.Max(first, second));
            return enter <= exit;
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
