using System;
using System.Collections;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Simulation;
using Random = UnityEngine.Random;

namespace Zombera.World
{
    public partial class WorldManager
    {
        /// <summary>Applies MainMenu New Game tier/seed before InitializeWorld.</summary>
        public void ApplySessionRequest(WorldSessionRequest request)
        {
            if (request.Seed != 0)
                worldSeed = request.Seed;
            _pendingMapSizeTier = request.Tier;
            _hasPendingSessionRequest = true;
            randomizeWorldSeedEachSession = false;
        }

        public void InitializeWorld()
        {
            if (_worldInitialized) return;

            if (!IsWorldSessionStateActive()) return;

            _worldInitialized = true;

            ResolveRuntimeReferencesIfNeeded(force: true);
            TrySuppressEasyBuildAutomaticPersistence();
            EnsureProceduralStreamingBridge();
            EnsureStreamedCityBuilderProvisioned();
            EnforceWorldSpawnedBuildingMode();

            TryResolvePlayerTransform();
            EnsureZombieManagerReady();

            if (runWorldGenerationPipeline && worldGenerationManager != null)
                worldGenerationManager.StartGeneration();

            IsSimulationActive = true;
            _chunkStreamingTickTimer = 0f;
            _worldSimulationTimer = worldSimulationInterval;
            _nextValidationZombieAttemptAt = 0f;
            _validationZombieAttemptFinished = false;

            var preserveStressSession = ProceduralWorldSession.IsSingleTileStressSession();
            if (!preserveStressSession)
            {
                StreamedWorldMetrics.ResetSession();
                StreamedWorldChunkState.Clear();
                chunkCache?.Clear();
            }

            var sessionSeed = unchecked((int)DateTime.UtcNow.Ticks);
            var backend = WorldGenerationBackend;
            var useFirstPartyBackend = backend is WorldBuilderService;

            var graphVersion = preserveStressSession
                ? ProceduralWorldSession.GraphVersion
                : string.Empty;

            if (useProceduralStreamingWorld)
            {
                if (_hasPendingSessionRequest)
                {
                    sessionSeed = worldSeed;
                    _hasPendingSessionRequest = false;
                }
                else
                {
                    sessionSeed = preserveStressSession
                        ? ProceduralWorldSession.WorldSeed
                        : randomizeWorldSeedEachSession
                            ? unchecked((int)DateTime.UtcNow.Ticks)
                            : worldSeed;
                }

                if (useFirstPartyBackend)
                    BeginFirstPartyProceduralSession(backend, sessionSeed);
                else
                    RefreshProceduralSession(sessionSeed, graphVersion);
            }
            else
            {
                ProceduralWorldSession.Clear();
            }

            ApplyOutbreakScheduleForSession(sessionSeed);

            if (!useProceduralStreamingWorld) mapSpawner?.SpawnPrototypeMap();

            lootSpawner?.PrimePrototypeLoot();
            worldSimulationManager?.InjectWorldEventSystem(worldEventSystem);
            worldSimulationManager?.InitializeSimulation(playerTransform);

            worldSimulationManager?.SetSimulationSeed(sessionSeed);

            if (useProceduralStreamingWorld && tileStreamBridge != null)
            {
                chunkLoader?.SetMapMagicTileStreamBridge(tileStreamBridge);
                streamedCityBuilder?.Configure(tileStreamBridge, streamedCityCatalog);
                if (streamedCityBuilder != null)
                    streamedCityBuilder.enabled = enableStreamedCityBuilder && streamedCityBuilder.HasAnyValidBuildingEntries;

                if (proceduralRoadSystem != null)
                {
                    proceduralRoadSystem.Configure(tileStreamBridge, roadGameplayService);
                    proceduralRoadSystem.enabled = true;
                }

                if (easyRoadsRoadBridge != null)
                {
                    easyRoadsRoadBridge.Configure(tileStreamBridge);
                    easyRoadsRoadBridge.enabled = enableEasyRoadsRoadBridge;
                }

                // RESOLVE BEFORE WIRING. ConfigureWorldTileStream is a when-non-null call, so a navmesh service
                // that is still unassigned here does not fail loudly - it is silently never given the tile stream,
                // and every later read of it (the bake queue, the readiness gate) sees an empty world. Resolving
                // against the bridge that was just picked also keeps this on the same catalog the rest of the
                // session uses when the scene carries more than one candidate service.
                if (HasMissingNavMeshTileService())
                    navMeshTileService = ResolveNavMeshTileServiceForBridge();

                if (navMeshTileService != null)
                    navMeshTileService.ConfigureWorldTileStream(tileStreamBridge, backend);

                EnsureWorldBuildingMaterializerConfigured();
            }

            var streamOrigin = playerTransform != null ? playerTransform.position : Vector3.zero;
            chunkLoader?.UpdateStreaming(streamOrigin, regionSystem, chunkGenerator, tileStreamBridge);
            Random.InitState(sessionSeed);
        }

