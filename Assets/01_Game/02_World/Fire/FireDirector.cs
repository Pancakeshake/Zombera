// Scope: F1a world fire - the singleton host that ticks every fire, its save hand-off and spawn helpers.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Zombera.Building;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.Core.Simulation;
using Zombera.Fire;
using Zombera.Jobs;
using Zombera.World.Building;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     One scene host for every live fire. It owns the low-rate tick (0.25 s base, scaled by
    ///     <see cref="SimulationLod" />), the source list and the save/spawn entry points. Burning,
    ///     damage, hazards, stealth and audio are partials with their own responsibility headers.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class FireDirector : MonoBehaviour
    {
        private const double MaxClockJumpGameHours = 2.0;

        [SerializeField] [Min(0.05f)] private float _tickSeconds = 0.25f;

        private static FireDirector _instance;
        private static bool _autoCreateLogged;

        private readonly List<FireSource> _sources = new(32);
        private readonly List<FireSaveRecord> _pendingFreeRecords = new(16);
        private FireSource[] _snapshot = new FireSource[64];
        private FireSource[] _ticked = new FireSource[64];

        private int _snapshotCount;
        private int _tickedCount;
        private float _accumulator;
        private float _elapsedRealSeconds;
        private double _previousGameHour;
        private bool _hasPreviousGameHour;
        private bool _gateClosed;
        private int _spawnedSaveGeneration = -1;

        public static FireDirector Instance => _instance;

        /// <summary>
        ///     True while the session is quitting or the world gate closed, so a structure fire that is
        ///     merely being torn down does not leave a stale save record behind.
        /// </summary>
        internal static bool IsShuttingDown { get; private set; }

        /// <summary>The live host, created on demand only inside a live world; null in the menu.</summary>
        public static FireDirector EnsureInstance()
        {
            if (_instance != null) return _instance;
            if (!BuildingHostState.IsWorldLive()) return null;

            return BuildingHostState.CreateHost<FireDirector>("[FireDirector]", ref _autoCreateLogged);
        }

        /// <summary>Bypasses the world gate for EditMode tests; replaces any existing test host.</summary>
        internal static FireDirector CreateForTests()
        {
            if (_instance != null)
            {
                DestroySafely(_instance.gameObject);
                _instance = null;
            }

            var host = new GameObject("[FireDirectorTests]");
            return host.AddComponent<FireDirector>();
        }

        /// <summary>Simulates the world gate closing for EditMode lifecycle tests.</summary>
        internal static void MarkShuttingDownForTests()
        {
            IsShuttingDown = true;
        }

        /// <summary>Absolute game hour, using the convention the work and save code already uses.</summary>
        internal static double NowGameHour()
        {
            return (double)GameEnvironment.DayNumber * DaySchedule.HourCount + GameEnvironment.Hour;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                enabled = false;
                DestroySafely(this);
                return;
            }

            _instance = this;
            FireAdapters.InstallDefaults();
        }

        private void OnEnable()
        {
            if (_instance != this) return;

            IsShuttingDown = false;
            StructureLifecycle.Changed -= HandleStructureRemoved;
            StructureLifecycle.Changed += HandleStructureRemoved;
        }

        private void OnDisable()
        {
            StructureLifecycle.Changed -= HandleStructureRemoved;

            if (_instance == this) IsShuttingDown = true;
        }

        private void OnApplicationQuit()
        {
            if (_instance == this) IsShuttingDown = true;
        }

        private static void HandleStructureRemoved(StructureLifecycleEvent lifecycleEvent)
        {
            if (!lifecycleEvent.IsRemoved) return;

            FireSaveCache.Remove(lifecycleEvent.StructureIdValue.ToString(CultureInfo.InvariantCulture));
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
                if (IsShuttingDown) FireSaveCache.Clear();
            }

            ReleaseAllStealthLights();
            ClearAudioSelection();
            _sources.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsForDomainReload()
        {
            _instance = null;
            _autoCreateLogged = false;
            IsShuttingDown = false;
        }

        private void Update()
        {
            if (!BuildingHostState.IsWorldLive())
            {
                IsShuttingDown = true;
                if (!_gateClosed)
                {
                    _gateClosed = true;
                    FireSaveCache.Clear();
                }

                _accumulator = 0f;
                return;
            }

            _gateClosed = false;
            IsShuttingDown = false;

            if (GameManager.HasInstance && GameManager.Instance.CurrentState == GameState.Paused)
            {
                _accumulator = 0f;
                return;
            }

            _accumulator += Time.deltaTime;
            if (_accumulator < _tickSeconds) return;

            _accumulator -= _tickSeconds;
            Tick(_tickSeconds);
        }

        // ---------------------------------------------------------------- tick

        private void Tick(float realDeltaSeconds)
        {
            var nowGameHour = NowGameHour();
            var gameHoursDelta = ConsumeGameHoursDelta(nowGameHour);
            TickInternal(realDeltaSeconds, nowGameHour, gameHoursDelta, GameEnvironment.Rain01, false);
        }

        /// <summary>
        ///     Runs exactly one full tick with injected inputs. No cadence skipping and no scene gate, so
        ///     EditMode tests can drive the same code path the Update tick uses.
        /// </summary>
        internal void TickNow(float realDeltaSeconds, double nowGameHour, float rain01)
        {
            var gameHoursDelta = ConsumeGameHoursDelta(nowGameHour);
            TickInternal(realDeltaSeconds, nowGameHour, gameHoursDelta, rain01, true);
        }

        private void TickInternal(
            float realDeltaSeconds,
            double nowGameHour,
            double gameHoursDelta,
            float rain01,
            bool forceAll)
        {
            var delta = realDeltaSeconds > 0f ? realDeltaSeconds : 0f;
            _elapsedRealSeconds += delta;

            CaptureSnapshot();
            SpawnPendingFreeRecords(nowGameHour);

            TickSources(delta, nowGameHour, gameHoursDelta, rain01, forceAll);
            TickSpread(nowGameHour, rain01);
            SyncHazardSet();
            TickBurnTable(delta);
            TickZoneDamage(delta);
            SyncHazardSet();

            SelectAudioSources();
            UpdateStealthLights();
        }

        private double ConsumeGameHoursDelta(double nowGameHour)
        {
            if (!_hasPreviousGameHour)
            {
                _hasPreviousGameHour = true;
                _previousGameHour = nowGameHour;
                return 0.0;
            }

            var delta = nowGameHour - _previousGameHour;
            _previousGameHour = nowGameHour;
            if (delta < 0.0) return 0.0;
            if (delta > MaxClockJumpGameHours) return 0.0;

            return delta;
        }

        private void CaptureSnapshot()
        {
            _snapshotCount = _sources.Count;
            if (_snapshot.Length < _snapshotCount) Array.Resize(ref _snapshot, Mathf.NextPowerOfTwo(_snapshotCount));
            if (_ticked.Length < _snapshotCount) Array.Resize(ref _ticked, _snapshot.Length);

            _sources.CopyTo(_snapshot);
        }

        private void TickSources(
            float realDeltaSeconds,
            double nowGameHour,
            double gameHoursDelta,
            float rain01,
            bool forceAll)
        {
            _tickedCount = 0;

            for (var i = 0; i < _snapshotCount; i++)
            {
                var source = _snapshot[i];
                if (source == null) continue;

                var cadence = forceAll ? 1f : ResolveCadence(source);
                if (!forceAll)
                {
                    source.CadenceCountdown -= realDeltaSeconds;
                    if (source.CadenceCountdown > 0f) continue;

                    source.CadenceCountdown = _tickSeconds * cadence;
                }

                source.ApplyTick(realDeltaSeconds * cadence, nowGameHour, gameHoursDelta, rain01);
                if (source.Phase == FirePhase.Out && !source.IsStructure)
                {
                    DestroySafely(source.gameObject);
                    continue;
                }

                AddTicked(source);
                TickNoiseRepublish(source);
            }
        }

        private static float ResolveCadence(FireSource source)
        {
            var scale = SimulationLod.CadenceScale(source.transform.position);
            return scale > 1f ? scale : 1f;
        }

        private void AddTicked(FireSource source)
        {
            if (_tickedCount >= _ticked.Length) return;

            _ticked[_tickedCount] = source;
            _tickedCount++;
        }

        // ---------------------------------------------------------------- spawn and save

        /// <summary>Creates a free-standing fire GameObject and ignites it. Null for an unknown key.</summary>
        public static FireSource SpawnAt(string presetKey, Vector3 position, GameObject source)
        {
            if (!FireTuningCatalog.TryGet(presetKey, out var tuning))
            {
                Debug.LogWarning("[FireDirector] SpawnAt ignored unknown preset key '" + presetKey + "'.");
                return null;
            }

            var host = new GameObject("[Fire] " + presetKey);
            host.SetActive(false);
            host.transform.position = position;

            var fire = host.AddComponent<FireSource>();
            fire.ConfigureForSpawn(presetKey);
            host.SetActive(true);

            fire.Ignite(tuning.TimedSeconds > 0f ? 0f : 1f);
            return fire;
        }

        internal void Register(FireSource source)
        {
            if (source == null) return;
            if (_sources.Contains(source)) return;

            source.CadenceCountdown = 0f;
            _sources.Add(source);
        }

        internal void Unregister(FireSource source)
        {
            if (source == null) return;

            RemoveStealthLight(source);
            DropAudioSource(source);

            for (var i = 0; i < _sources.Count; i++)
            {
                if (_sources[i] != source) continue;

                SwapRemoveAt(i);
                return;
            }
        }

        private void SwapRemoveAt(int index)
        {
            var last = _sources.Count - 1;
            if (index != last) _sources[index] = _sources[last];

            _sources.RemoveAt(last);
        }

        internal void CollectRecords(List<FireSaveRecord> into)
        {
            if (into == null) return;

            into.Clear();
            for (var i = 0; i < _sources.Count; i++)
            {
                var source = _sources[i];
                if (source == null) continue;

                into.Add(source.BuildSaveRecord());
            }
        }

        private void SpawnPendingFreeRecords(double nowGameHour)
        {
            var generation = FireSaveCache.Generation;
            if (_spawnedSaveGeneration == generation) return;

            _spawnedSaveGeneration = generation;
            _pendingFreeRecords.Clear();
            FireSaveCache.TakeFreeStanding(_pendingFreeRecords);

            for (var i = 0; i < _pendingFreeRecords.Count; i++)
            {
                SpawnSavedFreeRecord(_pendingFreeRecords[i], nowGameHour);
            }

            _pendingFreeRecords.Clear();
        }

        private void SpawnSavedFreeRecord(in FireSaveRecord record, double nowGameHour)
        {
            var key = string.IsNullOrEmpty(record.DefKey) ? FireTuningCatalog.CampfireKey : record.DefKey;
            var host = new GameObject("[Fire] " + key);
            host.SetActive(false);
            host.transform.position = new Vector3(record.X, record.Y, record.Z);

            var fire = host.AddComponent<FireSource>();
            fire.ConfigureForSpawn(key);
            host.SetActive(true);

            if (fire.RestoreFromRecord(record, nowGameHour)) return;

            DestroySafely(host);
        }

        // ---------------------------------------------------------------- shared helpers

        internal readonly struct BurnVictim
        {
            public readonly Zombera.Characters.IDamageable Victim;
            public readonly Transform Root;

            public BurnVictim(Zombera.Characters.IDamageable victim, Transform root)
            {
                Victim = victim;
                Root = root;
            }
        }

        private static Vector3 ResolveCameraPosition()
        {
            var camera = Camera.main;
            return camera != null ? camera.transform.position : Vector3.zero;
        }

        private static void DestroySafely(UnityEngine.Object target)
        {
            if (target == null) return;

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEngine.Object.DestroyImmediate(target);
                return;
            }
#endif

            UnityEngine.Object.Destroy(target);
        }
    }
}
