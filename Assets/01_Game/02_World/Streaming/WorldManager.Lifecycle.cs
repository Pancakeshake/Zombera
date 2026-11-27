#region

using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;
using Zombera.Debugging;
using Zombera.UI;
using Zombera.World.Simulation;

#endregion

// ReSharper disable InvertIf

namespace Zombera.World
{
    public partial class WorldManager
    {
        private void Awake()
        {
            RuntimeUiEventSystemUtility.EnsureInteractiveEventSystem();
            ResolveRuntimeReferencesIfNeeded(force: true);
            TrySuppressEasyBuildAutomaticPersistence();
            EnsureProceduralStreamingBridge();
            EnsureStreamedCityBuilderProvisioned();
            EnforceWorldSpawnedBuildingMode();
            SetSimulationActive(IsWorldSessionStateActive());
        }

        private void Start()
        {
            if (!initializeOnStart || !IsWorldSessionStateActive()) return;

            // When a GameManager exists it OWNS the order of session start: it applies the pending
            // WorldSessionRequest (seed + tier from the menu, or a loaded save's seed) and only THEN calls
            // InitializeWorld. Building here first would silently use this scene's serialized worldSeed instead, so
            // "New Game" would hand the player the authored world rather than the one they asked for. Self-initialize
            // only when there is no GameManager to drive it - the standalone/test-scene path.
            if (GameManager.Instance != null) return;

            InitializeWorld();
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded -= HandleSceneLoadedForBuildSuppression;
            SceneManager.sceneLoaded += HandleSceneLoadedForBuildSuppression;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= HandleSceneLoadedForBuildSuppression;
            ClearRegionalBoats();
            ClearRegionalBuses();
            ClearRegionalTrains();
        }

        private void Update()
        {
            if (IsSimulationActive && !IsWorldSessionStateActive())
                SetSimulationActive(false);

            if (!IsSimulationActive)
            {
                if (_regionalBoatServices != null)
                    ClearRegionalBoats();
                if (_regionalBusServices != null)
                    ClearRegionalBuses();
                if (_regionalTrainServices != null)
                    ClearRegionalTrains();
                return;
            }
            TickRegionalBoats();
            TickRegionalBuses();
            TickRegionalTrains();

            if (runValidationZombieSpawnFromWorldManager)
                TrySpawnValidationZombieNearPlayer();

            _chunkStreamingTickTimer += Time.deltaTime;
            _worldSimulationTimer += Time.deltaTime;

            if (_chunkStreamingTickTimer >= chunkStreamingTickInterval)
            {
                _chunkStreamingTickTimer = 0f;

                using (PerfTrace.Measure("World: RunChunkStreamingTick", this))
                {
                    RunChunkStreamingTick();
                }
            }

            if (_worldSimulationTimer >= worldSimulationInterval)
            {
                _worldSimulationTimer = 0f;

                // These two branches are the ONLY work Update does, and a gameplay profile showed
                // WorldManager.Update at 60.23 ms of SELF time in 76% of a frame while every tick it calls
                // measured <=1.1 ms - so a scope around each branch is what identifies which timer owns the
                // recurring hitch. (The tick's inner calls were already scoped and came back small; without
                // these two, the branch itself hides the cost.)
                using (PerfTrace.Measure("World: RunWorldSimulationTick", this))
                {
                    RunWorldSimulationTick();
                }
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= HandleSceneLoadedForBuildSuppression;
            IsSimulationActive = false;
            worldBuildingMaterializer?.DestroyAllViews();
            ProceduralWorldSession.Clear();
            StreamedWorldChunkState.Clear();
        }

        private void HandleSceneLoadedForBuildSuppression(Scene scene, LoadSceneMode mode)
        {
            _ = scene;
            _ = mode;
            _forceEasyBuildRuntimeRescan = true;
            _nextEasyBuildRuntimeRescanAt = 0f;
        }
    }
}
