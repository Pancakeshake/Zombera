// Driving noise radius: engine loudness from speed, scaled by Driving skill.
using System;

namespace Zombera.Driving
{
    public static class DrivingNoise
    {
        /// <summary>
        /// Engine noise radius for a given speed. The host publishes this at most once per second per
        /// vehicle, honouring the shared NoiseEvent <= 1/s per source rule.
        /// </summary>
        public static float EngineRadius(float speed, VehicleTuning v, in DrivingSkillEffects fx, DrivingTuning t)
        {
            var reference = v.MaxForwardSpeed > 0.0001f ? v.MaxForwardSpeed : 0.0001f;
            var fraction = Clamp01(MathF.Abs(speed) / reference);
            var radius = t.EngineNoiseIdleRadius
                + ((t.EngineNoiseMaxRadius - t.EngineNoiseIdleRadius) * fraction);
            return radius * fx.NoiseMultiplier;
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
