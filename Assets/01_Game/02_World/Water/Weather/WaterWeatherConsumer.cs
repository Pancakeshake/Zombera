using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Drives water appearance from the world's weather: wind, wave strength, and rain disturbance.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Replaces the previous weather adapter, which pushed wind into a third-party ocean renderer's serialized fields.
    ///     This one derives the whole wave set from the snapshot and hands it to the owned system, so weather changes how
    ///     the water looks AND how a query answers - a boat in a storm bobs on the same waves the shader draws, because
    ///     both read one parameter set.
    ///     </para>
    ///     <para>
    ///     Rain is applied as a SURFACE DISTURBANCE rather than as more wind. Real rainfall does not raise the swell, it
    ///     roughens the surface at a much smaller scale, and modelling it as extra wind would make a downpour produce
    ///     implausibly large ocean waves.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/Ocean/Water Weather Consumer")]
    [DisallowMultipleComponent]
    public sealed class WaterWeatherConsumer : MonoBehaviour, IWorldWeatherConsumer
    {
        [SerializeField]
        [Tooltip("Wind speed in kph at full storm strength (WindStrength01 = 1).")]
        private float _stormWindSpeedKph = 55f;

        [SerializeField]
        [Tooltip("Wind speed in kph at zero wind strength. Not zero, so calm water still carries a slight ripple.")]
        private float _calmWindSpeedKph = 6f;

        [SerializeField]
        [Tooltip("Wave strength multiplier at full storm strength.")]
        private float _stormWaveWeight = 1f;

        [SerializeField]
        [Tooltip("Wave strength multiplier at zero wind strength.")]
        private float _calmWaveWeight = 0.18f;

        [SerializeField, Range(0f, 1f)]
        [Tooltip("How strongly precipitation roughens the surface, as a fraction of the wave set.")]
        private float _rainDisturbance = 0.35f;

        [SerializeField]
        [Tooltip("The owned water system to drive. Resolved from this component's own GameObject when empty.")]
        private WorldWaterSystem _waterSystem;

        /// <summary>Wind speed most recently applied, in kph. Read-only, for diagnostics and tests.</summary>
        public float AppliedWindSpeedKph { get; private set; }

        /// <summary>Wave strength most recently applied.</summary>
        public float AppliedWaveWeight { get; private set; }

        /// <summary>Rain disturbance most recently applied, 0..1.</summary>
        public float AppliedRainDisturbance { get; private set; }

        /// <summary>The system this consumer drives, resolved lazily from its own GameObject.</summary>
        public WorldWaterSystem WaterSystem => _waterSystem != null ? _waterSystem : _waterSystem = GetComponent<WorldWaterSystem>();

        private void Awake()
        {
            if (_waterSystem == null)
                _waterSystem = GetComponent<WorldWaterSystem>();
        }

        /// <summary>
        ///     Applies a weather snapshot to the water.
        /// </summary>
        /// <remarks>
        ///     Interpolates wind and wave strength from the snapshot's own strength value rather than switching between
        ///     discrete weather states, so a transition is continuous and a partially-transitioned snapshot produces
        ///     partially-roughened water. <see cref="WorldWeatherSnapshot.Transition01"/> is deliberately NOT used as the
        ///     blend weight: it describes progress between two named weather states, not how strong the weather is, and
        ///     conflating the two makes water roughest at the midpoint of every transition.
        /// </remarks>
        public void ApplyWeather(in WorldWeatherSnapshot weather)
        {
            var strength = Mathf.Clamp01(weather.WindStrength01);
            var rain = Mathf.Clamp01(weather.Precipitation01) * Mathf.Clamp01(_rainDisturbance);

            AppliedWindSpeedKph = Mathf.Lerp(_calmWindSpeedKph, _stormWindSpeedKph, strength);
            // Rain adds a little effective wind, so a downpour reads as choppier without pretending to be a gale.
            AppliedWindSpeedKph *= 1f + rain * 0.25f;
            AppliedWaveWeight = Mathf.Lerp(_calmWaveWeight, _stormWaveWeight, strength);
            AppliedRainDisturbance = rain;

            var system = WaterSystem;
            ApplyTo(system);
        }

        private void ApplyTo(WorldWaterSystem system)
        {
            if (system == null)
                return;

            // The system owns the wave-set derivation, so weather supplies the INPUTS and never a prebuilt wave set. That
            // keeps one derivation path, which is what makes the shader's waves and a query's waves the same waves.
            system.ApplyWeather(AppliedWindSpeedKph, AppliedWaveWeight, AppliedRainDisturbance);
        }
    }
}