        private void BeginFirstPartyProceduralSession(IWorldGenerationBackend backend, int sessionSeed)
        {
            var session = BuildBackendSession(backend, sessionSeed);
            var planFingerprint = _hasPendingSavedPlanFingerprint ? _pendingSavedPlanFingerprint : 0UL;
            ProceduralWorldSession.Begin(
                sessionSeed,
                ProceduralWorldSession.FirstPartyGraphVersion,
                session.Tier,
                session.TilesPerSide,
                0,
                0,
                session.ProfileVersion,
                planFingerprint);
            chunkGenerator?.SetWorldSeed(sessionSeed);
            worldSimulationManager?.SetSimulationSeed(sessionSeed);

            if (backend.TileStream != null)
                tileStreamBridge = backend.TileStream;

            var scope = BuildInitialPlayScope(backend, session);
            StartCoroutine(backend.InitializeSession(session, scope));
            _hasPendingSavedPlanFingerprint = false;
            _pendingSavedPlanFingerprint = 0UL;
            Random.InitState(sessionSeed);
        }

        /// <summary>
        ///     The tiles the session-start build covers, sized from the profile rather than from a constant.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     The radius used to be a <c>const int radius = 1</c> here, while
        ///     <see cref="WorldMapSizeSettings.InitialPlayAreaRadiusTiles"/> was read only by the profile FINGERPRINT -
        ///     so changing the setting changed the world's identity hash without changing a single tile that got built.
        ///     A setting that is hashed but not honoured is worse than no setting, because it looks like the knob works.
        ///     </para>
        ///     <para>
        ///     Clamped so a raised radius can never walk off the grid, and logged once per session WITH the resulting
        ///     tile count: the build cost is roughly quadratic in tiles, and this line is the only place the load budget
        ///     for the session is stated up front.
        ///     </para>
        /// </remarks>
        private static WorldBuildScope BuildInitialPlayScope(IWorldGenerationBackend backend, WorldMapSession session)
        {
            var tileSize = session.TileSizeMeters > 0f ? session.TileSizeMeters : 1000f;
            var tiles = Mathf.Max(1, session.TilesPerSide);
            var center = tiles / 2;

            var requestedRadius = ResolveInitialPlayAreaRadiusTiles(backend);
            var radius = Mathf.Clamp(requestedRadius, 0, (tiles - 1) / 2);
            if (radius != requestedRadius)
            {
                Debug.LogWarning(
                    "[WorldManager] InitialPlayAreaRadiusTiles=" + requestedRadius +
                    " does not fit a " + tiles + "-tile grid; clamped to " + radius + ".");
            }

            var min = Mathf.Max(0, center - radius);
            var max = Mathf.Min(tiles - 1, center + radius);
            var origin = session.WorldOriginXZ;
            var side = max - min + 1;
            var bounds = new Rect(
                origin.x + min * tileSize,
                origin.y + min * tileSize,
                side * tileSize,
                side * tileSize);

            Debug.Log(
                "[WorldManager] Initial play area: radius=" + radius + " tiles, " + side + "x" + side + " = " +
                side * side + " tile(s) of " + tiles + "x" + tiles + ", origin=(" + bounds.x + "," + bounds.y +
                ") size=" + bounds.width + "x" + bounds.height + ".");

            return WorldBuildScope.InitialPlayArea(bounds);
        }

