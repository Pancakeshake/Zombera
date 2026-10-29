// PerceptionService — the single Unity host that feeds the Unity-free perception core (Zombera.Perception).
//
// SCOPE AND KNOWN SEAMS
//  * Ticks only in LoadingWorld / Playing / Paused (read through GameManagerGateway); nothing runs in MainMenu.
//  * Zombie observers come from RuntimeAiRegistry.Zombies. ZombieManager.GetActiveZombies is NOT used:
//    it lives in Zombera.World, which already references Zombera.AI, so Zombera.AI cannot reference it back.
//  * Human NPC observers (survivors / bandits / non-player enemies) and registered squad observers are the
//    Host partials' concern (PerceptionService.HumanObservers.cs / .SquadObservers.cs).
//  * NoiseListener is left untouched. NoiseManager (its only router) is installed in no scene and nothing
//    creates it, so this service is the only consumer of NoiseEvent; it also synthesises footsteps and doors.
//  * TrafficSystem.CarHonked is not subscribed for the same assembly reason (Zombera.World). A World-side
//    bridge should call ReportExternalNoise(...) when/if the horn emitter is wired there.
//  * InteriorVisibilityGrid is NOT used in v1: sight is a physics ray plus door state. The grid would need a
//    per-house host and the interior chunks only exist while a house is focused.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Zombera.AI.Perception.Actions;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    /// <summary>
    ///     One budgeted round-robin host for awareness, noise routing and the stealth XP rule. All heavy work is
    ///     capped per frame (<see cref="_maxLinecastsPerFrame" />, <see cref="_maxNoisePathsPerFrame" />) and every
    ///     buffer is reused, so a steady-state frame allocates nothing.
    /// </summary>
    public sealed partial class PerceptionService : MonoBehaviour
    {
        /// <summary>Target id used for noise whose source is not a Unit (doors, footsteps of unknown owners).</summary>
        public const int AnonymousTargetId = -1;

        [Header("Capacity")]
        [SerializeField] [Min(16)] private int _awarenessCapacity = 2048;
        [SerializeField] [Min(16)] private int _witnessCapacity = 512;

        [Header("Budget")]
        [SerializeField] [Min(0.05f)] private float _observerIntervalSeconds = 0.25f;
        [SerializeField] [Min(0.1f)] private float _observerRefreshSeconds = 0.5f;
        [SerializeField] [Min(1)] private int _maxLinecastsPerFrame = 32;
        [SerializeField] [Min(0)] private int _maxNoisePathsPerFrame = 4;

        [Header("Sight")]
        [SerializeField] [Min(0.1f)] private float _eyeHeight = 1.6f;

        [SerializeField] private LayerMask _occlusionMask = (1 << 0) | (1 << 7);

        [Header("Emitters")]
        [SerializeField] [Min(0.05f)] private float _footstepIntervalSeconds = 0.5f;
        [SerializeField] [Min(0.25f)] private float _stealthXpIntervalSeconds = 0.5f;

        [SerializeField] [Min(0.5f)] private float _anonymousNoiseMemorySeconds = 4f;

        [Header("Determinism")]
        [SerializeField] private int _perceptionSeed = 12345;

        [Header("Tuning (PerceptionTuning overrides)")]
        [SerializeField] [Range(5f, 90f)] private float _focusedHalfAngle = 35f;
        [SerializeField] [Range(10f, 180f)] private float _peripheralHalfAngle = 100f;
        [SerializeField] [Range(0f, 1f)] private float _peripheralFactor = 0.35f;
        [SerializeField] [Min(0f)] private float _riseRatePerSecond = 1.2f;
        [SerializeField] [Min(0f)] private float _decayGraceSeconds = 2f;
        [SerializeField] [Min(0f)] private float _decayPerSecond = 0.15f;
        [SerializeField] [Range(0.01f, 1f)] private float _suspiciousThreshold = 0.3f;
        [SerializeField] [Range(0.01f, 1f)] private float _searchingThreshold = 0.65f;
        [SerializeField] [Min(0f)] private float _alertedHoldSeconds = 8f;
        [SerializeField] [Range(0f, 2f)] private float _noiseImpulseGain = 0.8f;
        [SerializeField] [Range(0f, 0.5f)] private float _minEffectiveVisibility = 0.02f;
        [SerializeField] [Min(0f)] private float _footstepRadiusWalk = 4f;
        [SerializeField] [Min(0f)] private float _footstepRadiusRun = 10f;

        private readonly List<Unit> _candidateBuffer = new(16);
        private readonly List<Unit> _hearingBuffer = new(16);
        private readonly List<Unit> _footstepUnitBuffer = new(32);
        private readonly List<Unit> _stealthUnitBuffer = new(8);
        private readonly HashSet<int> _seenTargetIds = new();
        private readonly HashSet<int> _distinctColliderIds = new();
        private readonly Dictionary<int, Unit> _colliderUnits = new();
        private readonly Dictionary<int, DoorController> _colliderDoors = new();
        private readonly Dictionary<int, IPerceptionOccluder> _colliderOccluders = new();
        private readonly Dictionary<int, NoiseMemory> _anonymousNoise = new();
        private readonly Dictionary<int, float> _targetLightCache = new();
        private readonly PerceptionRoundRobin _roundRobin = new();

        private RaycastHit[] _sightHits;
        private RaycastHit[] _soundHits;
        private PerceptionBlockerKind[] _sightBlockers;
        private float[] _sightBlockerFactors;
        private PerceptionBlockerKind[] _soundBlockers;
        private float[] _soundBlockerFactors;
        private Vector3[] _navCornerBuffer;
        private NavMeshPath _navMeshPath;
        private IPerceptionLightSource _lightSource;

        private int _noisePathBudget;
        private float _nextFootstepAt;
        private float _nextStealthXpAt;
        private float _stealthSeconds;
        private bool _noiseSubscribed;
        private bool _wasInWorld;
        private float _targetLightCacheExpiresAt;

        public static PerceptionService Instance { get; private set; }

        public AwarenessTable Awareness { get; private set; }

        public WitnessLedger Witnesses { get; private set; }

        public PerceptionTuning Tuning { get; private set; }

        public IRandomSource Random { get; private set; }

        /// <summary>World seed the service resolved at initialization (deterministic civilian/loot rolls read it).</summary>
        public int WorldSeed { get; private set; }

        /// <summary>Fires when an observer-target pair changes state (observerId, targetUnitId, newState).</summary>
        public event Action<int, int, AwarenessState> StateChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                enabled = false;
                return;
            }

            Instance = this;
            EnsureInitialized();
        }

        private void OnEnable()
        {
            if (Instance != null && Instance != this) return;
            if (Instance == null) Instance = this;
            EnsureInitialized();
            Zombera.Interiors.HouseRegistry.DoorChanged += OnDoorChanged;
            TrySubscribeNoise();
            SubscribeCombatWitness();
            SubscribeDirectControl();
        }

        private void Start()
        {
            if (Instance != null && Instance != this) return;
            EnsureInitialized();
            TrySubscribeNoise();
            SubscribeCombatWitness();
            SubscribeDirectControl();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Zombera.Interiors.HouseRegistry.DoorChanged -= OnDoorChanged;
            UnsubscribeNoise();
            UnsubscribeCombatWitness();
            UnsubscribeDirectControl();
            if (Instance == this) Instance = null;
        }

        private void EnsureInitialized()
        {
            if (Tuning != null) return;

            Tuning = BuildTuning();
            Awareness = new AwarenessTable(_awarenessCapacity, Tuning);
            Witnesses = new WitnessLedger(_witnessCapacity);
            Random = new XorShiftPerceptionRandom(ResolveSeed());
            WorldSeed = unchecked((int)ResolveSeed());
            _lightSource = new DayNightPerceptionLightSource();
            _navMeshPath = new NavMeshPath();
            _sightHits = new RaycastHit[32];
            _portalHits = new RaycastHit[32];
            _soundHits = new RaycastHit[16];
            _sightBlockers = new PerceptionBlockerKind[32];
            _sightBlockerFactors = new float[32];
            _soundBlockers = new PerceptionBlockerKind[16];
            _soundBlockerFactors = new float[16];
            _navCornerBuffer = new Vector3[64];
            ResetGameClock();
            AllocateExtendedState();

            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void Update()
        {
            if (Tuning == null) return;

            if (!IsWorldState(CurrentGameState()))
            {
                if (_wasInWorld)
                {
                    _wasInWorld = false;
                    HandleWorldExit();
                }

                return;
            }

            _wasInWorld = true;
            TrySubscribeNoise();
            SubscribeCombatWitness();

            // One scaled clock, advanced before any other perception work. Time.deltaTime is 0 while paused,
            // so the clock stands still and every timer below it freezes with the simulation.
            var delta = Time.deltaTime;
            _gameClock.Advance(delta);
            if (Time.timeScale <= 0f) return;

            var now = GameTime;
            _noisePathBudget = _maxNoisePathsPerFrame;
            PrepareLightCache(now);
            CacheWeatherFrame();

            RefreshObservers(now);
            TickObservers(now);
            TickHumanObservers(now);
            TickSquadObservers(now);
            TickFootsteps(now);
            // Scaled time on purpose: a paused session must not train Stealth.
            TickStealthExperience(now, delta);
            // Choke takedowns resolve ~2.5 s after their Start event, on the same scaled clock.
            StealthActions.Tick(now);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Instance != null) return;

            var existing = FindFirstObjectByType<PerceptionService>();
            if (existing != null)
            {
                Instance = existing;
                return;
            }

            var host = new GameObject("[PerceptionService]");
            DontDestroyOnLoad(host);
            host.AddComponent<PerceptionService>();
            Debug.Log("[PerceptionService] installed one DontDestroyOnLoad host (ticks only in world states).");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsForDomainReload()
        {
            Instance = null;
        }

        // ── Public read API (other systems depend on these exact names) ────────────────────────────────

        /// <summary>Light at a position: hour curve + indoor damping + registered point lights.</summary>
        public float SampleLight01(Vector3 position)
        {
            if (Tuning == null) return 0.15f;

            var indoors = Zombera.Interiors.HouseRegistry.TryGetHouseAt(position, out _);
            var ambient = _lightSource != null
                ? _lightSource.Ambient01(position, indoors, Tuning)
                : LightModel.AmbientAt(12f, indoors, Tuning);

            var lights = _pointLightCount > 0
                ? new ReadOnlySpan<PointLight>(_pointLights, 0, _pointLightCount)
                : default;
            return LightModel.LightAt(ToPVec2(position), ambient, lights);
        }

        public AwarenessState StateOf(Unit observerOrZombie, Unit target)
        {
            if (observerOrZombie == null || target == null || Awareness == null) return AwarenessState.Unaware;
            return Awareness.StateOf(ObserverIdOf(observerOrZombie), TargetIdOf(target));
        }

        public float MaxAwarenessOf(Unit target)
        {
            if (target == null || Awareness == null) return 0f;
            return Awareness.MaxValueForTarget(TargetIdOf(target));
        }

        public AwarenessState WorstStateFor(Unit target)
        {
            if (target == null || Awareness == null) return AwarenessState.Unaware;
            return Awareness.WorstStateForTarget(TargetIdOf(target));
        }

        /// <summary>Last-known point for the pair. XZ is authoritative; Y uses the target's current height.</summary>
        public bool TryGetLastKnown(int observerId, Unit target, out Vector3 position)
        {
            position = Vector3.zero;
            if (target == null || Awareness == null) return false;
            if (!Awareness.TryGetLastKnown(observerId, TargetIdOf(target), out var known)) return false;

            position = new Vector3(known.X, target.transform.position.y, known.Z);
            return true;
        }

        public float VisibilityOf(int observerId, Unit target)
        {
            if (target == null || Awareness == null) return 0f;
            var index = Awareness.Find(observerId, TargetIdOf(target));
            return index < 0 ? 0f : Awareness.At(index).LastVisibility;
        }

        /// <summary>Observer id is the host GameObject's instance id, so a pooled zombie keeps one identity.</summary>
        public int ObserverIdOf(Component observer)
        {
            return observer == null ? 0 : observer.gameObject.GetInstanceID();
        }

        public void RemoveObserver(int observerId)
        {
            if (Awareness != null) Awareness.RemoveObserver(observerId);
            ReturnObserverTrack(observerId);
            _anonymousNoise.Remove(observerId);
        }

        // ── The seam the zombie AI consumes ───────────────────────────────────────────────────────────

        /// <summary>Most severe Suspicious/Searching pair with a last-known point, if any.</summary>
        public bool TryGetInvestigationPoint(Component observer, out Vector3 position)
        {
            position = Vector3.zero;
            if (observer == null || Awareness == null) return false;

            var observerId = ObserverIdOf(observer);
            var bestIndex = -1;
            var bestState = AwarenessState.Unaware;
            var bestValue = 0f;

            for (var i = 0; i < Awareness.Count; i++)
            {
                ref var pair = ref Awareness.At(i);
                if (pair.ObserverId != observerId) continue;
                if (pair.TargetId == AnonymousTargetId || !pair.HasLastKnown) continue;
                if (pair.State == AwarenessState.Unaware) continue;
                if (bestIndex >= 0 && !IsBetterInvestigation(pair.State, pair.Value, bestState, bestValue)) continue;

                bestIndex = i;
                bestState = pair.State;
                bestValue = pair.Value;
            }

            if (bestIndex < 0) return false;

            var known = Awareness.At(bestIndex).LastKnown;
            position = new Vector3(known.X, observer.transform.position.y, known.Z);
            return true;
        }

        /// <summary>Returns and forgets the last anonymous noise this observer heard (investigate exactly once).</summary>
        public bool TryConsumeAnonymousNoise(Component observer, out Vector3 position)
        {
            position = Vector3.zero;
            if (observer == null) return false;

            var observerId = ObserverIdOf(observer);
            if (!_anonymousNoise.TryGetValue(observerId, out var memory)) return false;

            _anonymousNoise.Remove(observerId);
            if (GameTime > memory.ExpiresAt) return false;

            position = memory.Position;
            return true;
        }

        /// <summary>Noise raised outside this assembly (e.g. a World-side traffic bridge).</summary>
        public void ReportExternalNoise(Vector3 position, NoiseKind kind, float radius = 0f)
        {
            if (Tuning == null || !IsWorldState(CurrentGameState())) return;

            var resolvedRadius = radius > 0f ? radius : NoiseModel.DefaultRadius(kind, Tuning);
            DispatchNoise(position, resolvedRadius, null);
        }

        // ── Internals shared with the partials ───────────────────────────────────────────────────────

        private static bool IsWorldState(GameState state)
        {
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }

        private static GameState CurrentGameState()
        {
            var gateway = GameManagerGateway.Instance;
            return gateway != null ? gateway.CurrentState : GameState.Booting;
        }

        private static bool IsBetterInvestigation(
            AwarenessState state,
            float value,
            AwarenessState bestState,
            float bestValue)
        {
            if (state != bestState) return state > bestState;
            return value > bestValue;
        }

        private static int TargetIdOf(Unit target)
        {
            return target == null ? 0 : target.gameObject.GetInstanceID();
        }

        private static PVec2 ToPVec2(Vector3 position)
        {
            return new PVec2(position.x, position.z);
        }

        private static float YawDegrees(Vector3 forward)
        {
            return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }

        private void HandleWorldExit()
        {
            ResetGameClock();
            Awareness?.Clear();
            Witnesses?.Clear();
            _anonymousNoise.Clear();
            _targetLightCache.Clear();
            ResetObserverTracks();
            _observers.Clear();
            _observerIds.Clear();
            _nextObserverRefreshAt = 0f;
            ClearColliderCaches();
            ResetHumanObserverState();
            ResetSquadObserverState();
            ResetStealthLights();
            StealthActions.ClearPending();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ClearColliderCaches();
        }

        private void ClearColliderCaches()
        {
            _colliderUnits.Clear();
            _colliderDoors.Clear();
            _colliderOccluders.Clear();
            _distinctColliderIds.Clear();
        }

        private PerceptionTuning BuildTuning()
        {
            var tuning = PerceptionTuning.CreateDefault();
            tuning.FocusedHalfAngle = _focusedHalfAngle;
            tuning.PeripheralHalfAngle = _peripheralHalfAngle;
            tuning.PeripheralFactor = _peripheralFactor;
            tuning.RiseRatePerSecond = _riseRatePerSecond;
            tuning.DecayGraceSeconds = _decayGraceSeconds;
            tuning.DecayPerSecond = _decayPerSecond;
            tuning.SuspiciousThreshold = _suspiciousThreshold;
            tuning.SearchingThreshold = _searchingThreshold;
            tuning.AlertedHoldSeconds = _alertedHoldSeconds;
            tuning.NoiseImpulseGain = _noiseImpulseGain;
            tuning.MinEffectiveVisibility = _minEffectiveVisibility;
            tuning.FootstepRadiusWalk = _footstepRadiusWalk;
            tuning.FootstepRadiusRun = _footstepRadiusRun;
            return tuning;
        }

        private uint ResolveSeed()
        {
            if (Zombera.World.ProceduralWorldSession.IsActive && Zombera.World.ProceduralWorldSession.WorldSeed != 0)
                return unchecked((uint)Zombera.World.ProceduralWorldSession.WorldSeed);

            if (WorldSeedFallback.RegisteredSeed != 0)
                return unchecked((uint)WorldSeedFallback.RegisteredSeed);

            return unchecked((uint)_perceptionSeed);
        }

        private void RaiseIfStateChanged(int observerId, int targetId, AwarenessState before)
        {
            var after = Awareness.StateOf(observerId, targetId);
            if (after != before) StateChanged?.Invoke(observerId, targetId, after);
        }

        private readonly struct NoiseMemory
        {
            public readonly Vector3 Position;
            public readonly float ExpiresAt;

            public NoiseMemory(Vector3 position, float expiresAt)
            {
                Position = position;
                ExpiresAt = expiresAt;
            }
        }
    }
}
