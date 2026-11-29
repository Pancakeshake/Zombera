using System;
using UnityEngine;
using Zombera.Core.Environment;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Enviro
{
    /// <summary>
    /// Runtime fog owner. Enviro's weather blend is the only per-frame writer of the fog settings;
    /// this partial seeds it with runtime-only <c>EnviroWeatherType</c> clones carrying the authored
    /// <see cref="WeatherFogTuning"/>, keeps height fog switched on, applies the night colour floor
    /// and publishes the effective values. No project asset is ever written.
    /// </summary>
    public sealed partial class EnviroWorldEnvironmentBackend
    {
        private const HideFlags RuntimeCloneFlags = HideFlags.DontSave;
        private const float MultiplierReapplyThreshold = 0.02f;
        private const float PublishEpsilon = 0.001f;

        // Both throttles are required: a frame slower than the interval must still wait for
        // DefaultMinimumFrames rendered frames, so the tick can never collapse to once per frame.
        [SerializeField] private float _fogTickIntervalSeconds = TickGate.DefaultIntervalSeconds;
        [SerializeField] private int _fogTickMinimumFrames = TickGate.DefaultMinimumFrames;

        private static EnviroWorldEnvironmentBackend _fogOwner;

        private Component _fogManager;
        private readonly System.Collections.Generic.Dictionary<string, WeatherFogTuning> _tuningByTypeName = new();
        private WeatherTuningRow[] _defaultRows;

        private string _lastWeatherTypeName;
        private string _appliedWeatherId;
        private float _lastAppliedMultiplier = -1f;
        private float _lastApplyGameMinute = -99999f;
        private float _lastPublishedDensity = -1f;
        private TickGate _fogTickGate;
        private bool _loggedPassiveOwner;
        private bool _loggedPersistentFog;
        private bool _loggedPersistentWeather;
        private bool _loggedNonRuntimeTarget;
        private bool _loggedMissingFog;
        private bool _loggedMissingWeatherType;
        private Func<object, bool> _fogActiveGetter;
        private Func<object, bool> _fogOnGetter;
        private Func<object, bool> _fogVolumetricsGetter;
        private Func<object, float> _fogMaxOpacityGetter;

        private void Update()
        {
            // The passive duplicate must cost one reference comparison per frame. It is called too
            // (both components are on active GameObjects), and used to enter the fog tick before
            // CanApplyWeatherOrFog rejected it. The owner-missing branch preserves takeover if the
            // owning instance is destroyed while this one survives.
            if (!ReferenceEquals(_fogOwner, this))
            {
                if (_fogOwner != null)
                    return;
                if (!Application.isPlaying || !TryClaimFogOwnership())
                    return;
            }

            if (!Application.isPlaying)
                return;

            // Both gates must open: elapsed real time >= the interval AND at least the configured
            // number of rendered frames (default 8) since the last tick.
            var now = Time.unscaledTime;
            var frame = Time.frameCount;
            if (!_fogTickGate.ShouldTick(now, frame))
                return;

            _fogTickGate.MarkTicked(now, frame);
            TickRuntimeFog();
            TickRainReadback();
        }

        private void OnEnable()
        {
            _fogTickGate = new TickGate(
                _fogTickIntervalSeconds > 0f
                    ? _fogTickIntervalSeconds
                    : TickGate.DefaultIntervalSeconds,
                _fogTickMinimumFrames > 0
                    ? _fogTickMinimumFrames
                    : TickGate.DefaultMinimumFrames);

            // Deterministic ownership even when Configure never runs (a world loaded from a save):
            // prefer the shallower instance, i.e. the WorldBuilder one over its WorldBuilderStack child.
            if (!Application.isPlaying)
                return;

            EnableInteriorFill();

            if (_fogOwner == null || ReferenceEquals(_fogOwner, this))
            {
                _fogOwner = this;
                return;
            }

            if (GetHierarchyDepth(transform) < GetHierarchyDepth(_fogOwner.transform))
            {
                _fogOwner = this;
                return;
            }

            LogPassiveOwnerOnce();
        }

        private void OnDestroy()
        {
            DisableInteriorFill();

            if (!ReferenceEquals(_fogOwner, this))
                return;

            ReleaseRuntimeFog();
            _fogOwner = null;
        }

        /// <summary>
        /// First configured backend owns weather/fog. The duplicate on WorldBuilderStack logs once
        /// and stays passive, so the same Enviro module is never driven twice.
        /// </summary>
        private bool TryClaimFogOwnership()
        {
            if (ReferenceEquals(_fogOwner, this))
                return true;

            if (_fogOwner != null)
            {
                LogPassiveOwnerOnce();
                return false;
            }

            _fogOwner = this;
            return true;
        }

        /// <summary>Apply paths claim only when no instance owns the modules yet.</summary>
        private bool CanApplyWeatherOrFog()
        {
            if (ReferenceEquals(_fogOwner, this))
                return true;
            if (_fogOwner != null)
            {
                LogPassiveOwnerOnce();
                return false;
            }
            return TryClaimFogOwnership();
        }

        private static int GetHierarchyDepth(Transform start)
        {
            var depth = 0;
            for (var current = start; current != null; current = current.parent)
                depth++;
            return depth;
        }

        private void LogPassiveOwnerOnce()
        {
            if (_loggedPassiveOwner)
                return;

            _loggedPassiveOwner = true;
            Debug.Log(
                $"[EnviroWorldEnvironmentBackend] '{name}' is passive: '{_fogOwner.name}' owns weather/fog.",
                this);
        }

        private void TickRuntimeFog()
        {
            using var scope = FogTickMarker.Auto();

            if (!Application.isPlaying)
                return;

            // The editor world build suppresses fog while it generates; never fight that.
            if (EnviroFogOverride.SuppressFog)
                return;
            if (!TryGetEnviroManager(out var manager) || manager == null)
                return;
            if (!EnsureRuntimeFogObjects(manager))
                return;

            var fog = _fogModule;
            var weather = _weatherModule;
            if (!IsAliveObject(fog) || !IsAliveObject(weather))
            {
                LogMissingFogOnce();
                return;
            }

            EnsureFogEnabled(fog);
            EnsureActiveWeather(weather);
            var target = GetMemberValue(weather, "targetWeatherType") ?? FirstWeatherTarget();
            var tuning = ResolveFogTuning(target);
            if (tuning == null)
                return;

            var hour = ResolveGameHour(manager);
            ApplyNightFloor(fog, tuning, manager);
            ApplyDensities(weather, target, tuning, hour);
        }

        /// <summary>Re-applies a weather request that had to be deferred off the shared module.</summary>
        private void EnsureActiveWeather(object weather)
        {
            var desired = _state.ActiveWeatherId;
            if (string.IsNullOrEmpty(desired) ||
                string.Equals(desired, _appliedWeatherId, StringComparison.Ordinal))
                return;

            if (!TryChangeWeather(weather, ResolveEnviroTypeName(desired), instant: true) &&
                !TryChangeWeatherAlias(weather, desired))
            {
                LogMissingWeatherTypeOnce(desired);
                _appliedWeatherId = desired;
                return;
            }

            _appliedWeatherId = desired;
            RemapTarget(weather);
        }

        private void LogMissingWeatherTypeOnce(string weatherId)
        {
            if (_loggedMissingWeatherType)
                return;
            _loggedMissingWeatherType = true;
            Debug.LogWarning(
                $"[EnviroWorldEnvironmentBackend] Enviro has no weather type for '{weatherId}'.",
                this);
        }

        private static bool TryChangeWeatherAlias(object weather, string weatherId)
        {
            var aliases = ResolveWeatherAliases(weatherId);
            for (var i = 0; i < aliases.Length; i++)
            {
                if (TryChangeWeather(weather, aliases[i], instant: true))
                    return true;
            }

            return false;
        }

        private void LogMissingFogOnce()
        {
            if (_loggedMissingFog)
                return;

            _loggedMissingFog = true;
            Debug.LogWarning(
                "[EnviroWorldEnvironmentBackend] Enviro Weather/Fog module is missing; fog stays off.",
                this);
        }

        private WeatherFogTuning ResolveFogTuning(object target)
        {
            var typeName = target is UnityEngine.Object unity && unity != null ? unity.name : null;
            if (string.IsNullOrEmpty(typeName))
                return null;
            if (_tuningByTypeName.TryGetValue(typeName, out var cached))
                return cached;

            WeatherFogTuning tuning = null;
            if (_profile != null)
            {
                var row = _profile.GetWeatherTuning(typeName);
                tuning = row?.Fog;
            }

            if (tuning == null)
                tuning = FindDefaultFogTuning(typeName);
            if (tuning != null)
                _tuningByTypeName[typeName] = tuning;
            return tuning;
        }

        private WeatherFogTuning FindDefaultFogTuning(string typeName)
        {
            _defaultRows ??= WeatherTuningDefaults.Create();
            for (var i = 0; i < _defaultRows.Length; i++)
            {
                var row = _defaultRows[i];
                if (row != null && string.Equals(row.EnviroTypeName, typeName, StringComparison.OrdinalIgnoreCase))
                    return row.Fog;
            }

            return null;
        }

        private void ApplyDensities(object weather, object target, WeatherFogTuning tuning, float hour)
        {
            using var scope = ApplyDensitiesMarker.Auto();

            if (target == null)
                return;

            var typeName = target is UnityEngine.Object unity && unity != null ? unity.name : null;
            var weatherChanged = !string.Equals(typeName, _lastWeatherTypeName, StringComparison.Ordinal);
            var multiplier = tuning.EvaluateDensityMultiplier(hour);
            if (!weatherChanged && !ShouldReapplyMultiplier(multiplier, hour))
                return;

            _lastWeatherTypeName = typeName;
            _lastAppliedMultiplier = multiplier;
            _lastApplyGameMinute = hour * 60f;

            EnviroFogMath.ResolveForHour(
                tuning, hour, out var density1, out var density2, out var densitySum, out var visibilityMeters);

            if (IsRuntimeClone(target))
                EnviroFogClone.ApplyFogOverride(target, tuning, density1, density2);
            else
                LogNonRuntimeTargetOnce();

            if (weatherChanged)
                SeedRuntimeFogSettings(_weatherSettings, tuning, density1, density2);

            PublishFog(densitySum, visibilityMeters);
        }

        private bool ShouldReapplyMultiplier(float multiplier, float hour)
        {
            if (_lastAppliedMultiplier < 0f)
                return true;

            var relative = Mathf.Abs(multiplier - _lastAppliedMultiplier) /
                           Mathf.Max(0.0001f, _lastAppliedMultiplier);
            if (relative <= MultiplierReapplyThreshold)
                return false;

            // At most once per game minute, so the blend target is not rewritten every frame.
            return hour * 60f - _lastApplyGameMinute >= 1f;
        }

        private void SeedRuntimeFogSettings(
            object settings, WeatherFogTuning tuning, float density1, float density2)
        {
            if (settings == null || IsPersistentObject(settings))
                return;

            SetFloatMember(settings, "fogDensity", density1);
            SetFloatMember(settings, "fogDensity2", density2);
            SetFloatMember(settings, "fogHeight", tuning.FogHeight);
            SetFloatMember(settings, "fogHeight2", tuning.FogHeight2);
            SetFloatMember(settings, "fogHeightFalloff", tuning.FogHeightFalloff);
            SetFloatMember(settings, "fogHeightFalloff2", tuning.FogHeightFalloff2);
            SetFloatMember(settings, "fogColorBlend", tuning.ColorBlend);
            SetFloatMember(settings, "fogMaxOpacity", 1f);
        }

        private static void SetFloatMember(object target, string name, float value)
        {
            var setter = EnviroMemberCache.FloatSetter(target?.GetType(), name);
            if (setter != null)
            {
                setter(target, value);
                return;
            }

            TrySetMember(target, name, value);
        }

        private void EnsureFogEnabled(object fog)
        {
            var settings = _fogSettings ?? GetMemberValue(fog, "Settings");
            if (settings != null && IsPersistentObject(settings))
            {
                LogPersistentFogOnce();
                return;
            }

            // Typed compiled getters: reading these four fields every fog tick without boxing.
            _fogActiveGetter ??= EnviroMemberCache.BoolGetter(fog?.GetType(), "active");
            if (_fogActiveGetter != null)
            {
                if (!_fogActiveGetter(fog))
                    TrySetMember(fog, "active", true);
            }
            else if (GetMemberValue(fog, "active") is bool active && !active)
            {
                TrySetMember(fog, "active", true);
            }

            if (settings == null)
                return;

            _fogOnGetter ??= EnviroMemberCache.BoolGetter(settings.GetType(), "fog");
            if (_fogOnGetter != null)
            {
                if (!_fogOnGetter(settings))
                    TrySetMember(settings, "fog", true);
            }
            else if (GetMemberValue(settings, "fog") is bool fogOn && !fogOn)
            {
                TrySetMember(settings, "fog", true);
            }

            // A world-build suppression can leave this at 0, which makes the whole pass invisible.
            _fogMaxOpacityGetter ??= EnviroMemberCache.FloatGetter(settings.GetType(), "fogMaxOpacity");
            if (_fogMaxOpacityGetter != null)
            {
                if (_fogMaxOpacityGetter(settings) < 1f)
                    TrySetMember(settings, "fogMaxOpacity", 1f);
            }
            else if (GetMemberValue(settings, "fogMaxOpacity") is float opacity && opacity < 1f)
            {
                TrySetMember(settings, "fogMaxOpacity", 1f);
            }

            if (_profile == null)
                return;

            _fogVolumetricsGetter ??= EnviroMemberCache.BoolGetter(settings.GetType(), "volumetrics");
            if (_fogVolumetricsGetter != null)
            {
                if (_fogVolumetricsGetter(settings) != _profile.EnableVolumetricFog)
                    TrySetMember(settings, "volumetrics", _profile.EnableVolumetricFog);
            }
            else if (GetMemberValue(settings, "volumetrics") is bool volumetrics &&
                     volumetrics != _profile.EnableVolumetricFog)
            {
                TrySetMember(settings, "volumetrics", _profile.EnableVolumetricFog);
            }
        }

        private void PublishFog(float densitySum, float visibilityMeters)
        {
            if (_lastPublishedDensity >= 0f &&
                Mathf.Abs(densitySum - _lastPublishedDensity) <= PublishEpsilon)
                return;

            _lastPublishedDensity = densitySum;
            GameEnvironment.PublishFog(densitySum, visibilityMeters);
        }

        private static float ResolveGameHour(Component manager)
        {
            if (GameEnvironment.HasClock)
                return GameEnvironment.Hour;

            var time = GetMemberValue(manager, "Time");
            if (time != null && TryInvokeFloat(time, "GetTimeOfDay", out var hour))
                return hour;
            return 12f;
        }

        private static bool IsRuntimeClone(object target) =>
            target is UnityEngine.Object unity && unity != null &&
            !IsPersistentObject(unity) &&
            (unity.hideFlags & RuntimeCloneFlags) != 0;

        private static bool IsPersistentObject(object target)
        {
#if UNITY_EDITOR
            return target is UnityEngine.Object unity && UnityEditor.EditorUtility.IsPersistent(unity);
#else
            return false;
#endif
        }

        private void LogPersistentFogOnce()
        {
            if (_loggedPersistentFog)
                return;
            _loggedPersistentFog = true;
            Debug.LogWarning(
                "[EnviroWorldEnvironmentBackend] Enviro Fog Settings are a shared configuration asset; " +
                "leaving them untouched.",
                this);
        }

        private void LogPersistentWeatherOnce()
        {
            if (_loggedPersistentWeather)
                return;
            _loggedPersistentWeather = true;
            Debug.LogWarning(
                "[EnviroWorldEnvironmentBackend] Enviro Weather is a shared configuration asset; " +
                "the runtime tick applies weather on a clone.",
                this);
        }

        private void LogNonRuntimeTargetOnce()
        {
            if (_loggedNonRuntimeTarget)
                return;
            _loggedNonRuntimeTarget = true;
            Debug.LogWarning(
                "[EnviroWorldEnvironmentBackend] Weather target is still a project asset; " +
                "fog override not written.",
                this);
        }
    }
}