        private static int ResolveInitialPlayAreaRadiusTiles(IWorldGenerationBackend backend)
        {
            var mapSize = (backend as WorldBuilderService)?.Profile?.MapSizeSettings;
            return mapSize != null ? mapSize.InitialPlayAreaRadiusTiles : 1;
        }

        private WorldMapSession BuildBackendSession(IWorldGenerationBackend backend, int sessionSeed)
        {
            var tier = _pendingMapSizeTier;
            if (backend is WorldBuilderService service && service.Profile != null)
            {
                var profile = service.Profile;
                var mapSize = profile.MapSizeSettings;
                if (mapSize != null)
                    return mapSize.CreateSession(tier, sessionSeed, profile.ProfileVersion);

                return WorldMapSession.CreateWithOceanRing(
                    tier,
                    sessionSeed,
                    profile.ProfileVersion,
                    Vector2.zero,
                    DefaultCoreTilesForTier(tier),
                    DefaultOceanRingTilesForTier(tier),
                    WorldMapSizeSettings.TileSizeMeters);
            }

            return WorldMapSession.CreateWithOceanRing(
                tier,
                sessionSeed,
                1,
                Vector2.zero,
                DefaultCoreTilesForTier(tier),
                DefaultOceanRingTilesForTier(tier),
                WorldMapSizeSettings.TileSizeMeters);
        }

        // Only the default tier is ever built, so these read as its size rather than switching. The tier parameter
        // stays in the signature because callers still pass and log it.
        private static int DefaultCoreTilesForTier(WorldMapSizeTier tier) => 10;

        private static int DefaultOceanRingTilesForTier(WorldMapSizeTier tier) => 3;

        private static bool IsWorldSessionStateActive()
        {
            var gm = GameManager.Instance;
            if (gm == null) return true;

            var state = gm.CurrentState;
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }

        public void SetSimulationActive(bool active)
        {
            if (active && !IsWorldSessionStateActive()) active = false;

            // A new session must re-resolve its references AND re-arm the character-simulation latch, because
            // both describe THIS world. SetSimulationActive(false) -> (true) brackets every session transition,
            // so this is the one place that reliably clears them.
            if (!active)
            {
                ClearRegionalBoats();
                ClearRegionalBuses();
                ClearRegionalTrains();
                _cachedPlayerSpawner = null;
                _characterSimulationReady = false;
            }

            IsSimulationActive = active;
            worldSimulationManager?.SetSimulationActive(active);

            if (chunkLoader != null) chunkLoader.enabled = active;

            if (lootSpawner != null) lootSpawner.enabled = active;
            if (worldEventSystem != null) worldEventSystem.enabled = active;

            if (tileStreamBridge != null)
                tileStreamBridge.enabled = active && useProceduralStreamingWorld;

            if (proceduralRoadSystem != null)
                proceduralRoadSystem.enabled = active && useProceduralStreamingWorld;

            if (navMeshTileService != null)
                navMeshTileService.enabled = active && useProceduralStreamingWorld;

            if (easyRoadsRoadBridge != null)
                easyRoadsRoadBridge.enabled = active && useProceduralStreamingWorld && enableEasyRoadsRoadBridge;

            if (streamedCityBuilder != null)
            {
                var shouldEnableStreamedCityBuilder = active
                                                      && useProceduralStreamingWorld
                                                      && enableStreamedCityBuilder
                                                      && streamedCityBuilder.HasAnyValidBuildingEntries;
                streamedCityBuilder.enabled = shouldEnableStreamedCityBuilder;
            }

            if (worldBuildingMaterializer != null)
            {
                worldBuildingMaterializer.enabled = active && useProceduralStreamingWorld;
                if (!worldBuildingMaterializer.enabled)
                    worldBuildingMaterializer.DestroyAllViews();
            }

            if (!active)
            {
                zombieManager?.Shutdown();

                _nextValidationZombieAttemptAt = 0f;
                _validationZombieAttemptFinished = false;
            }
        }
    }
}
