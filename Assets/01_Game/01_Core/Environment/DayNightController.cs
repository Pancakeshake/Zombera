#region

using System;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Zombera.Core;
using Zombera.Core.Environment;

#endregion

namespace Zombera.Environment
{
    /// <summary>
    ///     Controls the world day/night cycle by rotating a directional sun light and
    ///     driving skybox, ambient, and fog properties over normalized game time (0–1 = 24h).
    ///     Respects TimeSystem.CurrentTimeScale so pause/slow-mo work automatically.
    ///     Place one instance in the World scene. The editor tool wires everything up.
    /// </summary>
    [AddComponentMenu("Zombera/Environment/Day Night Controller")]
    public sealed partial class DayNightController : MonoBehaviour
    {
        private const float GiUpdateInterval = 5f;
        private static readonly int SAtmosphereThicknessId = Shader.PropertyToID("_AtmosphereThickness");
        private static readonly int SExposureId = Shader.PropertyToID("_Exposure");

        [Header("Clock")] [SerializeField] [Range(0f, 24f)]
        private float startingHour = 8f;

        [Tooltip("How many real seconds equal one full game day (default 1200 = 20 min).")] [SerializeField] [Min(1f)]
        private float realSecondsPerGameDay = 1200f;

        [Header("Enviro Calendar")] [SerializeField]
        private int enviroBaseYear = DayNightEnviroDateLogic.DefaultBaseYear;

        [SerializeField] private int enviroBaseMonth = DayNightEnviroDateLogic.DefaultBaseMonth;
        [SerializeField] private int enviroBaseDay = DayNightEnviroDateLogic.DefaultBaseDay;

        [Header("Sun")] [SerializeField] private Light sun;

        [SerializeField] private Gradient sunColor = new();
        [SerializeField] private AnimationCurve sunIntensity = AnimationCurve.Linear(0f, 0f, 1f, 1f);

        [Header("Ambient")] [SerializeField] private Gradient ambientSkyColor = new();

        [SerializeField] private Gradient ambientEquatorColor = new();
        [SerializeField] private Gradient ambientGroundColor = new();

        [Header("Fog")] [SerializeField] private Gradient fogColor = new();

        [SerializeField] private AnimationCurve fogDensity = AnimationCurve.Linear(0f, 0.003f, 1f, 0.003f);

        [Header("Skybox (Procedural)")] [SerializeField]
        private Material skyboxMaterial;

        [Header("Compatibility")] [SerializeField]
        private bool disableWhenEnviroPresent = true;

        [SerializeField] private bool driveEnviroTimeWhenPresent = true;

        [SerializeField] [Min(0.1f)] private float enviroProbeIntervalSeconds = 5f;

        [SerializeField] private AnimationCurve skyboxAtmosphere = AnimationCurve.Linear(0f, 0.5f, 1f, 0.5f);
        [SerializeField] private AnimationCurve skyboxExposure = AnimationCurve.Linear(0f, 0.2f, 1f, 0.2f);

    #if UNITY_EDITOR
        [Header("Editor Defaults")] [SerializeField]
        private DayNightDefaultsProfile defaultsProfile;
    #endif

        // Legacy debug fields are kept hidden so existing scenes can migrate automatically.
        [SerializeField] [HideInInspector] private bool showTimeDebugReadout;
        [SerializeField] [HideInInspector] private bool showTimeDebugReadoutOnlyWhenDebugMenuVisible = true;
        [SerializeField] [HideInInspector] private Vector2 debugReadoutScreenOffset = new(14f, 14f);

        private float _giTimer;
        private int _lastWholeHour = -1;

        // Double absolute hours; CurrentHour is only the float view published to gameplay.
        private double _absoluteHours;

        // A save restore (or the debug menu) calls SetDayNumber / SetHour. Once it has, the launch argument
        // must not override that field, whether the restore ran before or after Start.
        private bool _daySetExternally;
        private bool _hourSetExternally;
        private DayNightRenderContext _renderContext;
        private TimeSystem _timeSystem;
        private readonly DayNightEnviroBridge _enviroBridge = new();
        private static DayNightController _instance;
        private static bool _warnedAboutMissingInstance;

        public static DayNightController Instance
        {
            get
            {
                if (_instance == null && !_warnedAboutMissingInstance)
                {
                    _warnedAboutMissingInstance = true;
                    Debug.LogWarning("[DayNightController] Instance accessed before Awake assigned a runtime instance.");
                }

                return _instance;
            }
            private set
            {
                _instance = value;
                if (_instance != null) _warnedAboutMissingInstance = false;
            }
        }

        public float CurrentHour { get; private set; }

        public int DayNumber { get; private set; } = 1;

        public float NormalizedTime => CurrentHour / 24f;

