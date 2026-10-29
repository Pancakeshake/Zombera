// PerceptionService — the weather/time seam. All GameEnvironment statics are read once per tick here so the
// per-observer and per-pair loops never call a static property themselves. Fog caps sight range and scales
// visibility; rain masks footsteps only (hearing of every other noise is untouched).
using UnityEngine;
using Zombera.Core.Environment;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private bool _weatherActive;
        private float _weatherVisibilityMeters = float.PositiveInfinity;
        private float _weatherFogFactor = 1f;
        private float _weatherFootstepScale = 1f;

        /// <summary>One read of the environment statics per tick, before any observer pass.</summary>
        private void CacheWeatherFrame()
        {
            _weatherActive = GameEnvironment.HasWeather;
            if (!_weatherActive)
            {
                _weatherVisibilityMeters = float.PositiveInfinity;
                _weatherFogFactor = 1f;
                _weatherFootstepScale = 1f;
                return;
            }

            _weatherVisibilityMeters = GameEnvironment.VisibilityMeters;
            _weatherFogFactor = PerceptionWeatherRules.FogFactor(_weatherVisibilityMeters, true);
            _weatherFootstepScale = PerceptionWeatherRules.RainFootstepScale(GameEnvironment.Rain01);
        }

        /// <summary>A configured sight range after the fog visibility cap.</summary>
        private float WeatherSightRange(float sightRange)
        {
            return PerceptionWeatherRules.ClampSightRange(sightRange, _weatherVisibilityMeters, _weatherActive);
        }

        /// <summary>Visibility after the fog factor (1 when no weather has been published).</summary>
        private float ApplyWeatherFog(float visibility)
        {
            return visibility * _weatherFogFactor;
        }

        /// <summary>Footstep radius after the rain mask (1 when dry or unpublished).</summary>
        private float WeatherFootstepRadius(float radius)
        {
            return radius * _weatherFootstepScale;
        }
    }
}
