// Hour -> ambient light from the shipped sun curve, plus indoor damping and point-light falloff.
using System;

namespace Zombera.Perception
{
    public static class LightModel
    {
        private const float HoursPerDay = 24f;

        /// <summary>Sun strength in [0, 1] at a given hour; the hour wraps modulo 24.</summary>
        public static float SunAtHour(float hour, PerceptionTuning t)
        {
            float[] times = t.SunCurveTimes;
            float[] values = t.SunCurveValues;
            if (times == null || values == null) return 0f;
            int count = Math.Min(times.Length, values.Length);
            if (count == 0) return 0f;
            if (count == 1) return PerceptionMath.Clamp01(values[0]);

            float normalized = NormalizeHour(hour) / HoursPerDay;
            if (normalized <= times[0]) return PerceptionMath.Clamp01(values[0]);

            for (int i = 1; i < count; i++)
            {
                if (normalized > times[i]) continue;
                float span = times[i] - times[i - 1];
                float k = span > 0f ? (normalized - times[i - 1]) / span : 1f;
                return PerceptionMath.Clamp01(PerceptionMath.Lerp(values[i - 1], values[i], k));
            }
            return PerceptionMath.Clamp01(values[count - 1]);
        }

        /// <summary>Ambient light in [0, 1]; outdoors never drops below the moon floor, indoors is damped.</summary>
        public static float AmbientAt(float hour, bool indoors, PerceptionTuning t)
        {
            float outdoors = MathF.Max(SunAtHour(hour, t), t.MoonlightFloor);
            if (!indoors) return PerceptionMath.Clamp01(outdoors);

            float indoor = outdoors * t.IndoorAmbientFactor;
            return PerceptionMath.Clamp01(MathF.Max(indoor, t.MoonlightFloor * 0.5f));
        }

        /// <summary>Strongest light at a position: the ambient value or the best nearby point light.</summary>
        public static float LightAt(PVec2 pos, float ambient, ReadOnlySpan<PointLight> lights)
        {
            float best = PerceptionMath.Clamp01(ambient);
            for (int i = 0; i < lights.Length; i++)
            {
                PointLight light = lights[i];
                if (light.Radius <= 0f) continue;

                float distance = PVec2.Distance(pos, light.Position);
                float falloff = 1f - distance / light.Radius;
                if (falloff <= 0f) continue;

                float contribution = PerceptionMath.Clamp01(light.Intensity01) * falloff;
                if (contribution > best) best = contribution;
            }
            return best;
        }

        private static float NormalizeHour(float hour)
        {
            float normalized = hour % HoursPerDay;
            return normalized < 0f ? normalized + HoursPerDay : normalized;
        }
    }
}