        public TimeOfDayPhase CurrentPhase { get; private set; }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Debug.LogWarning(
                    $"[DayNightController] Duplicate instance detected on '{name}'. Keeping '{_instance.name}' and destroying duplicate GameObject.",
                    this);
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void Start()
        {
            _timeSystem = FindFirstObjectByType<TimeSystem>();
            if (sun == null) sun = FindDirectionalLightInScene();

            if (!_hourSetExternally) CurrentHour = startingHour;
            ApplyCommandLineStart();
            _absoluteHours = DayNightClockLogic.ToAbsoluteHours(CurrentHour, DayNumber);
            CurrentPhase = GetPhase(CurrentHour);

            if (TryStartEnviro()) return;

            ApplyAll(NormalizedTime, true);
        }

        /// <summary>
        ///     Applies <c>-worldStartDay</c> / <c>-worldStartHour</c> to a fresh world session, once, before the
        ///     first frame gameplay can read the clock from.
        /// </summary>
        /// <remarks>
        ///     A LOADED SAVE WINS. The save provider restores the clock through <see cref="SetDayNumber" /> /
        ///     <see cref="SetHour" />, which mark the field as externally set. In the normal order the restore
        ///     runs after Start and simply overwrites the launch start; if a restore ever ran before Start, the
        ///     launch value is skipped for that field instead of clobbering it.
        /// </remarks>
        private void ApplyCommandLineStart()
        {
            var parsed = DayNightStartCommandLine.Parse(System.Environment.GetCommandLineArgs());

            if (parsed.Warning != null)
                Debug.LogWarning("[DayNightController] command-line start ignored: " + parsed.Warning);

            if (!parsed.HasAnyOverride) return;

            var applied = false;

            if (parsed.HasDay && !_daySetExternally)
            {
                DayNumber = parsed.Day;
                applied = true;
            }

            if (parsed.HasHour && !_hourSetExternally)
            {
                CurrentHour = DayNightClockLogic.NormalizeHour(parsed.Hour);
                applied = true;
            }

            if (!applied) return;

            Debug.Log(
                "[DayNightController] Command line start: day " + DayNumber + " hour " +
                CurrentHour.ToString("0.###", CultureInfo.InvariantCulture));

            GameEnvironment.PublishClockJump(CurrentHour, DayNumber);
        }

        private void Update()
        {
            if (!CanAdvanceClockForCurrentGameState()) return;

            if (_timeSystem == null)
                _timeSystem = FindFirstObjectByType<TimeSystem>();

            var now = Time.unscaledTime;
            if (now >= _nextEnviroProbeAt)
            {
                _nextEnviroProbeAt = now + EnviroProbeInterval;
                ProbeEnviro();
                if (!enabled) return;
            }

            var scale = IsPaused() ? 0f : (_timeSystem != null ? _timeSystem.CurrentTimeScale : 1f);
            var next = DayNightClockLogic.Advance(_absoluteHours, Time.unscaledDeltaTime, scale, realSecondsPerGameDay);
            _absoluteHours = next.AbsoluteHours;
            CurrentHour = next.Hour;
            DayNumber = next.DayNumber;
            GameEnvironment.PublishClock(CurrentHour, DayNumber, next.DeltaGameHours);

            if (TrySyncEnviro())
            {
                TickEvents();
                return;
            }

            _giTimer += Time.deltaTime;
            var doGi = _giTimer >= GiUpdateInterval;
            if (doGi) _giTimer = 0f;

            ApplyAll(NormalizedTime, doGi);
            TickEvents();
        }

        private static bool CanAdvanceClockForCurrentGameState()
        {
            var gm = GameManagerGateway.Instance;
            if (gm == null) return true;

            var state = gm.CurrentState;
            return state is GameState.LoadingWorld or GameState.Playing or GameState.Paused;
        }

        /// <summary>
        ///     Pause must freeze the clock even when no <see cref="TimeSystem" /> is present. Unscaled delta time
        ///     ignores <c>Time.timeScale</c>, so the state is tested explicitly instead of trusting a multiplier.
        /// </summary>
        private static bool IsPaused()
        {
            var gm = GameManagerGateway.Instance;
            return gm != null && gm.CurrentState == GameState.Paused;
        }

        private void OnDestroy()
        {
            DayNightRenderApplier.ReleaseRuntimeSkybox();
            if (_instance == this) Instance = null;
        }

        public event Action<float> OnHourChanged;

        public event Action<TimeOfDayPhase> OnPhaseChanged;

        /// <summary>
        ///     The scene's sun: the first directional light that actually lights the world.
        /// </summary>
        /// <remarks>
        ///     LAYER 0 IS THE TEST, NOT MERELY "IS DIRECTIONAL". A preview rig keeps directional lights of its own on a
        ///     layer of their own so they light one subject and nothing else - and those are Directional too, so "the
        ///     first directional light in the project" can return one of them and this clock then drives it as if it
        ///     were the sun.
        ///     <para>
        ///         THAT IS NOT HYPOTHETICAL. The character creator's KeyLight kept coming back at intensity 0.56,
        ///         colour (0.999, 0.910, 0.693) and euler (30, 330) - the sun's own angle and its sunset colour - no
        ///         matter how the preview rig was configured, because this method had picked it and was overwriting it
        ///         every tick. A light that does not include the default layer is not lighting the world, whatever it
        ///         is called, so it cannot be the sun.
        ///     </para>
        /// </remarks>
        private static Light FindDirectionalLightInScene()
        {
            Light unlit = null;

            foreach (var light in FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (light.type != LightType.Directional) continue;
                if ((light.cullingMask & 1) == 0) continue;

                // A SUN CASTS, so a shadow-casting directional is preferred over one that merely points the right way.
                // Without this the first match wins and the clock drove the scene's FILL light - which is also
                // directional and also lights the world - repainting the fill with the sun's colour and elevation
                // every tick. The unlit match is kept as a fallback so a scene with one shadowless directional still
                // finds its sun.
                if (light.shadows != LightShadows.None) return light;
                if (unlit == null) unlit = light;
            }

            return unlit;
        }

