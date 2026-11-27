#region

using UnityEngine;
using Zombera.World.Regions;

#endregion

namespace Zombera.World.Simulation
{
    /// <summary>
    ///     Central distant-world simulation coordinator.
    ///     Responsibilities:
    ///     - run periodic world simulation ticks
    ///     - update region simulation layers by distance
    ///     - drive abstract horde/survivor simulation
    ///     - trigger dynamic world events through world systems
    /// </summary>
    public sealed class WorldSimulationManager : MonoBehaviour
    {
        [Header("Core References")] [SerializeField]
        private Transform playerTransform;

        [SerializeField] private RegionManager regionManager;
        [SerializeField] private HordeManager hordeManager;
        [SerializeField] private SurvivorManager survivorManager;
        [SerializeField] private WorldEventSystem worldEventSystem;
        [SerializeField] private WorldStateSimulationBridge worldStateSimulationBridge;

        [Header("Simulation Layers")] [SerializeField]
        private float fullSimulationRange = 80f;

        [SerializeField] private float reducedSimulationRange = 250f;

        [Header("Simulation Tick")] [SerializeField]
        private float simulationTickInterval = 10f;

        [SerializeField] private bool simulationActive = true;

        [Header("Events")] [SerializeField] [Range(0f, 1f)]
        private float worldEventChancePerTick = 0.25f;

        [Header("Debug")] [SerializeField] private bool logSimulationEvents;

        [SerializeField] private bool visualizeLayerRanges = true;

        [Header("Determinism & Budget")] [SerializeField]
        private int simulationSeed = 54321;

        [SerializeField] [Min(1)] private int maxRegionsTickedPerFrame = 4;

        private float _simulationTimer;

        /// <summary>Latched "hordes and survivor groups have been seeded against the anchored grid".</summary>
        private bool _abstractSimulationSeeded;

        // ReSharper disable once UnusedMember.Global
        public bool SimulationActive => simulationActive;
        // ReSharper disable once UnusedMember.Global
        public float FullSimulationRange => fullSimulationRange;
        // ReSharper disable once UnusedMember.Global
        public float ReducedSimulationRange => reducedSimulationRange;
        // ReSharper disable once UnusedMember.Global
        public float SimulationTickInterval => simulationTickInterval;

        // ReSharper disable once UnusedMember.Global
        public int SimulationSeed => simulationSeed;
        // ReSharper disable once UnusedMember.Global
        public int MaxRegionsTickedPerFrame => maxRegionsTickedPerFrame;

        private void OnDrawGizmosSelected()
        {
            if (!visualizeLayerRanges || playerTransform == null) return;

            Gizmos.color = new Color(0.2f, 1f, 0.2f, 0.85f);
            Gizmos.DrawWireSphere(playerTransform.position, fullSimulationRange);

            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.85f);
            Gizmos.DrawWireSphere(playerTransform.position, reducedSimulationRange);
        }

        public void InjectWorldEventSystem(WorldEventSystem eventSystem)
        {
            if (eventSystem != null) worldEventSystem = eventSystem;
        }

        /// <summary>
        ///     Binds the region/civilian simulation owners this manager drives.
        /// </summary>
        /// <remarks>
        ///     WHY THESE EXIST. Every hop in <see cref="TickSimulation" /> is null-conditional, so an unbound
        ///     reference is a silent no-op - no region materialisation, no abstract simulation, no error and no
        ///     log. The fields are private <c>[SerializeField]</c> values, and <c>SerializedObject</c> is
        ///     editor-only, so the runtime provisioner that creates this component has no way to fill them without
        ///     an entry point. They mirror <see cref="InjectWorldEventSystem" />: small, symmetrical, idempotent,
        ///     and they log once per successful bind.
        /// </remarks>
        public void BindRegionManager(RegionManager manager)
        {
            if (TryBind(manager, ref regionManager)) LogBound("region manager");
        }

        public void BindSurvivorManager(SurvivorManager manager)
        {
            if (TryBind(manager, ref survivorManager)) LogBound("survivor manager");
        }

        public void BindHordeManager(HordeManager manager)
        {
            if (TryBind(manager, ref hordeManager)) LogBound("horde manager");
        }

        /// <summary>True only when the field actually changed, so a repeat bind logs nothing.</summary>
        private static bool TryBind<T>(T value, ref T field) where T : UnityEngine.Object
        {
            if (value == null) return false;

            // ReferenceEquals, not ==, so a destroyed (fake-null) field is rebound rather than adopted.
            if (ReferenceEquals(field, value)) return false;

            field = value;
            return true;
        }

        private void LogBound(string label)
        {
            Debug.Log($"[WorldSimulationManager] Bound {label}.", this);
        }

        public void InitializeSimulation(Transform trackedPlayer = null)
        {
            if (trackedPlayer != null) playerTransform = trackedPlayer;

            _simulationTimer = 0f;
            regionManager?.InitializeRegions();
            SynchronizeWorldStateSimulation();
            LogEvent("World simulation initialized.");
        }

