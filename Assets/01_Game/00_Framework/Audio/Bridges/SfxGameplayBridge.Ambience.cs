// Scope: the ambient beds' world inputs. Binds the library's Amb* cues into SfxAmbientController,
// ducks the wind bed under storm wind on GameEnvironment.WeatherChanged, and checks the listener
// against the city footprint once per second (the beds fade over seconds, so 1 Hz is enough).

using UnityEngine;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.World.Roads;

namespace Zombera.Audio
{
    public sealed partial class SfxGameplayBridge
    {
        private const float CityZoneCheckSeconds = 1f;

        private AudioListener _listener;
        private CityFootprint _cityFootprint;
        private float _nextCityZoneTime;

        private void AttachAmbience()
        {
            if (_ambient == null) return;
            _ambient.Bind(_library);
            _cityFootprint = new CityFootprint();
            GameEnvironment.WeatherChanged += OnWeatherWind;
            OnWeatherWind(GameEnvironment.WeatherId);
        }

        private void DetachAmbience()
        {
            GameEnvironment.WeatherChanged -= OnWeatherWind;
            _listener = null;
            _cityFootprint = null;
        }

        private void OnWeatherWind(string weatherId)
        {
            if (_ambient != null) _ambient.SetWind(SfxWeatherMix.AmbientWindGain(weatherId, GameEnvironment.Rain01));
        }

        private void TickCityZone()
        {
            if (_ambient == null || _cityFootprint == null || Time.time < _nextCityZoneTime) return;
            _nextCityZoneTime = Time.time + CityZoneCheckSeconds;
            if (!GameplayActive()) return;
            if (_listener == null) _listener = FindFirstObjectByType<AudioListener>();
            if (_listener == null) return;
            var position = _listener.transform.position;
            _ambient.SetCity(_cityFootprint.Contains(position.x, position.z));
        }

        /// <summary>
        /// Holds the Zombera.World.City region so the bridge's own fields and teardown never load that
        /// assembly; the offline SFX lab does not ship it, Unity always has it loaded.
        /// </summary>
        private sealed class CityFootprint
        {
            private CityRegionAsset _region;
            private bool _resolved;

            // Same footprint rule as HorseStraySpawner.IsInsideCityFootprint (Riding cannot be referenced from here).
            public bool Contains(float x, float z)
            {
                var region = Resolve();
                if (region == null || region.sites == null) return false;
                for (var i = 0; i < region.sites.Count; i++)
                {
                    var site = region.sites[i];
                    if (site == null) continue;
                    if (Mathf.Abs(x - site.centerXZ.x) > site.halfWidthMeters) continue;
                    if (Mathf.Abs(z - site.centerXZ.y) > site.halfDepthMeters) continue;
                    return true;
                }
                return false;
            }

            // Searches the scene once per world session, after the world is Playing (the region is not loaded before).
            private CityRegionAsset Resolve()
            {
                if (_resolved || GameManagerGateway.Instance.CurrentState != GameState.Playing) return _region;
                _resolved = true;
                _region = CityPrefabRoadNetworkBuilder.FindActiveRegionAsset();
                return _region;
            }
        }
    }
}
