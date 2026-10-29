// Visibility of one target for one observer: cone x distance x light x posture x motion x cover x stealth.
using System;

namespace Zombera.Perception
{
    public static class SightModel
    {
        /// <summary>Focused cone, peripheral cone and close-proximity sense (which sees any angle).</summary>
        public static float ConeFactor(in ObserverSense o, PVec2 target, float transmission, PerceptionTuning t)
        {
            float distance = PVec2.Distance(o.Position, target);
            float cone;
            if (distance <= 0f)
            {
                cone = 1f;
            }
            else
            {
                float yaw = PVec2.SignedAngleDegrees(PVec2.FromYawDegrees(o.FacingYawDegrees), target - o.Position);
                float angle = MathF.Abs(yaw);
                if (angle <= t.FocusedHalfAngle) cone = 1f;
                else if (angle <= t.PeripheralHalfAngle) cone = t.PeripheralFactor;
                else cone = 0f;
            }

            if (transmission > 0f && distance <= t.ProximitySenseRadius)
            {
                cone = MathF.Max(cone, t.ProximitySenseFactor);
            }
            return cone;
        }

        /// <summary>1 inside the proximity radius, then 1 - (d/R)^2, clamped.</summary>
        public static float DistanceFactor(float distance, float sightRange, PerceptionTuning t)
        {
            if (distance <= t.ProximitySenseRadius) return 1f;
            if (sightRange <= 0f) return 0f;

            float ratio = distance / sightRange;
            return PerceptionMath.Clamp01(1f - ratio * ratio);
        }

        public static float PostureFactor(PerceptionPosture p, PerceptionTuning t)
        {
            switch (p)
            {
                case PerceptionPosture.Crouching: return t.PostureFactorCrouching;
                case PerceptionPosture.Crawling: return t.PostureFactorCrawling;
                default: return t.PostureFactorUpright;
            }
        }

        /// <summary>Piecewise-linear speed factor: still -> walk -> run.</summary>
        public static float MotionFactor(float speedMps, PerceptionTuning t)
        {
            float speed = speedMps < 0f ? 0f : speedMps;
            if (speed <= t.MotionStillSpeed) return t.MotionStillFactor;
            if (speed >= t.MotionRunSpeed) return t.MotionRunFactor;

            if (speed <= t.MotionWalkSpeed)
            {
                if (t.MotionWalkSpeed <= t.MotionStillSpeed) return t.MotionWalkFactor;
                float k = (speed - t.MotionStillSpeed) / (t.MotionWalkSpeed - t.MotionStillSpeed);
                return PerceptionMath.Lerp(t.MotionStillFactor, t.MotionWalkFactor, k);
            }

            if (t.MotionRunSpeed <= t.MotionWalkSpeed) return t.MotionRunFactor;
            float runK = (speed - t.MotionWalkSpeed) / (t.MotionRunSpeed - t.MotionWalkSpeed);
            return PerceptionMath.Lerp(t.MotionWalkFactor, t.MotionRunFactor, runK);
        }

        /// <summary>Final 0..1 visibility; 0 when out of range or below the minimum effective threshold.</summary>
        public static float Visibility(in ObserverSense o, in TargetExposure x, float transmission, PerceptionTuning t)
        {
            float distance = PVec2.Distance(o.Position, x.Position);
            if (distance > o.SightRange && distance > t.ProximitySenseRadius) return 0f;

            float cone = ConeFactor(in o, x.Position, transmission, t);
            if (cone <= 0f) return 0f;

            float distanceFactor = DistanceFactor(distance, o.SightRange, t);
            if (distanceFactor <= 0f) return 0f;

            float light = LightFactor(x.Light01, t);
            float posture = PostureFactor(x.Posture, t);
            float motion = MotionFactor(x.SpeedMps, t);
            float stealth = StealthSkillModel.VisibilityMultiplier(x.StealthLevel, t);
            float value = cone * distanceFactor * light * posture * motion
                * PerceptionMath.Clamp01(transmission) * stealth * o.PerceptionMultiplier;

            value = PerceptionMath.Clamp01(value);
            return value < t.MinEffectiveVisibility ? 0f : value;
        }

        private static float LightFactor(float light01, PerceptionTuning t)
        {
            return t.MinLightVisibility + (1f - t.MinLightVisibility) * PerceptionMath.Clamp01(light01);
        }
    }
}
