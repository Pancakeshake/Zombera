using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Enviro
{
    /// <summary>
    /// Runtime-only <c>EnviroWeatherType</c> helpers, kept separate from the backend so the
    /// "clone, never touch the source asset" contract can be tested without the Enviro assembly.
    /// </summary>
    public static class EnviroFogClone
    {
        /// <summary>Instantiates a DontSave copy that keeps the source name (ChangeWeather by name).</summary>
        public static UnityEngine.Object Instantiate(UnityEngine.Object source)
        {
            if (source == null)
                return null;

            var clone = UnityEngine.Object.Instantiate(source);
            clone.hideFlags = HideFlags.DontSave;
            clone.name = source.name;
            return clone;
        }

        /// <summary>Writes the tuned fog target into a clone through reflection.</summary>
        public static void ApplyFogOverride(
            object targetWeatherType,
            WeatherFogTuning tuning,
            float density1,
            float density2)
        {
            if (targetWeatherType == null || tuning == null)
                return;

            var fogOverride = GetMember(targetWeatherType, "fogOverride");
            if (fogOverride == null)
                return;

            SetFloat(fogOverride, "fogDensity", density1);
            SetFloat(fogOverride, "fogDensity2", density2);
            SetFloat(fogOverride, "fogHeight", tuning.FogHeight);
            SetFloat(fogOverride, "fogHeight2", tuning.FogHeight2);
            SetFloat(fogOverride, "fogHeightFalloff", tuning.FogHeightFalloff);
            SetFloat(fogOverride, "fogHeightFalloff2", tuning.FogHeightFalloff2);
            SetFloat(fogOverride, "fogColorBlend", tuning.ColorBlend);
        }

        private static object GetMember(object target, string name) =>
            EnviroMemberCache.Get(target, name);

        private static void SetFloat(object target, string name, float value)
        {
            var setter = EnviroMemberCache.FloatSetter(target?.GetType(), name);
            if (setter != null)
            {
                setter(target, value);
                return;
            }

            EnviroMemberCache.Set(target, name, value);
        }
    }
}