        public void SetSimulationActive(bool active)
        {
            simulationActive = active;
        }

        public void RefreshSimulationLayers(Vector3 playerPosition)
        {
            // ORDER MATTERS HERE, AND IT IS THE REASON THIS METHOD EXISTS IN THIS SHAPE.
            //
            // 1. ANCHOR the grid first: the layer predicate is a distance to a region CENTRE, so it is meaningless
            //    until the grid covers the player.
            // 2. SEED the abstract simulation next, against that grid. Region conversion reads
            //    region.zombiePopulation and region.survivorGroups, and those do not exist until SurvivorManager /
            //    HordeManager have seeded. This refresh runs on the chunk-streaming tick (0.25 s) and therefore
            //    reaches materialisation BEFORE the first simulation tick (10 s) would ever seed anything - measured
            //    in run 20261017-145749, where the Full and Reduced regions materialised 115 zombies from the bare
            //    grid seed and ZERO survivors, because no survivor group existed yet and
            //    RegionManager.EnsureRuntimeEntities latches RuntimeMaterialized on its first pass and never revisits
            //    it. That is a conversion of state that had not been produced yet; seeding first is what makes the
            //    conversion read real data.
            // 3. CONVERT last.
            regionManager?.AnchorRegionGrid(playerPosition);
            EnsureAbstractSimulationSeeded();

            var cap = Mathf.Max(1, maxRegionsTickedPerFrame);
            regionManager?.RefreshRegionLayers(playerPosition, fullSimulationRange, reducedSimulationRange, cap);
        }

        /// <summary>
        ///     Seeds hordes and survivor groups from the region list ONCE, before any region can be materialised.
        /// </summary>
        /// <remarks>
        ///     The managers guard themselves with a <c>_seeded</c> flag, so this is the same seeding their own
        ///     simulation ticks would do - it only brings it forward. Idempotent and allocation-free after the first
        ///     call: a single bool read per refresh. It waits for a non-empty region list, because seeding against
        ///     no regions would latch the guard shut on nothing (the grid is built by the anchor, which runs
        ///     immediately before this).
        /// </remarks>
        private void EnsureAbstractSimulationSeeded()
        {
            if (_abstractSimulationSeeded || regionManager == null) return;

            var regions = regionManager.Regions;

            if (regions.Count == 0) return;

            _abstractSimulationSeeded = true;

            hordeManager?.EnsureSeededForRegions(regions);
            survivorManager?.EnsureSeededForRegions(regions);

            // The third projection, and the one that is easiest to forget: a region's zombiePopulation and
            // dangerLevel are computed by RegionManager FROM the managers, not by them, and normally only at the end
            // of a simulation tick. Without this the conversion below still reads the grid's random 8-35 seed.
            regionManager.UpdateRegionStatsFromSimulation(hordeManager, survivorManager);
        }

        public void TickSimulation(float deltaTime, Vector3 playerPosition)
        {
            if (!simulationActive) return;

            _simulationTimer += Mathf.Max(0f, deltaTime);

            if (_simulationTimer < simulationTickInterval) return;

            _simulationTimer = 0f;

            SynchronizeWorldStateSimulation();
            RefreshSimulationLayers(playerPosition);
            hordeManager?.SimulateHordes(simulationTickInterval, regionManager != null ? regionManager.Regions : null,
                survivorManager, logSimulationEvents);
            survivorManager?.SimulateSurvivorGroups(simulationTickInterval,
                regionManager != null ? regionManager.Regions : null, logSimulationEvents);
            regionManager?.UpdateRegionStatsFromSimulation(hordeManager, survivorManager);

            if (worldEventSystem != null && Random.value <= worldEventChancePerTick)
                worldEventSystem.TriggerRandomEvent(playerPosition);

            LogEvent($"Simulation tick complete at player position {playerPosition}.");
        }

        public void SetSimulationSeed(int seed)
        {
            simulationSeed = seed;
            Random.InitState(seed);
        }

        // ReSharper disable once UnusedMember.Global
        public void ForceSimulationTick(Vector3 playerPosition, float overrideDelta = -1f)
        {
            var delta = overrideDelta > 0f ? overrideDelta : simulationTickInterval;
            _simulationTimer = simulationTickInterval;
            TickSimulation(delta, playerPosition);
        }

        private void LogEvent(string message)
        {
            if (!logSimulationEvents) return;

            Debug.Log($"[WorldSimulationManager] {message}", this);
        }

        private void SynchronizeWorldStateSimulation()
        {
            EnsureWorldStateSimulationBridge();
            if (worldStateSimulationBridge == null)
                return;
            worldStateSimulationBridge.SetRegionalSurvivors(survivorManager);
            _ = worldStateSimulationBridge.SynchronizeToDayNight();
        }

        private void EnsureWorldStateSimulationBridge()
        {
            if (worldStateSimulationBridge != null)
                return;

            if (!TryGetComponent(out worldStateSimulationBridge))
                worldStateSimulationBridge = gameObject.AddComponent<WorldStateSimulationBridge>();
        }
    }
}
