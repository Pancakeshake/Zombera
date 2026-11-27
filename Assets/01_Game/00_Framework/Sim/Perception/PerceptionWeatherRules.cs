// Pure weather -> perception rules (no UnityEngine, so the EditMode host tests can exercise them offline):
// fog clamps how far an observer can see and how well, and rain masks footsteps only.
namespace Zombera.AI.Perception
{
    /// <summary>
    ///     The weather remap the host applies on top of the perception core: sight range is capped by the
    ///     published visibility, visibility gets an extra fog factor, and rain shrinks the footstep radius.
    ///     Every method is a no-op when weather has not been published.
    /// </summary>
    public static class PerceptionWeatherRules
    {
        /// <summary>Visibility that maps to a fog factor of 1, in metres.</summary>
        public const float ReferenceVisibilityMeters = 150f;

        /// <summary>Fog never takes visibility below this factor (0.4 at the 60 m Foggy profile).</summary>
        public const float MinFogFactor = 0.4f;

        /// <summary>Footstep-radius multiplier in the heaviest rain.</summary>
        public const float MinRainFootstepScale = 0.7f;

        /// <summary>Extra visibility multiplier from fog: <c>clamp(visibility / 150, 0.4, 1)</c>.</summary>
        public static float FogFactor(float visibilityMeters, bool hasWeather)
        {
            if (!hasWeather || !(visibilityMeters > 0f)) return 1f;
            return Clamp(visibilityMeters / ReferenceVisibilityMeters, MinFogFactor, 1f);
        }

        /// <summary>Sight range in metres, capped by fog visibility. Without weather the range is unchanged.</summary>
        public static float ClampSightRange(float sightRange, float visibilityMeters, bool hasWeather)
        {
            if (!hasWeather || !(visibilityMeters > 0f)) return sightRange;
            if (!(sightRange > 0f)) return 0f;
            return sightRange < visibilityMeters ? sightRange : visibilityMeters;
        }

        /// <summary>Rain masks footsteps: radius multiplier <c>lerp(1, 0.7, rain01)</c>.</summary>
        public static float RainFootstepScale(float rain01)
        {
            return 1f + (MinRainFootstepScale - 1f) * Clamp01(rain01);
        }

        private static float Clamp01(float value)
        {
            if (!(value > 0f)) return 0f;
            return value > 1f ? 1f : value;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            return value > max ? max : value;
        }
    }
}