        public void SetHour(float hour)
        {
            _hourSetExternally = true;
            CurrentHour = DayNightClockLogic.NormalizeHour(hour);
            _absoluteHours = DayNightClockLogic.ToAbsoluteHours(CurrentHour, DayNumber);
            GameEnvironment.PublishClockJump(CurrentHour, DayNumber);

            if (TrySyncEnviroForced())
            {
                TickEvents();
                return;
            }

            ApplyAll(NormalizedTime, true);
        }

        public void SetDayNumber(int dayNumber)
        {
            _daySetExternally = true;
            DayNumber = Mathf.Max(1, dayNumber);
            _absoluteHours = DayNightClockLogic.ToAbsoluteHours(CurrentHour, DayNumber);
            GameEnvironment.PublishClockJump(CurrentHour, DayNumber);
            TrySyncEnviroForced();
        }

        public static TimeOfDayPhase GetPhase(float hour)
        {
            return DayNightClockLogic.GetPhase(hour);
        }

        public bool TryReadEnviroTime(out float enviroHour)
        {
            return _enviroBridge.TryReadEnviroTime(out enviroHour);
        }

        private void ApplyAll(float t, bool forceGi)
        {
            PopulateRenderContext();
            DayNightRenderApplier.Apply(in _renderContext, t, forceGi);
        }

        private void TickEvents()
        {
            var tick = DayNightClockLogic.Tick(CurrentHour, CurrentPhase, _lastWholeHour);
            _lastWholeHour = tick.LastWholeHour;

            if (tick.HourChanged)
                OnHourChanged?.Invoke(CurrentHour);

            if (!tick.PhaseChanged) return;

            CurrentPhase = tick.Phase;
            OnPhaseChanged?.Invoke(CurrentPhase);
        }

        private void PopulateRenderContext()
        {
            _renderContext.Sun = sun;
            _renderContext.SunColor = sunColor;
            _renderContext.SunIntensity = sunIntensity;
            _renderContext.AmbientSkyColor = ambientSkyColor;
            _renderContext.AmbientEquatorColor = ambientEquatorColor;
            _renderContext.AmbientGroundColor = ambientGroundColor;
            _renderContext.FogColor = fogColor;
            _renderContext.FogDensity = fogDensity;
            _renderContext.SkyboxMaterial = skyboxMaterial;
            _renderContext.SkyboxAtmosphere = skyboxAtmosphere;
            _renderContext.SkyboxExposure = skyboxExposure;
            _renderContext.AtmosphereThicknessShaderId = SAtmosphereThicknessId;
            _renderContext.ExposureShaderId = SExposureId;
        }

#if UNITY_EDITOR
        internal DayNightDefaultsProfile DefaultsProfile => defaultsProfile;

        private void Reset()
        {
            DayNightDefaultsProfileUtility.ApplyDefaultsToController(this);
        }

        internal void ApplyZomberaSurvivalDefaults()
        {
            DayNightDefaultsProfileUtility.ApplyDefaultsToController(this);
        }

        internal void ApplyDefaultsProfile(DayNightDefaultsProfile profile)
        {
            defaultsProfile = profile;
            if (profile == null) return;

            sunColor = CloneGradient(profile.SunColor);
            sunIntensity = CloneCurve(profile.SunIntensity);
            ambientSkyColor = CloneGradient(profile.AmbientSkyColor);
            ambientEquatorColor = CloneGradient(profile.AmbientEquatorColor);
            ambientGroundColor = CloneGradient(profile.AmbientGroundColor);
            fogColor = CloneGradient(profile.FogColor);
            fogDensity = CloneCurve(profile.FogDensity);
            skyboxAtmosphere = CloneCurve(profile.SkyboxAtmosphere);
            skyboxExposure = CloneCurve(profile.SkyboxExposure);
        }

        private static AnimationCurve CloneCurve(AnimationCurve source)
        {
            return source == null ? new AnimationCurve() : new AnimationCurve(source.keys);
        }

        private static Gradient CloneGradient(Gradient source)
        {
            var gradient = new Gradient();
            if (source == null) return gradient;

            gradient.SetKeys(source.colorKeys, source.alphaKeys);
            gradient.mode = source.mode;
            return gradient;
        }
#endif
    }
}