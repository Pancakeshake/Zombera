using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core.Simulation;
using Zombera.Debugging;
using Zombera.Environment;
using Zombera.Systems;
using Zombera.World.City;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     Materializes a small crowd of baked Humanoid civilians that walk the road network's
    ///     sidewalks around the player, thinning as the outbreak ramps.
    /// </summary>
    /// <remarks>
    ///     All per-tick crowd decisions live in the pure <see cref="CrowdSimulation" /> (the same source the
    ///     offline simulator runs). This component only pools prefabs and writes transforms and animator
    ///     parameters. MVP scope: no colliders, no NavMeshAgent and no panic/flee yet; the run gait exists
    ///     behind <see cref="CrowdSimulation.SetFleeing" /> for phase 2.
    ///     <para>
    ///     ADOPTION IS LAZY. <c>Awake</c> no longer loads the prefab catalog (a ~560 ms synchronous
    ///     <c>Resources.Load</c>): the catalog is loaded asynchronously the first time the budget is above
    ///     zero, the simulation is created only once both the graph and the catalog exist, and the frame
    ///     that adopts a worker-built graph never runs a spawn tick (that is where the first prefab
    ///     instantiation used to land). At full outbreak the budget is zero, so none of it happens at all.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/Civilian Crowd System")]
    [DisallowMultipleComponent]
    public sealed partial class CivilianCrowdSystem : MonoBehaviour
    {
        private const float DefaultSidewalkWidthMeters = 5f;
        private const float DefaultSidewalkLiftMeters = 0.12f;
        private const float MinimumIntervalSeconds = 0.05f;
        private const float SpawnSummaryDelaySeconds = 10f;
        private const float SpawnSummaryRepeatSeconds = 30f;

        [Header("Population")]
        [SerializeField] [Min(0)] private int _maxCivilians = 24;
        [SerializeField] [Min(0f)] private float _spawnMinDistanceMeters = 25f;
        [SerializeField] [Min(0f)] private float _spawnMaxDistanceMeters = 90f;
        [SerializeField] [Min(0f)] private float _despawnDistanceMeters = 120f;
        [SerializeField] [Min(0f)] private float _aboveTargetLeaveDistanceMeters = 70f;
        [SerializeField] [Min(0.05f)] private float _spawnIntervalSeconds = 0.4f;

        [Header("Walking")]
        [SerializeField] [Min(0.05f)] private float _walkSpeedMinMetersPerSecond = 1.2f;
        [SerializeField] [Min(0.05f)] private float _walkSpeedMaxMetersPerSecond = 1.5f;
        [SerializeField] [Min(0.05f)] private float _runSpeedMinMetersPerSecond = 3.0f;
        [SerializeField] [Min(0.05f)] private float _runSpeedMaxMetersPerSecond = 3.8f;
        [SerializeField] [Min(0.05f)] private float _accelerationSeconds = 0.5f;
        [SerializeField] [Min(0f)] private float _turnDegreesPerSecond = 140f;
        [SerializeField] [Range(0f, 1f)] private float _idlePauseChancePerSecond = 0.06f;
        [SerializeField] [Min(0f)] private float _idlePauseMinSeconds = 2f;
        [SerializeField] [Min(0f)] private float _idlePauseMaxSeconds = 6f;
        [SerializeField] [Min(0.05f)] private float _heightSampleIntervalSeconds = 0.25f;

        [Header("Sidewalk graph")]
        [SerializeField] [Min(1f)] private float _cornerLinkRadiusMeters = 10f;

        [Header("Holding")]
        [Tooltip("Most civilians NPC dialogue may hold at once; 0 disables holds.")]
        [SerializeField] [Min(0)] private int _maxHeld = 4;
        [Tooltip("Seconds a hold survives before it auto-releases back to sidewalk life.")]
        [SerializeField] [Min(1f)] private float _holdSafetyTimeoutSeconds = 120f;

        [Header("Adoption")]
        [Tooltip("Main-thread adoption/binding work admitted per frame, milliseconds. One whole step is always " +
                 "allowed; the budget bounds how many follow it in the same frame.")]
        [SerializeField] [Min(0.05f)] private float _adoptionBudgetMilliseconds = AdoptionBudget.DefaultMilliseconds;

        [Header("Content")]
        [SerializeField] private CivilianCrowdCatalog _catalog;
        [SerializeField] private bool _logSpawnActions;

        private readonly Dictionary<int, BoundCivilian> _bindings = new();
        private readonly Dictionary<GameObject, Queue<GameObject>> _pools = new();
        private readonly CityRoadSource _roadSource = new();
        private readonly AdoptionBudget _adoption = new();
        private readonly Zombera.Sim.FixedTickAccumulator _fixedTick = new(0.05f, 4);

        private Func<Vector2, float> _sampleGroundHeight;
        private SidewalkGraph _graph;
        private CrowdSimulation _simulation;
        private BackgroundGraphBuild<SidewalkGraph> _graphBuild;
        private int _sourceVersion = -1;
        private int _failedBuildVersion = int.MinValue;
        private CityRoadWaitReason _lastWaitReason = CityRoadWaitReason.Ready;
        private bool _started;
        private bool _loggedSpawnSummary;
        private float _nextSpawnSummaryAt;
        private Vector2 _graphMinXZ;
        private Vector2 _graphMaxXZ;
        private float _surfaceLiftMeters = DefaultSidewalkLiftMeters;
        private Transform _crowdRoot;
        private bool _initialized;
        private bool _catalogLoadStarted;
        private bool _loggedNoCatalog;
        private bool _loggedNoSidewalks;
        private int _simulationCreatedFrame = -1;

        /// <summary>
        ///     Public no-arg setup for the world provisoner: <c>FindOrCreateWorldComponent</c> adds
        ///     this component, then calls this. Idempotent, so AddComponent's Awake can call it too.
        /// </summary>
        public void Initialize()
        {
            if (_initialized) return;
            _initialized = true;

            using (PerfTrace.Measure("Crowd.Awake.CreateRoot", this, log: false))
            {
                _crowdRoot = new GameObject("Civilians").transform;
                _crowdRoot.SetParent(transform, false);
            }
        }

        private void Awake()
        {
            using (PerfTrace.Measure("Crowd.Awake", this, log: false)) Initialize();
        }

        private void Update()
        {
            if (!_initialized) Initialize();

            _adoption.BudgetMilliseconds = _adoptionBudgetMilliseconds;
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
        ///     One frame of the crowd. Adoption is split so each step is a named marker: publish the worker
        ///     result, adopt the graph, resolve the catalog asynchronously, create the simulation, and only
        ///     then tick and bind. The tick that would spawn the first body is deferred to the frame after
        ///     the simulation is created, so the adoption frame never instantiates a prefab.
        /// </summary>
        private void Tick()
        {
            if (!TryEnsureSidewalkGraph())
            {
                MaybeLogSpawnSummary();
                return;
            }

            var progress = ResolveCrowdProgress();
            var target = CivilianPopulation.ResolveTargetCount(MaxCivilians, _desiredCount, progress);

            // Zero budget and nothing alive: full outbreak. Do not load the catalog, do not create the
            // simulation, do not spawn. The graph stays adopted so a later budget starts at once.
            if (!CrowdAdoption.ShouldRunFirstTick(target) && _simulation == null)
            {
                MaybeLogSpawnSummary();
                return;
            }

            if (!EnsureCatalogReady())
            {
                MaybeLogSpawnSummary();
                return;
            }

            if (!EnsureSimulation())
            {
                MaybeLogSpawnSummary();
                return;
            }

            if (Time.frameCount == _simulationCreatedFrame)
            {
                MaybeLogSpawnSummary();
                return;
            }

            var focus = SimulationLod.FocusPosition;
            var focusXZ = new Vector2(focus.x, focus.z);
            using (PerfTrace.Measure("Crowd: simulation tick", this, log: false))
            {
                var steps = _fixedTick.ConsumeSteps(Time.deltaTime);
                for (var s = 0; s < steps; s++)
                    _simulation.Step(_fixedTick.StepSeconds, focusXZ, SimulationLod.HasFocus, progress);
                StepThreats();
            }

            using (PerfTrace.Measure("Crowd: bind instances", this, log: false))
            {
                ApplySimulation();
            }

            MaybeLogSpawnSummary();
        }

        /// <summary>
        ///     Outbreak progress for the crowd, read with a live clock. No clock means progress 0
        ///     (day one, crowd present), not the zombie gate's fail-open 1 (every civilian turned).
        /// </summary>
        private static float ResolveCrowdProgress()
        {
            var clock = DayNightController.Instance;
            var hasClock = clock != null;
            return CivilianPopulation.ResolveCrowdProgress(
                hasClock,
                hasClock ? clock.DayNumber : 1,
                hasClock ? clock.NormalizedTime : 0f,
                OutbreakGate.OutbreakStartDay,
                OutbreakGate.RampDays);
        }

        /// <summary>
        ///     Loads the prefab catalog off the critical path. The load is started only once the budget is
        ///     above zero (so a full outbreak never pays for it) and is polled, never blocked on.
        /// </summary>
        private bool EnsureCatalogReady()
        {
            if (_catalog != null) return _catalog.Count > 0;

            using (PerfTrace.Measure("Crowd: resolve catalog", this, log: false))
            {
                if (!_catalogLoadStarted)
                {
                    _catalogLoadStarted = true;
                    CivilianCrowdCatalog.BeginLoadFromResources();
                }

                if (!CivilianCrowdCatalog.TryTakeLoaded(out var catalog)) return false;
                _catalog = catalog;
            }

            if (_catalog != null && _catalog.Count > 0) return true;

            LogNoCatalogOnce();
            return false;
        }

        /// <summary>Creates the pure simulation once the graph and the catalog are both available.</summary>
        private bool EnsureSimulation()
        {
            if (_simulation != null) return true;
            if (_graph == null || _graph.PathCount == 0) return false;
            if (_catalog == null || _catalog.Count == 0) return false;

            var seed = System.Environment.TickCount ^ GetHashCode();
            using (PerfTrace.Measure("Crowd: adopt simulation", this, log: false))
            {
                _simulation = CrowdAdoption.CreateSimulation(_graph, BuildSimulationSettings(), seed,
                    _sampleGroundHeight);
                AdoptPopulationSeam(_simulation);
            }

            _simulationCreatedFrame = Time.frameCount;
            return _simulation != null;
        }

        /// <summary>
        ///     Resolves the shared road source and rebuilds the sidewalk graph only when its polyline
        ///     version changes. While waiting, the cost is the source's one float compare plus one enum
        ///     compare, and any reason change is logged once.
        /// </summary>
        private bool TryEnsureSidewalkGraph()
        {
            if (!_roadSource.TryGetPolylines(out var polylines, out var version))
            {
                LogWaitReasonOnce(_roadSource.WaitReason);
                return false;
            }

            if (_graph != null && version == _sourceVersion) return _graph.PathCount > 0;

            if (_graphBuild != null && _graphBuild.HasPendingResult)
            {
                SidewalkGraph built;
                int builtVersion;
                using (PerfTrace.Measure("Crowd: publish sidewalk graph", this, log: false))
                {
                    if (!_graphBuild.TryPublish(out built, out builtVersion))
                    {
                        LogWaitReasonOnce(CityRoadWaitReason.Building);
                        return false;
                    }
                }

                var buildMilliseconds = _graphBuild.BuildMilliseconds;
                var error = _graphBuild.Error;
                _graphBuild = null;

                if (error != null)
                {
                    _failedBuildVersion = builtVersion;
                    Debug.LogWarning($"[CivilianCrowdSystem] sidewalk graph build failed: {error.Message}.", this);
                    return false;
                }

                if (builtVersion == version)
                {
                    AdoptSidewalkGraph(built, version, buildMilliseconds);
                    return _graph != null && _graph.PathCount > 0;
                }

                // The source changed while the worker was building; drop it and build again.
            }

            if (_graphBuild != null && _graphBuild.IsRunning)
            {
                LogWaitReasonOnce(CityRoadWaitReason.Building);
                return false;
            }

            if (version == _failedBuildVersion)
            {
                LogWaitReasonOnce(CityRoadWaitReason.Building);
                return false;
            }

            // A hold is exempt from the graph-rebuild Reset, and this path drops the whole simulation, so
            // the rebuild waits: nothing is lost, and every hold auto-resumes within
            // HoldSafetyTimeoutSeconds even if it is never released explicitly.
            if (HeldCivilianCount > 0)
            {
                LogWaitReasonOnce(CityRoadWaitReason.Building);
                return _graph != null && _graph.PathCount > 0;
            }

            // Resolve the scene-owned settings HERE, on the main thread, and capture plain values for the
            // worker: the task must not touch the builder, its settings asset or SampleGroundHeight.
            var builder = _roadSource.Builder;
            var settings = builder != null ? builder.HubRoadNetworkSettings : null;
            var sidewalkWidth = settings != null
                ? CityMathBlockLayoutGenerator.ResolveCrowdSidewalkWidthMeters(settings)
                : DefaultSidewalkWidthMeters;
            _surfaceLiftMeters = settings != null ? settings.proceduralSidewalkLiftMeters : DefaultSidewalkLiftMeters;
            _sampleGroundHeight = builder != null ? builder.SampleGroundHeight : null;
            var cornerLinkRadius = _cornerLinkRadiusMeters;

            ReturnAllCivilians();
            // Reset raises the identified civilians' despawn callbacks before the simulation is dropped, so a
            // graph rebuild is a pool return to the population layer too (anonymous agents stay silent).
            _simulation?.Reset();
            _simulation = null;
            _graph = null;

            _graphBuild = new BackgroundGraphBuild<SidewalkGraph>(roads =>
                SidewalkGraphBuilder.Build(roads, sidewalkWidth, cornerLinkRadius));
            if (!_graphBuild.Start(polylines, version))
            {
                LogWaitReasonOnce(CityRoadWaitReason.Building);
                return false;
            }

            LogWaitReasonOnce(CityRoadWaitReason.Building);
            return false;
        }

        /// <summary>
        ///     Main-thread publication of the finished sidewalk build: the spawn index and corner links are
        ///     already inside the graph, so this only swaps references. The simulation is created later, when
        ///     the catalog is ready — creating it here with a zero prefab count would make it permanently
        ///     un-ready.
        /// </summary>
        private void AdoptSidewalkGraph(SidewalkGraph graph, int version, double buildMilliseconds)
        {
            using (PerfTrace.Measure("Crowd: adopt sidewalk graph", this, log: false))
            {
                _graph = graph;
                _sourceVersion = version;
                _graphMinXZ = _graph != null ? _graph.MinXZ : Vector2.zero;
                _graphMaxXZ = _graph != null ? _graph.MaxXZ : Vector2.zero;
            }

            if (_graph == null || _graph.PathCount == 0)
            {
                LogNoSidewalksOnce();
                return;
            }

            if (_started) return;

            _started = true;
            _nextSpawnSummaryAt = Time.unscaledTime + SpawnSummaryDelaySeconds;
            Debug.Log($"[CivilianCrowdSystem] started: paths={_graph.PathCount} links={_graph.LinkCount} " +
                      $"spawnPoints={_graph.SpawnIndex.PointCount} spawnCells={_graph.SpawnIndex.CellCount} " +
                      $"build={buildMilliseconds:F1} ms (off-thread).", this);
        }

        private CrowdSimulationSettings BuildSimulationSettings()
        {
            return new CrowdSimulationSettings
            {
                MaxCivilians = MaxCivilians,
                SpawnMinDistanceMeters = _spawnMinDistanceMeters,
                SpawnMaxDistanceMeters = _spawnMaxDistanceMeters,
                DespawnDistanceMeters = _despawnDistanceMeters,
                AboveTargetLeaveDistanceMeters = _aboveTargetLeaveDistanceMeters,
                SpawnIntervalSeconds = Mathf.Max(MinimumIntervalSeconds, _spawnIntervalSeconds),
                PrefabCount = _catalog != null ? _catalog.Count : 0,
                ResolveBodyId = _catalog != null ? (Func<string, int>)_catalog.IndexOfBodyId : null,
                MaxHeld = _maxHeld,
                HoldSafetyTimeoutSeconds = Mathf.Max(1f, _holdSafetyTimeoutSeconds),
                Walk = BuildWalkSettings()
            };
        }

        private CivilianWalkSettings BuildWalkSettings()
        {
            var speedMin = Mathf.Max(0.05f, _walkSpeedMinMetersPerSecond);
            var runMin = Mathf.Max(0.05f, _runSpeedMinMetersPerSecond);
            return new CivilianWalkSettings
            {
                SpeedMinMetersPerSecond = speedMin,
                SpeedMaxMetersPerSecond = Mathf.Max(speedMin, _walkSpeedMaxMetersPerSecond),
                RunSpeedMinMetersPerSecond = runMin,
                RunSpeedMaxMetersPerSecond = Mathf.Max(runMin, _runSpeedMaxMetersPerSecond),
                AccelerationSeconds = Mathf.Max(0.05f, _accelerationSeconds),
                IdlePauseChancePerSecond = Mathf.Clamp01(_idlePauseChancePerSecond),
                IdlePauseMinSeconds = Mathf.Max(0f, _idlePauseMinSeconds),
                IdlePauseMaxSeconds = Mathf.Max(_idlePauseMinSeconds, _idlePauseMaxSeconds),
                HeightSampleIntervalSeconds = Mathf.Max(MinimumIntervalSeconds, _heightSampleIntervalSeconds),
                SurfaceLiftMeters = _surfaceLiftMeters,
                TurnDegreesPerSecond = Mathf.Max(0f, _turnDegreesPerSecond)
            };
        }

        /// <summary>Logs the shared source's reason once per change, so a stuck system always names its blocker.</summary>
        private void LogWaitReasonOnce(CityRoadWaitReason reason)
        {
            if (reason == _lastWaitReason) return;

            _lastWaitReason = reason;
            Debug.Log($"[CivilianCrowdSystem] waiting: {reason}.", this);
        }

        /// <summary>
        ///     One spawn summary 10 s after the graph starts, then every 30 s while no civilian is
        ///     active. Every rejection reason is counted, so a crowd that never spawns names the step
        ///     that drops it instead of only reporting an empty list.
        /// </summary>
        private void MaybeLogSpawnSummary()
        {
            if (!_started) return;

            var now = Time.unscaledTime;
            if (now < _nextSpawnSummaryAt) return;
            if (_loggedSpawnSummary && _bindings.Count > 0) return;

            using (PerfTrace.Measure("Crowd: spawn summary", this, log: false))
            {
                _loggedSpawnSummary = true;
                _nextSpawnSummaryAt = now + SpawnSummaryRepeatSeconds;

                var clock = DayNightController.Instance;
                var focus = SimulationLod.FocusPosition;
                var rejections = _simulation != null ? _simulation.Rejections : default;
                var noCatalog = _catalog == null || _catalog.Count == 0 ? 1 : 0;
                Debug.Log(
                    $"[CivilianCrowdSystem] spawn: active={_bindings.Count} " +
                    $"target={(_simulation != null ? _simulation.TargetCount : 0)} cap={MaxCivilians} " +
                    $"attempts={rejections.Attempts} " +
                    $"rejected{{ring={rejections.Ring},height={rejections.Height}," +
                    $"noPrefab={rejections.NoPrefab},noTarget={rejections.NoTarget},noFocus={rejections.NoFocus}," +
                    $"noGraph={rejections.NoGraph},noCatalog={noCatalog}}}" +
                    $" graphBounds=({_graphMinXZ.x:F1},{_graphMinXZ.y:F1})-({_graphMaxXZ.x:F1},{_graphMaxXZ.y:F1})" +
                    $" focus=({focus.x:F1},{focus.z:F1}) progress={ResolveCrowdProgress():F2}" +
                    $" clock={(clock != null ? "yes" : "no")} paths={(_graph != null ? _graph.PathCount : 0)}" +
                    $" spawned={rejections.Spawned}.", this);
            }
        }

        private void LogNoCatalogOnce()
        {
            if (_loggedNoCatalog) return;
            _loggedNoCatalog = true;
            Debug.Log("[CivilianCrowdSystem] The crowd catalog is empty; no civilians will spawn.", this);
        }

        private void LogNoSidewalksOnce()
        {
            if (_loggedNoSidewalks) return;
            _loggedNoSidewalks = true;
            Debug.Log("[CivilianCrowdSystem] Road polylines produced no sidewalk paths.", this);
        }
    }
}
