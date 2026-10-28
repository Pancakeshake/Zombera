using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Enviro
{
    /// <summary>
    /// Runtime-clone lifecycle for the fog owner: detaches modules that LoadConfiguration bound to
    /// the shared configuration asset, clones the <c>EnviroWeatherType</c> list, remaps the active
    /// weather and destroys everything on teardown / Enviro re-instantiation.
    /// </summary>
    public sealed partial class EnviroWorldEnvironmentBackend
    {
        private UnityEngine.Object _fogModuleClone;
        private UnityEngine.Object _weatherModuleClone;
        private UnityEngine.Object _qualityModuleClone;
        private UnityEngine.Object _fogModuleOriginal;
        private UnityEngine.Object _weatherModuleOriginal;
        private UnityEngine.Object _qualityModuleOriginal;
        private UnityEngine.Object _qualityAssetClone;
        private UnityEngine.Object _qualityAssetOriginal;
        private readonly List<UnityEngine.Object> _weatherClones = new();
        private readonly List<UnityEngine.Object> _weatherSources = new();

        private object _fogModule;
        private object _weatherModule;
        private object _fogSettings;
        private object _weatherSettings;
        private IList _weatherTypes;
        private RuntimeCloneGate _runtimeFogGate;

        /// <summary>
        /// Prepares the runtime clones exactly once per Enviro manager instance. The steady-state
        /// call is one reference check, one instance-id comparison and two liveness checks; it
        /// never re-walks the weather list, re-instantiates an asset or resolves a reflective
        /// member. A cached reference that Unity destroyed triggers one repair pass.
        /// </summary>
        private bool EnsureRuntimeFogObjects(Component manager)
        {
            using var scope = EnsureRuntimeFogObjectsMarker.Auto();

            if (manager == null)
                return false;

            var instanceId = manager.GetInstanceID();
            var sameManager = ReferenceEquals(manager, _fogManager) &&
                              _runtimeFogGate.IsCurrent(instanceId);
            if (sameManager && IsAliveObject(_fogModule) && IsAliveObject(_weatherModule))
                return true;

            if (!ReferenceEquals(manager, _fogManager))
            {
                ReleaseRuntimeFog();
                _fogManager = manager;
            }

            // Marks the manager id current. The clone lifecycle below runs on the first tick for
            // this manager and again only if a cached clone was destroyed underneath us.
            _runtimeFogGate.NeedsCreate(instanceId);
            PrepareRuntimeFogObjects(manager);
            return IsAliveObject(_fogModule) && IsAliveObject(_weatherModule);
        }

        private void PrepareRuntimeFogObjects(Component manager)
        {
            EnsureRuntimeModule(
                manager, "Fog", ref _fogModuleClone, ref _fogModuleOriginal, ref _loggedPersistentFog);
            EnsureRuntimeModule(
                manager, "Weather", ref _weatherModuleClone, ref _weatherModuleOriginal, ref _loggedPersistentWeather);

            _fogModule = GetMemberValue(manager, "Fog");
            _weatherModule = GetMemberValue(manager, "Weather");
            _fogSettings = IsAliveObject(_fogModule)
                ? GetMemberValue(_fogModule, "Settings")
                : null;

            if (!IsAliveObject(_weatherModule))
            {
                _weatherSettings = null;
                _weatherTypes = null;
                return;
            }

            EnsureWeatherClones(_weatherModule);
            RemapTarget(_weatherModule);
            EnsureQualityFogGate(manager);

            _weatherSettings = GetMemberValue(_weatherModule, "Settings");
            _weatherTypes = _weatherSettings != null
                ? GetMemberValue(_weatherSettings, "weatherTypes") as IList
                : null;
        }

        /// <summary>
        /// The URP pass gates fog on <c>Quality.Settings.defaultQuality.fogOverride.fog</c>
        /// (EnviroURPRenderPass.cs:194), which is 0 in the shipped High asset. Clone the quality
        /// asset and flip that gate at runtime; the project asset is never written.
        /// </summary>
        private void EnsureQualityFogGate(Component manager)
        {
            var quality = GetMemberValue(manager, "Quality");
            if (!IsAliveObject(quality))
                return;

            quality = EnsureRuntimeModule(
                manager, "Quality", ref _qualityModuleClone, ref _qualityModuleOriginal,
                ref _loggedPersistentQuality);
            if (!IsAliveObject(quality))
                return;

            var settings = GetMemberValue(quality, "Settings");
            if (settings == null || IsPersistentObject(settings))
                return;

            if (GetMemberValue(settings, "defaultQuality") is not UnityEngine.Object current || current == null)
                return;

            if (!ReferenceEquals(current, _qualityAssetClone))
                CloneQualityAsset(settings, current);

            var fogOverride = GetMemberValue(_qualityAssetClone, "fogOverride");
            if (fogOverride == null)
                return;

            if (GetMemberValue(fogOverride, "fog") is bool fogOn && !fogOn)
                TrySetMember(fogOverride, "fog", true);
            if (_profile != null &&
                GetMemberValue(fogOverride, "volumetrics") is bool volumetrics &&
                volumetrics != _profile.EnableVolumetricFog)
                TrySetMember(fogOverride, "volumetrics", _profile.EnableVolumetricFog);
        }

        private void CloneQualityAsset(object settings, UnityEngine.Object source)
        {
            DestroyRuntimeObject(_qualityAssetClone);
            _qualityAssetOriginal = source;
            _qualityAssetClone = EnviroFogClone.Instantiate(source);
            if (_qualityAssetClone == null)
                return;

            TrySetMember(settings, "defaultQuality", _qualityAssetClone);
            ReplaceQualityListEntry(settings, source, _qualityAssetClone);
        }

        private static void ReplaceQualityListEntry(
            object settings, UnityEngine.Object from, UnityEngine.Object to)
        {
            if (from == null || to == null)
                return;
            if (GetMemberValue(settings, "Qualities") is not IList list)
                return;

            for (var i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], from))
                    list[i] = to;
            }
        }

        /// <summary>
        /// LoadConfiguration can rebind a module to the shared configuration sub-assets. Clone such a
        /// module once and switch the manager to the clone; never write the asset.
        /// </summary>
        private object EnsureRuntimeModule(
            Component manager,
            string memberName,
            ref UnityEngine.Object clone,
            ref UnityEngine.Object original,
            ref bool logged)
        {
            var module = GetMemberValue(manager, memberName);
            if (!IsAliveObject(module))
                return null;
            if (IsRuntimeClone(module))
                return module;

            var settings = GetMemberValue(module, "Settings");
            if (!IsPersistentObject(module) && !IsPersistentObject(settings))
                return module;

            if (!logged)
            {
                logged = true;
                Debug.LogWarning(
                    $"[EnviroWorldEnvironmentBackend] Enviro {memberName} is a shared configuration asset; " +
                    "using a runtime clone instead of writing it.",
                    this);
            }

            if (clone == null && module is UnityEngine.Object source)
            {
                original = source;
                clone = UnityEngine.Object.Instantiate(source);
                clone.hideFlags = RuntimeCloneFlags;
                clone.name = source.name + " (Runtime)";
            }

            if (clone != null)
                TrySetMember(manager, memberName, clone);
            return clone;
        }

        private void EnsureWeatherClones(object weather)
        {
            var settings = GetMemberValue(weather, "Settings");
            if (settings == null)
                return;
            if (GetMemberValue(settings, "weatherTypes") is not IList list || list.Count == 0)
                return;
            if (HasCloneList(list))
                return;

            ClearWeatherCloneList(list);
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is not UnityEngine.Object source || source == null)
                    continue;
                var clone = EnviroFogClone.Instantiate(source);
                if (clone == null)
                    continue;
                list[i] = clone;
                _weatherClones.Add(clone);
                _weatherSources.Add(source);
            }
        }

        private bool HasCloneList(IList list)
        {
            if (_weatherClones.Count != list.Count || _weatherSources.Count != list.Count)
                return false;
            for (var i = 0; i < list.Count; i++)
            {
                if (!ReferenceEquals(list[i], _weatherClones[i]))
                    return false;
            }

            return true;
        }

        private void ClearWeatherCloneList(IList list)
        {
            if (list != null && _weatherClones.Count == list.Count && _weatherSources.Count == list.Count)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (ReferenceEquals(list[i], _weatherClones[i]))
                        list[i] = _weatherSources[i];
                }
            }

            DestroyWeatherClones();
        }

        private void RemapTarget(object weather)
        {
            RemapObjectMember(weather, "targetWeatherType");
            RemapObjectMember(weather, "currentWeatherType");
        }

        private void RemapObjectMember(object weather, string member)
        {
            if (GetMemberValue(weather, member) is not UnityEngine.Object current || current == null)
                return;
            if (IsRuntimeClone(current))
                return;

            var clone = FindCloneByName(current.name);
            if (clone != null)
                TrySetMember(weather, member, clone);
        }

        private UnityEngine.Object FindCloneByName(string objectName)
        {
            for (var i = 0; i < _weatherClones.Count; i++)
            {
                var clone = _weatherClones[i];
                if (clone != null && clone.name == objectName)
                    return clone;
            }

            return null;
        }

        private object FirstWeatherTarget()
        {
            var list = _weatherTypes;
            if (list == null || list.Count == 0)
                return null;
            return list[0];
        }

        private void ReleaseRuntimeFog()
        {
            ForgetEnviroManager(_fogManager);
            RestoreWeatherCloneList();
            RestoreQualityAsset();
            RestoreModule(_fogManager, "Fog", _fogModuleClone, _fogModuleOriginal);
            RestoreModule(_fogManager, "Weather", _weatherModuleClone, _weatherModuleOriginal);
            RestoreModule(_fogManager, "Quality", _qualityModuleClone, _qualityModuleOriginal);
            DestroyRuntimeObject(_fogModuleClone);
            DestroyRuntimeObject(_weatherModuleClone);
            DestroyRuntimeObject(_qualityModuleClone);
            DestroyRuntimeObject(_qualityAssetClone);

            _fogModuleClone = null;
            _weatherModuleClone = null;
            _qualityModuleClone = null;
            _fogModuleOriginal = null;
            _weatherModuleOriginal = null;
            _qualityModuleOriginal = null;
            _qualityAssetClone = null;
            _qualityAssetOriginal = null;
            _fogManager = null;
            _fogModule = null;
            _weatherModule = null;
            _fogSettings = null;
            _weatherSettings = null;
            _weatherTypes = null;
            _runtimeFogGate.Reset();
            _tuningByTypeName.Clear();
            _lastWeatherTypeName = null;
            _appliedWeatherId = null;
            _lastAppliedMultiplier = -1f;
            _lastApplyGameMinute = -99999f;
            _lastPublishedDensity = -1f;
            _nightFloorApplied = false;
            _dayAmbientGradient = null;
            _nightGradient = null;
            _nightColorKeys = null;
            _nightAlphaKeys = null;
            _nightGradientInitialised = false;
            _isNightGetter = null;
            _fogActiveGetter = null;
            _fogOnGetter = null;
            _fogVolumetricsGetter = null;
            _fogMaxOpacityGetter = null;
        }

        private void RestoreWeatherCloneList()
        {
            var weather = GetMemberValue(_fogManager, "Weather");
            var settings = weather != null ? GetMemberValue(weather, "Settings") : null;
            var list = settings != null ? GetMemberValue(settings, "weatherTypes") as IList : null;
            ClearWeatherCloneList(list);
        }

        private void RestoreQualityAsset()
        {
            var quality = GetMemberValue(_fogManager, "Quality");
            var settings = quality != null ? GetMemberValue(quality, "Settings") : null;
            if (settings == null || _qualityAssetClone == null || _qualityAssetOriginal == null)
                return;

            if (ReferenceEquals(GetMemberValue(settings, "defaultQuality"), _qualityAssetClone))
                TrySetMember(settings, "defaultQuality", _qualityAssetOriginal);
            ReplaceQualityListEntry(settings, _qualityAssetClone, _qualityAssetOriginal);
        }

        private static void RestoreModule(
            Component manager, string member, UnityEngine.Object clone, UnityEngine.Object original)
        {
            if (manager == null || clone == null || original == null)
                return;
            if (!ReferenceEquals(GetMemberValue(manager, member), clone))
                return;
            TrySetMember(manager, member, original);
        }

        private void DestroyWeatherClones()
        {
            for (var i = 0; i < _weatherClones.Count; i++)
                DestroyRuntimeObject(_weatherClones[i]);
            _weatherClones.Clear();
            _weatherSources.Clear();
        }

        private static void DestroyRuntimeObject(UnityEngine.Object target)
        {
            if (target == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(target);
            else
                UnityEngine.Object.DestroyImmediate(target);
        }
    }
}
