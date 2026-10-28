using System;
using UnityEngine;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Enviro
{
    /// <summary>
    /// Enviro sky/weather backend via reflection so World.City never hard-references Enviro.
    /// </summary>
    [AddComponentMenu("Zombera/World/Enviro World Environment Backend")]
    [DisallowMultipleComponent]
    public sealed partial class EnviroWorldEnvironmentBackend : MonoBehaviour,
        IWorldEnvironmentBackend,
        IWorldEnvironmentProfileBinder,
        IWorldWeatherConsumer
    {
        private const string SharedEnviroPrefabPath =
            "Assets/02_Shared/Prefabs/Systems/Environment/Enviro 3.prefab";
        private const string ThirdPartyEnviroPrefabPath =
            "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Enviro 3.prefab";
        private const string DefaultEnviroConfigPath =
            "Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Profiles/Configurations/Default Enviro Configuration 3_3_2.asset";

        [SerializeField] private WorldEnvironmentProfile _profile;
        [SerializeField] private GameObject _enviroPrefab;
        [SerializeField] private Transform _root;
        [SerializeField] private bool _logMissingOnce = true;

        private bool _loggedMissing;
        private GameObject _enviroInstance;
        private WorldEnvironmentState _state = new();

        public void BindProfile(WorldEnvironmentProfile environment) =>
            _profile = environment;

        public bool Validate(WorldEnvironmentProfile profile, out string error)
        {
            error = null;
            if (profile == null)
            {
                error = "WorldEnvironmentProfile is required.";
                return false;
            }

            if (!EnsureEnviroManager(out _))
            {
                error = "Enviro manager not found and could not be provisioned.";
                return false;
            }

            EnsureUrpSupportForProfile(profile);

            if (profile.RequireUrpRenderFeature && !TryValidateUrpRenderFeature(out var urpError))
            {
                error = urpError;
                return false;
            }

            return true;
        }

        public void Configure(WorldEnvironmentContext context)
        {
            if (context?.Profile != null)
                _profile = context.Profile;

            // Only one backend may drive Enviro; the duplicate on WorldBuilderStack stays passive.
            if (!TryClaimFogOwnership())
                return;

            if (!EnsureEnviroManager(out var manager))
            {
                LogMissingOnce("Configure");
                return;
            }

            EnsureUrpSupportForProfile(_profile);
            ApplyProfileRefs(manager, _profile);
            ApplyAtmosphereFromProfile(manager, _profile);

            // Detach the shared configuration modules and swap in runtime weather clones before the
            // first ChangeWeather, so a play-mode world build never writes the configuration asset.
            if (Application.isPlaying)
            {
                EnsureRuntimeFogObjects(manager);
                if (_profile != null)
                    ApplyFogSettings(manager, _profile);
            }

            if (!string.IsNullOrEmpty(_state.ActiveWeatherId))
                TrySetWeather(manager, _state.ActiveWeatherId);
            else if (_profile != null)
                TrySetWeather(manager, _profile.StartingWeatherId);

            if (_profile != null)
            {
                _state.TimeOfDayHours = _profile.TimeOfDayHours;
                _state.Season = _profile.Season;
            }

            ApplySunAuthority(manager);
            MarkEnviroSceneDirty(manager);
            Debug.Log($"[EnviroWorldEnvironmentBackend] Configured: {DescribeConfiguredSetup()}", this);
        }

        private static void MarkEnviroSceneDirty(Component manager)
        {
#if UNITY_EDITOR
            // NOTHING TO MARK WHILE PLAYING, and asking is not free: EditorSceneManager.MarkSceneDirty throws a
            // NullReferenceException on a play-mode scene, which failed ConfigureSkyAndWeather and stopped the whole
            // session-start build with "[WorldBuild] Stopping RunRange after failed stage ConfigureSkyAndWeather".
            //
            // The call is also wrong on its own terms here. In play mode the edit-mode scene is not what was mutated,
            // the mutation is discarded on exit, and dirtying the scene is how a "save the scene?" prompt gets raised
            // over a world that is fully regenerated anyway - the prompt that produced the 1.7 GB scene backup.
            if (Application.isPlaying) return;
            if (manager == null) return;
            UnityEditor.EditorUtility.SetDirty(manager.gameObject);
            if (manager.gameObject.scene.IsValid() && manager.gameObject.scene.isLoaded)
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(manager.gameObject.scene);
#endif
        }

        public void ApplyWeather(in WorldWeatherSnapshot weather)
        {
            if (!CanApplyWeatherOrFog())
                return;

            _state.ActiveWeatherId = weather.WeatherId;
            _state.Transition01 = weather.Transition01;
            _state.WindStrength01 = weather.WindStrength01;
            _state.Precipitation01 = weather.Precipitation01;
            _state.TemperatureCelsius = weather.TemperatureCelsius;

            if (!EnsureEnviroManager(out var manager)) return;
            TrySetWeather(manager, weather.WeatherId);
        }

        public void Restore(WorldEnvironmentState state)
        {
            if (!CanApplyWeatherOrFog())
                return;

            _state = state ?? new WorldEnvironmentState();
            if (!EnsureEnviroManager(out var manager))
            {
                LogMissingOnce("Restore");
                return;
            }

            TrySetWeather(manager, _state.ActiveWeatherId);
            if (_profile != null)
            {
                ApplyTimeAndSeasonFromProfile(manager, _profile);
                ApplyQualityFromProfile(manager, _profile);
                // Restore previously skipped fog entirely (r3 §1), so a build that ended with
                // suppressed fog left it off for the whole session. Re-seed it here.
                ApplyFogSettings(manager, _profile);
            }
            else
            {
                // The controller, when present, is the only clock; it force-pushes the restored (day, hour).
                if (GameEnvironment.HasClockOwner)
                {
                    GameEnvironment.RequestClockResync();
                }
                else
                {
                    var time = GetMemberValue(manager, "Time");
                    TryInvoke(time, "SetTimeOfDay", _state.TimeOfDayHours);
                }

                var environment = GetMemberValue(manager, "Environment");
                TryChangeSeason(environment, _state.Season);
            }

            ApplySunAuthority(manager);
        }

        public WorldEnvironmentState Capture()
        {
            return new WorldEnvironmentState
            {
                ActiveWeatherId = _state.ActiveWeatherId,
                Transition01 = _state.Transition01,
                HoursUntilNextChange = _state.HoursUntilNextChange,
                WindStrength01 = _state.WindStrength01,
                Precipitation01 = _state.Precipitation01,
                TemperatureCelsius = _state.TemperatureCelsius,
                TimeOfDayHours = _state.TimeOfDayHours,
                Season = _state.Season
            };
        }

        public void TearDown()
        {
            ReleaseRuntimeFog();
            if (ReferenceEquals(_fogOwner, this))
                _fogOwner = null;

            DestroyInstance(ref _enviroInstance);
            if (_root == null) return;
            var rootGo = _root.gameObject;
            _root = null;
            DestroyInstance(ref rootGo);
        }

        private void ApplyProfileRefs(Component manager, WorldEnvironmentProfile profile)
        {
            if (manager == null) return;

            var config = profile?.EnviroConfig;
            if (config == null)
                config = LoadDefaultConfig();

            TrySetMember(manager, "configuration", config);
            if (profile?.EnviroZone != null)
            {
                TrySetMember(manager, "defaultZone", profile.EnviroZone);
                TrySetMember(manager, "currentZone", profile.EnviroZone);
            }

            if (profile?.EnviroWeatherPresetLibrary != null)
                TrySetMember(manager, "Weather", profile.EnviroWeatherPresetLibrary);
        }

        /// <summary>
        /// Publishes Enviro's directional as URP/Crest main-light authority.
        /// Allowed in Edit Mode Hub (no GameManager) and world states; blocked in MainMenu.
        /// </summary>
        private void ApplySunAuthority(Component manager)
        {
            if (!CanMutateRenderSettingsSun())
                return;

            var sun = ResolveEnviroDirectionalLight(manager);
            if (sun == null || sun.type != LightType.Directional)
                return;

            RenderSettings.sun = sun;
        }

        private static Light ResolveEnviroDirectionalLight(Component manager)
        {
            if (manager == null)
                return null;

            var objects = GetMemberValue(manager, "Objects");
            if (objects == null)
                return null;

            return GetMemberValue(objects, "directionalLight") as Light;
        }

        private static bool CanMutateRenderSettingsSun()
        {
            var gm = GameManagerGateway.Instance;
            if (gm == null)
                return true;

            return gm.CurrentState != GameState.MainMenu;
        }

        private static UnityEngine.Object LoadDefaultConfig()
        {
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadMainAssetAtPath(DefaultEnviroConfigPath);
#else
            return null;
#endif
        }

        private bool EnsureEnviroManager(out Component manager)
        {
            // Provisioning is not a per-frame path, so a scene scan is allowed here to find an
            // already-standing manager whose Enviro static has not been read yet.
            if (TryGetEnviroManager(out manager, allowSceneScan: true))
                return true;

            EnsureRoot();
            var prefab = ResolveEnviroPrefab();
            if (prefab == null)
                return false;

            _enviroInstance = Instantiate(prefab, _root);
            _enviroInstance.name = "Enviro 3";
            return TryGetEnviroManager(out manager, allowSceneScan: true);
        }

        private GameObject ResolveEnviroPrefab()
        {
            if (_enviroPrefab != null)
                return _enviroPrefab;

#if UNITY_EDITOR
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(SharedEnviroPrefabPath)
                         ?? UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(ThirdPartyEnviroPrefabPath);
            if (prefab != null)
                _enviroPrefab = prefab;
            return prefab;
#else
            return null;
#endif
        }

        private void EnsureRoot()
        {
            if (_root != null) return;
            var go = new GameObject("EnviroRoot");
            go.transform.SetParent(transform, false);
            _root = go.transform;
        }

        private static void DestroyInstance(ref GameObject instance)
        {
            if (instance == null) return;
            if (Application.isPlaying)
                Destroy(instance);
            else
                DestroyImmediate(instance);
            instance = null;
        }

        private void LogMissingOnce(string op)
        {
            if (!_logMissingOnce || _loggedMissing) return;
            _loggedMissing = true;
            Debug.LogWarning(
                $"[EnviroWorldEnvironmentBackend] Enviro manager missing during {op}. " +
                "Install Enviro under Assets/03_ThirdParty/Enviro 3 - Sky and Weather or assign an Enviro prefab.",
                this);
        }

    }
}
