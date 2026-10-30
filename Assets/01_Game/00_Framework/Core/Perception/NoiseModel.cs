// Noise loudness as an audible radius: posture/speed footsteps, per-kind defaults and linear falloff.
using System;

namespace Zombera.Perception
{
    public static class NoiseModel
    {
        /// <summary>
        /// Footstep radius for a stance and speed, scaled by stealth noise. Zero when effectively still;
        /// between still and walk it blends the stance radius into the walk radius, then into run.
        /// </summary>
        public static float FootstepRadius(PerceptionPosture p, float speedMps, int stealthLevel, PerceptionTuning t)
        {
            if (speedMps < t.MotionStillSpeed) return 0f;

            float stanceRadius = StanceRadius(p, t);
            float radius;
            if (speedMps <= t.MotionWalkSpeed)
            {
                if (t.MotionWalkSpeed <= t.MotionStillSpeed)
                {
                    radius = t.FootstepRadiusWalk;
                }
                else
                {
                    float k = (speedMps - t.MotionStillSpeed) / (t.MotionWalkSpeed - t.MotionStillSpeed);
                    radius = PerceptionMath.Lerp(stanceRadius, t.FootstepRadiusWalk, k);
                }
            }
            else if (speedMps < t.MotionRunSpeed)
            {
                if (t.MotionRunSpeed <= t.MotionWalkSpeed)
                {
                    radius = t.FootstepRadiusRun;
                }
                else
                {
                    float k = (speedMps - t.MotionWalkSpeed) / (t.MotionRunSpeed - t.MotionWalkSpeed);
                    radius = PerceptionMath.Lerp(t.FootstepRadiusWalk, t.FootstepRadiusRun, k);
                }
            }
            else
            {
                radius = t.FootstepRadiusRun;
            }

            return radius * StealthSkillModel.NoiseMultiplier(stealthLevel, t);
        }

        public static float DefaultRadius(NoiseKind kind, PerceptionTuning t)
        {
            switch (kind)
            {
                case NoiseKind.Footstep: return t.FootstepRadiusWalk;
                case NoiseKind.Gunshot: return t.NoiseRadiusGunshot;
                case NoiseKind.Melee: return t.NoiseRadiusMelee;
                case NoiseKind.Door: return t.NoiseRadiusDoor;
                case NoiseKind.GlassBreak: return t.NoiseRadiusGlassBreak;
                case NoiseKind.Horn: return t.NoiseRadiusHorn;
                case NoiseKind.Engine: return t.NoiseRadiusEngine;
                case NoiseKind.Voice: return t.NoiseRadiusVoice;
                case NoiseKind.Explosion: return t.NoiseRadiusExplosion;
                default: return t.NoiseRadiusGeneric;
            }
        }

        /// <summary>Heard loudness in [0, 1]: 1 - distance / (radius x transmission x hearing).</summary>
        public static float Received01(float sourceRadius, float distance, float soundTransmission, float hearingMultiplier)
        {
            float effective = sourceRadius * PerceptionMath.Clamp01(soundTransmission) * MathF.Max(0f, hearingMultiplier);
            if (effective <= 0f) return 0f;

            float distanceToSource = distance < 0f ? 0f : distance;
            return PerceptionMath.Clamp01(1f - distanceToSource / effective);
        }

        private static float StanceRadius(PerceptionPosture p, PerceptionTuning t)
        {
            switch (p)
            {
                case PerceptionPosture.Crawling: return t.FootstepRadiusCrawl;
                case PerceptionPosture.Crouching: return t.FootstepRadiusCrouch;
                default: return t.FootstepRadiusWalk;
            }
        }
    }
}
