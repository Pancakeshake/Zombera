using System;
using System.Reflection;
using UnityEngine;
using Zombera.Core.Environment;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Enviro
{
    /// <summary>
    /// Camera bind + Fog / VolumetricClouds / FlatClouds application from WorldEnvironmentProfile.
    /// </summary>
    public sealed partial class EnviroWorldEnvironmentBackend
    {
        /// <summary>Real seconds per 24 game hours; the clock owner does not expose its rate.</summary>
        [SerializeField] private float _realSecondsPerGameDayFallback = 1200f;

        private int _weatherApplyCount;
        private int _lastWeatherRestoreRevision;
        private bool _loggedSharedWeatherAsset;
        private bool _loggedPersistentClouds;
        private bool _loggedPersistentEnvironment;
        private bool _loggedPersistentQuality;

        private static readonly string[] AtmosphereModuleNames =
        {
            "Time",
            "Lighting",
            "Sky",
            "Fog",
            "VolumetricClouds",
            "FlatClouds",
            "Weather",
            "Environment",
            "Quality"
        };

        private void ApplyAtmosphereFromProfile(Component manager, WorldEnvironmentProfile profile)
        {
            if (manager == null || profile == null) return;

            if (profile.BindGameplayCamera)
                EnsureGameplayCamera(manager);

            EnsureAtmosphereModules(manager);
            TryInvoke(manager, "LoadConfiguration");
            TryInvoke(manager, "LoadAllModules");

            ApplyFogSettings(manager, profile);
            ApplyVolumetricCloudSettings(manager, profile);
            ApplyFlatCloudSettings(manager, profile);
            ApplyTimeAndSeasonFromProfile(manager, profile);
            ApplyQualityFromProfile(manager, profile);
            ApplyWorldAnchorFromProfile(manager, profile);
        }

        private static void EnsureGameplayCamera(Component manager)
        {
            if (GetMemberValue(manager, "Camera") is Camera existing && existing != null)
                return;

            var cam = Camera.main;
            if (cam == null)
                cam = FindFirstGameCamera();

            if (cam == null) return;
            TryInvoke(manager, "ChangeCamera", cam);
        }

        private static Camera FindFirstGameCamera()
        {
            var cameras = Resources.FindObjectsOfTypeAll<Camera>();
            for (var i = 0; i < cameras.Length; i++)
            {
                var cam = cameras[i];
                if (cam == null || !cam.enabled) continue;
                if (!cam.gameObject.scene.IsValid()) continue;
                if (cam.cameraType != CameraType.Game) continue;
                return cam;
            }

            return null;
        }

        private static void EnsureAtmosphereModules(Component manager)
        {
            var moduleTypeEnum = FindType("Enviro.EnviroManagerBase+ModuleType");
            if (moduleTypeEnum == null) return;

            for (var i = 0; i < AtmosphereModuleNames.Length; i++)
            {
                var name = AtmosphereModuleNames[i];
                if (GetMemberValue(manager, name) != null) continue;
                if (!Enum.IsDefined(moduleTypeEnum, name)) continue;
                var enumValue = Enum.Parse(moduleTypeEnum, name);
                TryInvoke(manager, "AddModule", enumValue);
            }
        }

        private void ApplyFogSettings(Component manager, WorldEnvironmentProfile profile)
        {
            var fog = GetMemberValue(manager, "Fog");
            if (fog == null) return;

            // LoadConfiguration may rebind modules to the shared configuration sub-assets. Never
            // write those; the runtime tick clones a persistent module before touching it.
            if (!CanWriteEnviroObjects("Fog", ref _loggedPersistentFog, fog))
                return;

            // The hub suppresses fog while it generates (see EnviroFogOverride): this apply runs from
            // the Environment stages mid-run, so without honouring the flag it would put the authored
            // density straight back and hide the terrain being built.
            var suppress = EnviroFogOverride.SuppressFog;
            TrySetMember(fog, "active", !suppress && profile.EnableFog);
            var settings = GetMemberValue(fog, "Settings");
            if (settings == null) return;
            if (!CanWriteEnviroObjects("Fog.Settings", ref _loggedPersistentFog, settings))
                return;

            TrySetMember(settings, "fog", !suppress && profile.EnableFog);
            TrySetMember(settings, "volumetrics", !suppress && profile.EnableVolumetricFog);
            TrySetMember(settings, "fogDensity", suppress ? 0f : profile.FogDensity);
            TrySetMember(settings, "fogHeightFalloff", profile.FogHeightFalloff);
            TrySetMember(settings, "fogHeight", profile.FogHeightWorldY);
            TrySetMember(settings, "globalFogHeight", profile.FogHeightWorldY);

            // The profile drives only the first fog layer's density, so suppression has to clear what
            // it does not own: Enviro renders a second layer (fogDensity2) and scales the whole effect
            // by fogMaxOpacity (default 1 = fully opaque). Leaving those behind kept the scene foggy
            // even with the authored density at zero.
            if (!suppress)
            {
                // A suppression interrupted before WorldBuildFogSuppressor.Restore can leave this at
                // 0, which makes the whole pass invisible even with Settings.fog true.
                TrySetMember(settings, "fogMaxOpacity", 1f);
                TrySetMember(settings, "fogColorBlend", 1f);
                return;
            }

            TrySetMember(settings, "fogDensity2", 0f);
            TrySetMember(settings, "fogMaxOpacity", 0f);
        }

        /// <summary>True when every object is a runtime instance; a shared asset is skipped with one log.</summary>
        private bool CanWriteEnviroObjects(string label, ref bool logged, params object[] objects)
        {
            for (var i = 0; i < objects.Length; i++)
            {
                if (!IsPersistentObject(objects[i]))
                    continue;

                if (!logged)
                {
                    logged = true;
                    Debug.LogWarning(
                        $"[EnviroWorldEnvironmentBackend] Enviro {label} is a shared configuration asset; " +
                        "skipping the write.",
                        this);
                }

                return false;
            }

            return true;
        }

        private void ApplyVolumetricCloudSettings(Component manager, WorldEnvironmentProfile profile)
        {
            var clouds = GetMemberValue(manager, "VolumetricClouds");
            if (clouds == null) return;

            var quality = GetMemberValue(clouds, "settingsQuality");
            var volume = GetMemberValue(clouds, "settingsVolume");
            if (!CanWriteEnviroObjects("VolumetricClouds", ref _loggedPersistentClouds, clouds, quality, volume))
                return;

            TrySetMember(clouds, "active", profile.EnableVolumetricClouds);

            if (quality != null)
                TrySetMember(quality, "volumetricClouds", profile.EnableVolumetricClouds);
            if (volume == null) return;

            TrySetMember(volume, "coverage", profile.VolumetricCloudCoverage);
            TrySetMember(volume, "density", profile.VolumetricCloudDensity);
        }

        private void ApplyFlatCloudSettings(Component manager, WorldEnvironmentProfile profile)
        {
            var flat = GetMemberValue(manager, "FlatClouds");
            if (flat == null) return;

            var settings = GetMemberValue(flat, "settings") ?? GetMemberValue(flat, "Settings");
            if (!CanWriteEnviroObjects("FlatClouds", ref _loggedPersistentClouds, flat, settings))
                return;

            TrySetMember(flat, "active", profile.EnableFlatClouds);
            if (settings == null) return;

            TrySetMember(settings, "useCirrusClouds", profile.EnableCirrusClouds);
            TrySetMember(settings, "cirrusCloudsAlpha", profile.CirrusCloudAlpha);
            TrySetMember(settings, "cirrusCloudsCoverage", profile.CirrusCloudCoverage);
        }

        private bool TrySetWeather(Component manager, string weatherId)
        {
            if (manager == null || string.IsNullOrEmpty(weatherId)) return false;

            var weather = GetMemberValue(manager, "Weather") ?? GetMemberValue(manager, "WeatherModule");
            if (weather == null) return false;

            // A shared Weather module must not be written either: LoadConfiguration binds it to the
            // configuration asset. Remember the request and let the runtime tick apply it to a clone.
            if (IsPersistentObject(weather) || IsPersistentObject(GetMemberValue(weather, "Settings")))
            {
                LogPersistentWeatherOnce();
                _state.ActiveWeatherId = weatherId;
                return MarkWeatherApplied();
            }

            var instant = _weatherApplyCount == 0 ||
                          _lastWeatherRestoreRevision != WorldWeatherDirector.RestoreRevision;

            if (!instant)
                ApplyGameTimeTransitionSpeed(manager, weather, weatherId);

            var enviroTypeName = ResolveEnviroTypeName(weatherId);
            if (TryChangeWeather(weather, enviroTypeName, instant))
                return MarkWeatherApplied();

            var aliases = ResolveWeatherAliases(weatherId);
            for (var i = 0; i < aliases.Length; i++)
            {
                if (TryChangeWeather(weather, aliases[i], instant))
                    return MarkWeatherApplied();
            }

            return false;
        }

        private bool MarkWeatherApplied()
        {
            _weatherApplyCount++;
            _lastWeatherRestoreRevision = WorldWeatherDirector.RestoreRevision;
            // The runtime fog tick publishes the tuned (weather + time-of-day) values; publishing the
            // stock preset here would expose a wrong value for a frame.
            return true;
        }

        private static bool TryChangeWeather(object weather, string weatherId, bool instant)
        {
            if (instant && TryInvoke(weather, "ChangeWeatherInstant", weatherId))
                return true;
            if (TryInvoke(weather, "ChangeWeather", weatherId))
                return true;
            if (TryInvoke(weather, "ChangeWeatherInstant", weatherId))
                return true;
            return TryInvoke(weather, "SetWeatherOverride", weatherId);
        }

        private string ResolveEnviroTypeName(string weatherId)
        {
            var row = _profile != null ? _profile.GetWeatherTuning(weatherId) : null;
            return row != null && !string.IsNullOrEmpty(row.EnviroTypeName)
                ? row.EnviroTypeName
                : weatherId;
        }

        private void ApplyGameTimeTransitionSpeed(Component manager, object weather, string weatherId)
        {
            if (!Application.isPlaying) return;

            // Enviro instantiates module copies in StartModules (EnviroManagerBase.cs:254-325), but
            // LoadConfiguration rebinds them to the configuration asset's sub-assets (:471-496).
            // Never write the shared asset; use Enviro's authored speed instead.
            if (IsSharedConfigurationWeather(manager, weather))
            {
                LogSharedWeatherAssetOnce();
                return;
            }

            var settings = GetMemberValue(weather, "Settings");
            if (settings == null) return;
            if (IsSharedConfigurationSettings(manager, settings) || IsPersistentObject(settings))
            {
                LogSharedWeatherAssetOnce();
                return;
            }

            var row = _profile != null ? _profile.GetWeatherTuning(weatherId) : null;
            var gameMinutes = row != null
                ? Mathf.Max(0.01f, row.TransitionGameMinutes)
                : WeatherTuningDefaults.TransitionGameMinutes;

            var realSecondsPerGameDay = Mathf.Max(1f, _realSecondsPerGameDayFallback);
            var realSeconds = gameMinutes * 60f / (86400f / realSecondsPerGameDay);
            if (realSeconds <= 0f) return;

            // Enviro lerps by speed * Time.deltaTime, so the remaining distance decays as
            // exp(-speed * seconds). 4.6 / seconds reaches ~1% before the target time.
            var speed = 4.6f / realSeconds;
            TrySetMember(settings, "cloudsTransitionSpeed", speed);
            TrySetMember(settings, "fogTransitionSpeed", speed);
            TrySetMember(settings, "lightingTransitionSpeed", speed);
            TrySetMember(settings, "skyTransitionSpeed", speed);
            TrySetMember(settings, "effectsTransitionSpeed", speed);
            TrySetMember(settings, "auroraTransitionSpeed", speed);
            TrySetMember(settings, "environmentTransitionSpeed", speed);
            TrySetMember(settings, "audioTransitionSpeed", speed);
        }

        private static bool IsSharedConfigurationWeather(Component manager, object weather)
        {
            var configuration = GetMemberValue(manager, "configuration");
            if (configuration == null) return false;

            var configuredWeather = GetMemberValue(configuration, "Weather");
            return configuredWeather != null && ReferenceEquals(configuredWeather, weather);
        }

        private static bool IsSharedConfigurationSettings(Component manager, object settings)
        {
            var configuration = GetMemberValue(manager, "configuration");
            if (configuration == null) return false;

            var configuredWeather = GetMemberValue(configuration, "Weather");
            var configuredSettings = configuredWeather != null
                ? GetMemberValue(configuredWeather, "Settings")
                : null;
            return configuredSettings != null && ReferenceEquals(configuredSettings, settings);
        }

        private void LogSharedWeatherAssetOnce()
        {
            if (_loggedSharedWeatherAsset) return;
            _loggedSharedWeatherAsset = true;
            Debug.LogWarning(
                "[EnviroWorldEnvironmentBackend] Enviro Weather module is the shared configuration " +
                "asset; leaving its transition speeds untouched.",
                this);
        }

        private static string[] ResolveWeatherAliases(string weatherId)
        {
            switch (weatherId.Trim().ToLowerInvariant())
            {
                case "clear":
                    return new[] { "Clear Sky", "Clear" };
                case "cloudy":
                    return new[] { "Cloudy 1", "Cloudy 2", "Cloudy" };
                case "fog":
                case "foggy":
                    return new[] { "Foggy", "Fog" };
                case "rain":
                    return new[] { "Rain" };
                case "storm":
                    return new[] { "Storm" };
                case "snow":
                    return new[] { "Snow" };
                default:
                    return Array.Empty<string>();
            }
        }
    }
}
