// Lance geometry and damage: speed-scaled thrust, tip offset from the rider and a segment sweep test.
using System;

namespace Zombera.Riding
{
    /// <summary>Pure lance helpers; no allocation and no UnityEngine.</summary>
    public static class LanceModel
    {
        /// <summary>True at or above <see cref="HorseTuning.LanceMinimumSpeed" />.</summary>
        public static bool CanStrike(float speed, HorseTuning tuning)
        {
            return tuning != null && speed >= tuning.LanceMinimumSpeed;
        }

        /// <summary>base x (speed / reference)^exponent x strength x skill multiplier.</summary>
        public static float Damage(
            float baseDamage,
            float speed,
            HorseTuning tuning,
            float strengthMultiplier,
            in RidingSkillEffects effects)
        {
            if (tuning == null || baseDamage <= 0f || speed <= 0f || strengthMultiplier <= 0f)
            {
                return 0f;
            }

            var reference = tuning.LanceReferenceSpeed > 0f ? tuning.LanceReferenceSpeed : 1f;
            var exponent = tuning.LanceExponent > 0f ? tuning.LanceExponent : 1f;
            var speedRatio = speed / reference;
            return baseDamage
                * MathF.Pow(speedRatio, exponent)
                * strengthMultiplier
                * effects.LanceDamageMultiplier;
        }

        /// <summary>Speed retained after a connecting hit: the tuning's 15% loss by default.</summary>
        public static float SpeedAfterHit(float speed, HorseTuning tuning)
        {
            if (tuning == null || speed <= 0f)
            {
                return 0f;
            }

            var loss = tuning.LanceHitSpeedLossFraction;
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

        /// <summary>Tip position: horse pose plus right/forward offsets in the yaw frame (0 = +Z, 90 = +X).</summary>
        public static void TipXZ(
            float x,
            float z,
            float yawDegrees,
            float right,
            float forward,
            out float tipX,
            out float tipZ)
        {
            const float degreesToRadians = 0.017453292f;
            var radians = yawDegrees * degreesToRadians;
            var forwardX = MathF.Sin(radians);
            var forwardZ = MathF.Cos(radians);
            var rightX = MathF.Cos(radians);
            var rightZ = -MathF.Sin(radians);

            tipX = x + (rightX * right) + (forwardX * forward);
            tipZ = z + (rightZ * right) + (forwardZ * forward);
        }

        /// <summary>Segment-to-circle test; a zero-length segment is just a point, and tangency counts.</summary>
        public static bool SweepHits(
            float prevX,
            float prevZ,
            float curX,
            float curZ,
            float targetX,
            float targetZ,
            float radius)
        {
            if (radius < 0f)
            {
                return false;
            }

            var dx = curX - prevX;
            var dz = curZ - prevZ;
            var lengthSquared = (dx * dx) + (dz * dz);
            var t = 0f;
            if (lengthSquared > 0f)
            {
                t = (((targetX - prevX) * dx) + ((targetZ - prevZ) * dz)) / lengthSquared;
                t = Clamp01(t);
            }

            var closestX = prevX + (dx * t);
            var closestZ = prevZ + (dz * t);
            var offsetX = targetX - closestX;
            var offsetZ = targetZ - closestZ;
            var distanceSquared = (offsetX * offsetX) + (offsetZ * offsetZ);
            return distanceSquared <= (radius * radius) + 1e-9f;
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
