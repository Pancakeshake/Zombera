using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Weather-driven wave and surface updates, and access to the resolved wave state.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Weather supplies INPUTS - wind speed, wave weight, rain - and the system derives the wave set from them. That
    ///     direction matters: if weather supplied a finished wave set, there would be two derivations of the same thing
    ///     and the shader's waves could drift from the query's waves without anything failing.
    ///     </para>
    ///     <para>
    ///     Applying weather does NOT regenerate geometry. Waves are a property of the wave parameters, which the query
    ///     reads per call and the material is fed per weather change, so a storm changes the whole sea without touching a
    ///     vertex or rebuilding a body.
    ///     </para>
    /// </remarks>
    public sealed partial class WorldWaterSystem
    {
        /// <summary>Rain disturbance applied by the last weather update, 0..1. Read-only.</summary>
        public float RainDisturbance { get; private set; }

        /// <summary>Wind speed applied by the last weather update, in kph. Read-only.</summary>
        public float AppliedWindSpeedKph { get; private set; }

        /// <summary>
        ///     Applies a weather-driven wave state.
        /// </summary>
        /// <remarks>
        ///     Lake waves derive from the same wind speed as the ocean but keep their own weight, which is what leaves an
        ///     inland lake calm in a gale. Rain raises the ocean's surface disturbance through the wave set rather than
        ///     through a separate shader-only term, so a query and the shader stay in agreement in the rain too.
        /// </remarks>
        public void ApplyWeather(float windSpeedKph, float waveWeight, float rainDisturbance01)
        {
            var rain = Mathf.Clamp01(rainDisturbance01);
            AppliedWindSpeedKph = Mathf.Max(0f, windSpeedKph);
            RainDisturbance = rain;

            var strength = Mathf.Max(0f, waveWeight);
            _oceanWaves = WaterWaveSettings.FromWind(AppliedWindSpeedKph, strength, _settings.WindDirectionDegrees);

            // Lakes share the wind but keep the profile's own calm weight, so weather roughens the sea far more than a
            // sheltered lake - which is the whole reason the two sets are separate.
            _lakeWaves = WaterWaveSettings.FromWind(
                AppliedWindSpeedKph,
                Mathf.Max(0f, _settings.LakeWaveWeight),
                _settings.WindDirectionDegrees);

            _materials ??= new WaterMaterialSet();
            _materials.Apply(_settings, _oceanWaves, _lakeWaves);
        }

        /// <summary>
        ///     Current ocean wave set, for diagnostics and tests.
        /// </summary>
        public WaterWaveSettings OceanWaves => _oceanWaves;

        /// <summary>Current lake wave set, for diagnostics and tests.</summary>
        public WaterWaveSettings LakeWaves => _lakeWaves;

        /// <summary>The materials this system drives, or null before the first bind.</summary>
        public WaterMaterialSet Materials => _materials;

        /// <summary>Settings in force, for diagnostics and tests.</summary>
        public WaterSettings Settings => _settings;
    }
}
