using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Core.Simulation;
using Zombera.Debugging;
using Zombera.Systems;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     The car-traffic MVP: one <c>Update</c> advances up to <see cref="maxActiveCars" /> kinematic cars
    ///     along the city lane graph, streamed around <see cref="SimulationLod.FocusPosition" /> and thinned by
    ///     <c>OutbreakGate.OutbreakProgress</c> so day 1 is busy and full outbreak leaves an abandoned city.
    /// </summary>
    /// <remarks>
    ///     All per-tick decisions live in the pure <see cref="TrafficSimulation" /> (same source the offline
    ///     simulator runs). This component only resolves the road source/player, pools prefabs and writes
    ///     transforms, wheels and interpolated ground heights.
    ///     <para>MVP: NO colliders and NO physics. Cars are plain transforms.</para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/Traffic System")]
    [DisallowMultipleComponent]
    public sealed partial class TrafficSystem : MonoBehaviour
    {
        [Header("Budget")]
        [SerializeField, Min(0)] private int maxActiveCars = 40;

        [Tooltip("At most one car is spawned per this interval, so traffic fades in instead of popping in.")]
        [SerializeField, Min(0.05f)] private float spawnIntervalSeconds = 0.5f;

        [Header("Streaming ring (metres from the player focus)")]
        [SerializeField, Min(0f)] private float spawnRingInnerMeters = 60f;
        [SerializeField, Min(0f)] private float spawnRingOuterMeters = 160f;

        [Tooltip("Cars beyond this are returned early, but only while the budget is over target.")]
        [SerializeField, Min(0f)] private float despawnSoftRadiusMeters = 120f;

        [Tooltip("Cars beyond this always return to the pool, whatever the budget is doing.")]
        [SerializeField, Min(0f)] private float despawnHardRadiusMeters = 200f;

        [SerializeField, Min(1)] private int spawnAttemptsPerInterval = 24;

        [Header("Motion")]
        [SerializeField, Min(0.1f)] private float highwaySpeedMetersPerSecond = 13f;
        [SerializeField, Min(0.1f)] private float arterialSpeedMetersPerSecond = 11f;
        [SerializeField, Min(0.1f)] private float localSpeedMetersPerSecond = 8f;
        [SerializeField, Min(0.1f)] private float accelerationMetersPerSecondSquared = 3f;
        [SerializeField, Min(0.1f)] private float brakingMetersPerSecondSquared = 6f;
        [SerializeField, Min(0f)] private float minimumGapMeters = 8f;
        [SerializeField, Min(0f)] private float maximumConnectorGapMeters = 1.5f;

        [Tooltip("A lane end with no joinable graph successor may re-choose a lane that STARTS within this " +
                 "radius; the 1.5 m straight-continuation limit above still applies to ordinary joins.")]
        [SerializeField, Min(0f)] private float junctionJoinRadiusMeters = 6f;

        [SerializeField, Min(0f)] private float successorLookAheadMeters = 10f;
        [SerializeField, Min(1)] private int maximumLaneJoinsPerStep = 2;

        [Tooltip("Corner rounding half window in metres. The reported pose is the midpoint of the route " +
                 "sampled this far either side of the car; arc-length physics is unchanged. 0 turns it off.")]
        [SerializeField, Min(0f)] private float _cornerRoundingHalfWindowMeters = 5f;

        [Tooltip("Heading rate the rounded pose may turn at, degrees per second. Cars brake for the sharpest " +
                 "turn ahead at v = rate * 2w / angle (floor 2 m/s). 0 turns it off.")]
        [SerializeField, Min(0f)] private float _maxHeadingRateDegreesPerSecond = 30f;

        [Tooltip("Hard ceiling on the reported tangent, degrees per second. Clamped against the last reported " +
                 "tangent; physics and position are untouched. 0 turns it off.")]
        [SerializeField, Min(0f)] private float _maxPoseYawRateDegreesPerSecond = 90f;
        [SerializeField, Min(0f)] private float junctionReservationTimeoutSeconds = 6f;
        [SerializeField, Min(0f)] private float junctionExitClearanceMeters = 6f;
        [SerializeField] private bool leftHandTraffic = true;

        [Header("People in the road (squad, civilians, player)")]
        [Tooltip("Half width of the route corridor that counts as a person in the way. 0 keeps the old " +
                 "straight player box only.")]
        [SerializeField, Min(0f)] private float _peopleCorridorHalfWidthMeters = 1.5f;

        [Tooltip("Extra metres searched beyond the braking distance, so a stop is seen before it is needed. " +
                 "Never less than the 4.75 m stop offset.")]
        [SerializeField, Min(0f)] private float _peopleAheadMarginMeters = 5f;

        [Tooltip("Gap kept between the stop point and a person.")]
        [SerializeField, Min(0f)] private float _peopleStopMarginMeters = 3f;

        [Tooltip("How far ahead a moving person's velocity is extrapolated for the corridor test.")]
        [SerializeField, Min(0f)] private float _peoplePredictionSeconds = 1.5f;

        [Tooltip("Seconds the car stays stopped after the last person clears, so a block cannot flicker.")]
        [SerializeField, Min(0f)] private float _peopleResumeDelaySeconds = 0.5f;

        [Header("Player and height")]
        [SerializeField, Min(0f)] private float playerStopDistanceMeters = 7f;
        [SerializeField, Min(0f)] private float playerCorridorHalfWidthMeters = 2f;
        [SerializeField, Min(0.05f)] private float heightSampleIntervalSeconds = 0.25f;

        [Tooltip("Exponential time constant for the body height and contact-plane tilt; ~0.15 s reads a " +
                 "0.25 s height sample as a lean instead of a jump.")]
        [SerializeField, Min(0.01f)] private float heightSmoothingSeconds =
            TrafficCarGrounding.DefaultSmoothingSeconds;

        [Header("Visual")]
        [Tooltip("Yaw added after the car is aligned to the lane tangent, for a model whose nose is not +Z.")]
        [SerializeField] private float modelYawOffsetDegrees;

        [Header("Adoption")]
        [Tooltip("Main-thread adoption/binding work admitted per frame, milliseconds. One whole step is always " +
                 "allowed; the budget bounds how many follow it in the same frame.")]
        [SerializeField] [Min(0.05f)] private float adoptionBudgetMilliseconds = AdoptionBudget.DefaultMilliseconds;

        [Header("Directed cars (police / armed response)")]
        [Tooltip("Directed cars the service may hold at once; these are extra to the ambient car budget.")]
        [SerializeField, Min(0)] private int maxDirectedCars = 4;

        [Tooltip("A directed car spawns at least this far from the focus/player.")]
        [SerializeField, Min(0f)] private float directedSpawnMinDistanceMeters = 120f;

        [Tooltip("Outer edge of the directed spawn band, clamped above the minimum.")]
        [SerializeField, Min(0f)] private float directedSpawnMaxDistanceMeters = 200f;

        [Tooltip("Lateral offset from the lane centreline to the kerb parking point.")]
        [SerializeField, Min(0f)] private float curbOffsetMeters = 2.5f;

        [Tooltip("Directed cars park this far from either end of the goal lane, keeping the stop clear of " +
                 "the junction instead of parking in the middle of it.")]
        [SerializeField, Min(0f)] private float _directedJunctionClearanceMeters = 8f;

        [Tooltip("Body tint for a Police directed car (Sedan prefab stand-in).")]
        [SerializeField] private Color policeBodyTint = new(0.07f, 0.11f, 0.28f, 1f);

        [Tooltip("Body tint for an ArmedResponse directed car (Sedan prefab stand-in).")]
        [SerializeField] private Color armedResponseBodyTint = new(0.18f, 0.19f, 0.2f, 1f);

        private const float SpawnSummaryDelaySeconds = 10f;

        private readonly List<TrafficCarAgent> _cars = new(16);
        private readonly Dictionary<int, TrafficCarAgent> _carsById = new(16);
        private readonly List<TrafficSpawnEvent> _pendingSpawns = new(4);
        private readonly CityRoadSource _roadSource = new();
        private readonly AdoptionBudget _adoption = new();
        private readonly Zombera.Sim.FixedTickAccumulator _fixedTick = new(0.05f, 4);

        private TrafficCarPool _pool;
        private TrafficSimulation _simulation;
        private int? _desiredCount;
        private TrafficLaneGraph _graph;
        private IReadOnlyList<RoadPolyline> _polylines;
        private int _graphVersion = -1;
        private int _adoptFrame = -1;
        private CityRoadWaitReason _lastWaitReason = CityRoadWaitReason.Ready;
        private GameObject[] _prefabs = System.Array.Empty<GameObject>();
        private bool _initialized;
        private bool _loggedMissingConfig;
        private bool _loggedNoLanes;
        private bool _started;
        private bool _loggedSpawnSummary;
        private float _readySince;
        private Vector3 _focus;
        private PlayerSpawner _playerSpawner;
        private Transform _playerTransform;
        private float _nextPlayerSearchTime;

        /// <summary>Active car count, for diagnostics and a future HUD.</summary>
        public int ActiveCarCount => _cars.Count;

        /// <summary>
        ///     The serialized ambient-car cap (40 by default). Population reads this instead of mirroring
        ///     a constant when it maps district density to <see cref="DesiredCount" />, so a scene or
        ///     prefab override of the field can never disagree with the budget request.
        /// </summary>
        public int MaxActiveCars => maxActiveCars;

        /// <summary>The lane graph currently driven, or null before the Roads stage is ready.</summary>
        public TrafficLaneGraph Graph => _graph;

        /// <summary>The pure simulation driving the pool, or null before the lane graph exists.</summary>
        public TrafficSimulation Simulation => _simulation;

        /// <summary>
        ///     Optional exact car budget, forwarded to <see cref="TrafficSimulation.DesiredCount" />. Null
        ///     keeps the outbreak budget; the value is clamped to the cap (see
        ///     <see cref="MaxActiveCars" />, 40 by default). Safe to set before the simulation exists; it is
        ///     applied when the graph is adopted.
        /// </summary>
        public int? DesiredCount
        {
            get => _desiredCount;
            set
            {
                _desiredCount = value;
                if (_simulation != null) _simulation.DesiredCount = value;
            }
        }

        /// <summary>
        ///     No-arg runtime setup, safe to call more than once. The architect can create this component with
        ///     <c>FindOrCreateWorldComponent&lt;TrafficSystem&gt;</c>; <c>Awake</c> calls it, and a caller that
        ///     adds the component before the world exists can call it again once the scene is up.
        /// </summary>
        public void Initialize()
        {
            if (_initialized) return;
            _initialized = true;

            var carsRoot = new GameObject("TrafficCars");
            carsRoot.transform.SetParent(transform, false);
            _pool = new TrafficCarPool(carsRoot.transform);

            LoadCarPrefabs();
        }

        private void Awake()
        {
            using (PerfTrace.Measure("Traffic.Awake", this, log: false)) Initialize();
        }

        private void OnDestroy()
        {
            ReleaseAllWheelDust();
            _pool?.DestroyAll();
        }

        private void Update()
        {
            _adoption.BudgetMilliseconds = adoptionBudgetMilliseconds;
            _adoption.BeginFrame();
            try
            {
                Tick();
            }
            finally
            {
                _adoption.EndFrame();
            }
        }

        /// <summary>
        ///     One frame of traffic. The graph adoption is O(1) (the worker built the spawn index), the frame
        ///     that adopts it never runs a spawn tick, and at a zero budget (full outbreak) nothing is
        ///     instantiated because the simulation never spawns.
        /// </summary>
        private void Tick()
        {
            // Readiness (including "not in GameState.Playing") is the shared road source's decision, so the
            // world/state gating is owned in one place instead of being duplicated here.
            if (!TryEnsureGraph()) return;
            if (_simulation == null) return;
            if (!SimulationLod.HasFocus) return;

            // Deferred first tick: adoption already happened this frame, so no spawn/instantiate lands on
            // the frame that also published a finished worker build.
            if (Time.frameCount == _adoptFrame) return;

            _focus = SimulationLod.FocusPosition;
            var deltaTime = Time.deltaTime;
            RefreshPlayerTransform();
            var hasPlayer = _playerTransform != null && !IsPlayerSeated();
            var playerPosition = hasPlayer ? _playerTransform.position : Vector3.zero;
            FillTrafficPeople();

            using (PerfTrace.Measure("Traffic: simulation tick", this, log: false))
            {
                var steps = _fixedTick.ConsumeSteps(deltaTime);
                var outbreakProgress = OutbreakGate.OutbreakProgress;
                for (var s = 0; s < steps; s++)
                    _simulation.Step(_fixedTick.StepSeconds, _focus, hasPlayer, playerPosition, outbreakProgress);
            }

            RaiseDirectedEvents();

            using (PerfTrace.Measure("Traffic: bind instances", this, log: false))
            {
                ApplySimulation(deltaTime);
            }

            MaybeLogSpawnSummary();
        }

        /// <summary>One line after the first 10 s of running traffic, so a live run shows the outcome.</summary>
        private void MaybeLogSpawnSummary()
        {
            if (_loggedSpawnSummary || !_started || _simulation == null) return;
            if (Time.unscaledTime - _readySince < SpawnSummaryDelaySeconds) return;

            _loggedSpawnSummary = true;
            Debug.Log($"[TrafficSystem] after 10 s: active={_cars.Count} " +
                      $"target={_simulation.TargetCount} cap={maxActiveCars} " +
                      $"spawned={_simulation.SpawnedTotal} returned={_simulation.ReturnedTotal} " +
                      $"rejections{{{_simulation.Rejections.ToSummary()}}}.", this);
        }

        private TrafficSimulationSettings BuildSimulationSettings()
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = maxActiveCars,
                SpawnIntervalSeconds = spawnIntervalSeconds,
                SpawnRingInnerMeters = spawnRingInnerMeters,
                SpawnRingOuterMeters = spawnRingOuterMeters,
                DespawnSoftRadiusMeters = despawnSoftRadiusMeters,
                DespawnHardRadiusMeters = despawnHardRadiusMeters,
                SpawnAttemptsPerInterval = spawnAttemptsPerInterval,
                // The ambient range is the parked-car list ONLY. The police prefab is appended after it
                // (_policePrefabIndex >= _ambientPrefabCount), so the sim's _rng.Next(PrefabCount) cannot
                // ever pick it; directed cars resolve their own index in BindCar.
                PrefabCount = _ambientPrefabCount,
                MaxDirectedCars = maxDirectedCars,
                DirectedSpawnMinDistanceMeters = directedSpawnMinDistanceMeters,
                DirectedSpawnMaxDistanceMeters = directedSpawnMaxDistanceMeters,
                CurbOffsetMeters = curbOffsetMeters,
                JunctionClearanceMeters = _directedJunctionClearanceMeters,
                LeftHandTraffic = leftHandTraffic,
                Motion = new TrafficMotionSettings
                {
                    HighwaySpeedMetersPerSecond = highwaySpeedMetersPerSecond,
                    ArterialSpeedMetersPerSecond = arterialSpeedMetersPerSecond,
                    LocalSpeedMetersPerSecond = localSpeedMetersPerSecond,
                    AccelerationMetersPerSecondSquared = accelerationMetersPerSecondSquared,
                    BrakingMetersPerSecondSquared = brakingMetersPerSecondSquared,
                    MinimumGapMeters = minimumGapMeters,
                    MaximumConnectorGapMeters = maximumConnectorGapMeters,
                    JunctionJoinRadiusMeters = junctionJoinRadiusMeters,
                    PlayerStopDistanceMeters = playerStopDistanceMeters,
                    PlayerCorridorHalfWidthMeters = playerCorridorHalfWidthMeters,
                    PeopleCorridorHalfWidthMeters = _peopleCorridorHalfWidthMeters,
                    PeopleAheadMarginMeters = _peopleAheadMarginMeters,
                    PeopleStopMarginMeters = _peopleStopMarginMeters,
                    PeoplePredictionSeconds = _peoplePredictionSeconds,
                    PeopleResumeDelaySeconds = _peopleResumeDelaySeconds,
                    JunctionReservationTimeoutSeconds = junctionReservationTimeoutSeconds,
                    JunctionExitClearanceMeters = junctionExitClearanceMeters,
                    SuccessorLookAheadMeters = successorLookAheadMeters,
                    MaximumLaneJoinsPerStep = maximumLaneJoinsPerStep,
                    CornerRoundingHalfWindowMeters = _cornerRoundingHalfWindowMeters,
                    MaxHeadingRateDegreesPerSecond = _maxHeadingRateDegreesPerSecond,
                    MaxPoseYawRateDegreesPerSecond = _maxPoseYawRateDegreesPerSecond
                }
            };
        }

        /// <summary>World rotation for a lane tangent, including the model's yaw correction.</summary>
        private Quaternion RotationFor(Vector3 tangent)
        {
            var forward = new Vector3(tangent.x, 0f, tangent.z);
            if (forward.sqrMagnitude < 0.000001f) forward = Vector3.forward;
            var facing = Quaternion.LookRotation(forward.normalized, Vector3.up);
            return modelYawOffsetDegrees == 0f
                ? facing
                : facing * Quaternion.Euler(0f, modelYawOffsetDegrees, 0f);
        }

        /// <summary>Ground height at a world position, from the same sampler the parked cars were placed with.</summary>
        private float SampleHeight(Vector3 position)
        {
            var builder = _roadSource.Builder;
            if (builder == null) return position.y;
            return builder.SampleGroundHeight(new Vector2(position.x, position.z));
        }
    }
}
