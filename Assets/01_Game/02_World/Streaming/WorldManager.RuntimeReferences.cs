using UnityEngine;
using Zombera.Characters.Work;
using Zombera.Core;
using Zombera.Factions;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.State;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World
{
    public partial class WorldManager
    {
        private void ResolveRuntimeReferences()
        {
            chunkLoader = ResolveReference(chunkLoader);
            chunkGenerator = ResolveReference(chunkGenerator);
            chunkCache = ResolveReference(chunkCache);
            regionSystem = ResolveReference(regionSystem);
            mapStateService = ResolveReference(mapStateService);
            mapSpawner = ResolveReference(mapSpawner);
            lootSpawner = ResolveReference(lootSpawner);
            worldEventSystem = ResolveReference(worldEventSystem);
            worldSimulationManager = ResolveReference(worldSimulationManager);
            tileStreamBridge = ResolveReference(tileStreamBridge);
            streamedCityBuilder = ResolveReference(streamedCityBuilder);
            roadNetworkSystem = ResolveReference(roadNetworkSystem);
            easyRoadsRoadBridge = ResolveReference(easyRoadsRoadBridge);
            proceduralRoadSystem = ResolveReference(proceduralRoadSystem);
            roadGameplayService = ResolveReference(roadGameplayService);
            worldBuildingMaterializer = ResolveReference(worldBuildingMaterializer);
            zombieManager = ResolveReference(zombieManager);
            if (streamedCityCatalog == null)
            {
                // [AB F1]
                if (LoadFlowAb.IsOn("F1"))
                    streamedCityCatalog = StreamedCityCatalogPreloader.TryTakeCompleted();
                // [/AB F1]

                if (streamedCityCatalog == null)
                    streamedCityCatalog = Resources.Load<StreamedCityCatalog>(DefaultStreamedCityCatalogResourcesPath);
            }

            EnsureUnifiedRoadGameplayStackProvisioned();
            EnsureProceduralStreamingBridge();
            EnsureProceduralRoadSystemProvisioned();
            EnsureStreamedCityBuilderProvisioned();
            EnsureWorldBuildingMaterializerConfigured();
            EnsureWorldTileContentStreamer();

            // CLOSES A CIRCULAR DEPENDENCY. ResolveSpawnDependencyReferences is the ONLY thing that assigns
            // navMeshTileService, and it was reachable only from IsCharacterSpawnDependencyStageReady - while
            // HasMissingRuntimeReferences() REQUIRES navMeshTileService to be bound. So this method, which exists
            // to fix missing references, could never satisfy the predicate that asked it to run: the retry loop
            // was unsatisfiable by construction. Measured 2026-10-17: the scene held TWO enabled
            // StreamingNavMeshTileService components and the field stayed NULL for the whole session, logging
            // "still missing navMeshTileService" every 2 s. It must run AFTER the bridge above, because the
            // preferred instance is the one collocated with tileStreamBridge.
            ResolveSpawnDependencyReferences();

            EnsureMapStateServiceProvisioned();
            EnsureMapMarkerManagerProvisioned();
            EnsureWorkManagerProvisioned();
            EnsureFactionManagerProvisioned();
        }

        private void EnsureFactionManagerProvisioned()
        {
            var factionManager = ResolveReference(GetComponent<FactionManager>());
            if (factionManager == null) factionManager = ResolveReference(FindFirstObjectByType<FactionManager>());

            if (factionManager == null && IsWorldSessionStateActive())
                factionManager = gameObject.AddComponent<FactionManager>();
        }

        private void EnsureWorkManagerProvisioned()
        {
            var workManager = ResolveReference(GetComponent<WorkManager>());
            if (workManager == null) workManager = ResolveReference(FindFirstObjectByType<WorkManager>());

            if (workManager == null && IsWorldSessionStateActive())
                workManager = gameObject.AddComponent<WorkManager>();

            workManager?.RefreshRosterFromSquad();
        }

        private void EnsureMapMarkerManagerProvisioned()
        {
            var markerManager = ResolveReference(GetComponent<MapMarkerManager>());
            if (markerManager == null) markerManager = ResolveReference(FindFirstObjectByType<MapMarkerManager>());

            if (markerManager == null && IsWorldSessionStateActive())
                markerManager = gameObject.AddComponent<MapMarkerManager>();

            if (markerManager == null) return;

            markerManager.Configure(mapStateService);
        }

        private void EnsureMapStateServiceProvisioned()
        {
            mapStateService = ResolveReference(mapStateService);

            if (mapStateService == null && IsWorldSessionStateActive())
                mapStateService = gameObject.AddComponent<MapStateService>();

            if (mapStateService == null) return;

            var fogTextureBuilder = mapStateService.GetComponent<FogOfWarTextureBuilder>();
            if (fogTextureBuilder == null && IsWorldSessionStateActive())
                fogTextureBuilder = mapStateService.gameObject.AddComponent<FogOfWarTextureBuilder>();

            fogTextureBuilder?.Configure(mapStateService);
            mapStateService.Configure(chunkLoader, regionSystem, fogTextureBuilder);
        }

        /// <summary>
        ///     Re-resolves the runtime references when something is missing, at most
        ///     <see cref="MaxReferenceResolveAttempts" /> times per session.
        /// </summary>
        /// <remarks>
        ///     BOUNDED ON PURPOSE, because a single resolve is expensive and retrying it is not free.
        ///     <see cref="ResolveRuntimeReferences" /> ends in roughly 25 <c>ResolveReference</c> calls, and
        ///     each of those falls back to a whole-scene <c>FindFirstObjectByType</c> when it is unresolved.
        ///     Measured 2026-10-17 on the production world (286,695 renderers, 186,772 colliders): one call
        ///     cost 1,020-2,417 ms, and because ONE reference stayed missing the guard below fired forever -
        ///     104 calls, 110,449 ms of the world load, plus a recurring ~1.7 s stall every 2 s in play.
        ///     A reference that has not appeared after a few attempts is not going to appear, so the honest
        ///     answer is to stop searching and NAME it; retrying only burns the frame.
        /// </remarks>
        private void ResolveRuntimeReferencesIfNeeded(bool force = false)
        {
            if (!force)
            {
                if (Time.unscaledTime < _nextReferenceResolveAt) return;

                if (!HasMissingRuntimeReferences())
                {
                    // Complete again (a new session, or the missing component was provisioned): re-arm.
                    _referenceResolveAttempts = 0;
                    _loggedUnresolvedRuntimeReferences = false;
                    return;
                }

                if (_referenceResolveAttempts >= MaxReferenceResolveAttempts)
                {
                    LogUnresolvedRuntimeReferencesOnce();
                    return;
                }

                _referenceResolveAttempts++;
            }

            ResolveRuntimeReferences();
            _nextReferenceResolveAt = Time.unscaledTime + ReferenceResolveRetrySeconds;
        }

        /// <summary>Attempts allowed per session before the rescan gives up. Each one costs seconds.</summary>
        private const int MaxReferenceResolveAttempts = 3;

        /// <summary>Delay between attempts, long enough for a component provisioned a frame later to exist.</summary>
        private const float ReferenceResolveRetrySeconds = 2f;

        private int _referenceResolveAttempts;
        private bool _loggedUnresolvedRuntimeReferences;

        /// <summary>
        ///     Reports the unresolved references once, so the stall turns into a named cause instead of
        ///     being inferred from a profile.
        /// </summary>
        private void LogUnresolvedRuntimeReferencesOnce()
        {
            if (_loggedUnresolvedRuntimeReferences) return;
            _loggedUnresolvedRuntimeReferences = true;

            Debug.LogWarning(
                "[WorldManager] Stopped re-resolving runtime references after " + MaxReferenceResolveAttempts +
                " attempt(s); still missing " + DescribeMissingRuntimeReferences() + ". Each resolve searches " +
                "the whole scene once per unresolved reference, so retrying costs seconds per attempt. " +
                "Assign or provision the missing component rather than relying on the rescan.", this);
        }

        /// <summary>Comma-separated names of the references that are still unresolved.</summary>
        private string DescribeMissingRuntimeReferences()
        {
            var builder = new System.Text.StringBuilder(128);

            AppendIfMissing(builder, "chunkLoader", chunkLoader == null);
            AppendIfMissing(builder, "chunkGenerator", chunkGenerator == null);
            AppendIfMissing(builder, "chunkCache", chunkCache == null);
            AppendIfMissing(builder, "regionSystem", regionSystem == null);
            AppendIfMissing(builder, "mapStateService", mapStateService == null);
            AppendIfMissing(builder, "mapSpawner", mapSpawner == null);
            AppendIfMissing(builder, "lootSpawner", lootSpawner == null);
            AppendIfMissing(builder, "worldEventSystem", worldEventSystem == null);
            AppendIfMissing(builder, "worldSimulationManager", worldSimulationManager == null);
            AppendIfMissing(builder, "tileStreamBridge", useProceduralStreamingWorld && tileStreamBridge == null);
            AppendIfMissing(builder, "proceduralRoadSystem",
                useProceduralStreamingWorld && proceduralRoadSystem == null);
            AppendIfMissing(builder, "streamedCityBuilder",
                useProceduralStreamingWorld && enableStreamedCityBuilder && streamedCityBuilder == null);
            AppendIfMissing(builder, "easyRoadsRoadBridge",
                useProceduralStreamingWorld && enableEasyRoadsRoadBridge && easyRoadsRoadBridge == null);
            AppendIfMissing(builder, "roadGameplayService",
                useProceduralStreamingWorld && useSingleRoadGameplayStackObject && roadGameplayService == null);
            AppendIfMissing(builder, "navMeshTileService",
                useProceduralStreamingWorld && HasMissingNavMeshTileService());
            AppendIfMissing(builder, "zombieManager", zombieManager == null);

            return builder.Length == 0 ? "none" : builder.ToString();
        }

        private static void AppendIfMissing(System.Text.StringBuilder builder, string name, bool missing)
        {
            if (!missing) return;

            if (builder.Length > 0) builder.Append(", ");
            builder.Append(name);
        }

        private bool HasMissingRuntimeReferences()
        {
            return chunkLoader == null
                   || chunkGenerator == null
                   || chunkCache == null
                   || regionSystem == null
                   || mapStateService == null
                   || mapSpawner == null
                   || lootSpawner == null
                   || worldEventSystem == null
                   || worldSimulationManager == null
                   || (useProceduralStreamingWorld && tileStreamBridge == null)
                   || (useProceduralStreamingWorld && proceduralRoadSystem == null)
                   || (useProceduralStreamingWorld && enableStreamedCityBuilder && streamedCityBuilder == null)
                   || (useProceduralStreamingWorld && enableEasyRoadsRoadBridge && easyRoadsRoadBridge == null)
                   || (useProceduralStreamingWorld && useSingleRoadGameplayStackObject && roadGameplayService == null)
                   || (useProceduralStreamingWorld && HasMissingNavMeshTileService())
                   || zombieManager == null;
        }

        private void EnsureUnifiedRoadGameplayStackProvisioned()
        {
            if (!useProceduralStreamingWorld || !useSingleRoadGameplayStackObject) return;

            roadGameplayService = ResolveReference(roadGameplayService);

            if (roadGameplayService == null && IsWorldSessionStateActive())
            {
                var objectName = string.IsNullOrWhiteSpace(roadGameplayStackObjectName)
                    ? "RoadGameplayService"
                    : roadGameplayStackObjectName;
                var stackObject = new GameObject(objectName);
                if (transform.parent != null)
                    stackObject.transform.SetParent(transform.parent, false);
                roadGameplayService = stackObject.AddComponent<RoadGameplayService>();
            }

            if (roadGameplayService == null) return;

            var stackRoot = roadGameplayService.gameObject;
            tileStreamBridge = ResolveReference(stackRoot.GetComponent<WorldTileStreamSource>());
            if (tileStreamBridge == null)
                tileStreamBridge = ResolveWorldTileStreamFromBackend();
            if (tileStreamBridge == null)
                LogMissingTileStreamBridgeOnce();

            if (!enableEasyRoadsRoadBridge) return;

            easyRoadsRoadBridge = ProvisionComponent<EasyRoadsRoadGameplayBridge>(stackRoot);
            if (easyRoadsRoadBridge != null)
                easyRoadsRoadBridge.Configure(tileStreamBridge);

            DisableDuplicateRoadStackComponents(tileStreamBridge, easyRoadsRoadBridge);
        }

        private void EnsureProceduralStreamingBridge()
        {
            if (!useProceduralStreamingWorld) return;

            if (tileStreamBridge != null) return;

            tileStreamBridge = ResolveWorldTileStreamFromBackend();
            if (tileStreamBridge != null) return;

            var preferredHost = useSingleRoadGameplayStackObject && roadGameplayService != null
                ? roadGameplayService.gameObject
                : gameObject;

            tileStreamBridge = ResolveReference(preferredHost.GetComponent<WorldTileStreamSource>());
            if (tileStreamBridge == null)
                tileStreamBridge = ResolveReference(FindFirstObjectByType<WorldTileStreamSource>(FindObjectsInactive.Include));

            if (tileStreamBridge == null)
                LogMissingTileStreamBridgeOnce();
        }

        private WorldTileStreamSource ResolveWorldTileStreamFromBackend()
        {
            var backend = WorldGenerationBackend;
            return backend?.TileStream;
        }

        private void LogMissingTileStreamBridgeOnce()
        {
            if (_loggedMissingTileStreamBridge) return;
            _loggedMissingTileStreamBridge = true;
            Debug.LogWarning(
                "[WorldManager] No WorldTileStreamSource found. Assign one in the scene " +
                "(e.g. Legacy MapMagicTileStreamBridge) or wire IWorldGenerationBackend.TileStream. " +
                "WorldManager will not AddComponent a Legacy concrete type.",
                this);
        }

        private void EnsureProceduralRoadSystemProvisioned()
        {
            if (!useProceduralStreamingWorld)
            {
                proceduralRoadSystem = ResolveReference(proceduralRoadSystem);
                if (proceduralRoadSystem != null) proceduralRoadSystem.enabled = false;
                return;
            }

            if (tileStreamBridge == null) EnsureProceduralStreamingBridge();

            var preferredHost = useSingleRoadGameplayStackObject && roadGameplayService != null
                ? roadGameplayService.gameObject
                : gameObject;

            proceduralRoadSystem = ResolveReference(preferredHost.GetComponent<ProceduralRoadSystem>());
            if (proceduralRoadSystem == null)
                proceduralRoadSystem = ResolveReference(proceduralRoadSystem);

            if (proceduralRoadSystem == null && IsWorldSessionStateActive())
                proceduralRoadSystem = preferredHost.AddComponent<ProceduralRoadSystem>();

            if (proceduralRoadSystem != null)
            {
                proceduralRoadSystem.Configure(tileStreamBridge, roadGameplayService);
                // Only run road streaming during an active world session; menu states keep it disabled.
                proceduralRoadSystem.enabled = IsWorldSessionStateActive();
                DisableDuplicateRoadStackComponentInstances(proceduralRoadSystem);
            }
        }

        private void EnsureStreamedCityBuilderProvisioned()
        {
            if (!useProceduralStreamingWorld || !enableStreamedCityBuilder)
            {
                streamedCityBuilder = ResolveReference(streamedCityBuilder);
                if (streamedCityBuilder != null) streamedCityBuilder.enabled = false;
                EnsureEasyRoadsRoadBridgeProvisioned();
                return;
            }

            if (tileStreamBridge == null) EnsureProceduralStreamingBridge();

            streamedCityBuilder = ResolveReference(streamedCityBuilder);
            if (streamedCityBuilder == null)
                streamedCityBuilder = ResolveReference(FindFirstObjectByType<WorldStreamedCityBuilder>(FindObjectsInactive.Include));

            if (streamedCityBuilder == null)
            {
                EnsureEasyRoadsRoadBridgeProvisioned();
                return;
            }

            if (streamedCityCatalog == null)
            {
                // [AB F1]
                if (LoadFlowAb.IsOn("F1"))
                    streamedCityCatalog = StreamedCityCatalogPreloader.TryTakeCompleted();
                // [/AB F1]

                if (streamedCityCatalog == null)
                    streamedCityCatalog = Resources.Load<StreamedCityCatalog>(DefaultStreamedCityCatalogResourcesPath);
            }

            streamedCityBuilder.Configure(tileStreamBridge, streamedCityCatalog);
            streamedCityBuilder.enabled = streamedCityBuilder.HasAnyValidBuildingEntries;
            EnsureEasyRoadsRoadBridgeProvisioned();

            if (!streamedCityBuilder.HasAnyValidBuildingEntries && !_loggedMissingCityCatalogWarning)
            {
                Debug.LogWarning(
                    "[WorldManager] Streamed city builder is enabled but has no valid building source. " +
                    "Assign a StreamedCityCatalog on WorldManager, create one at Resources/World/StreamedCityCatalog, " +
                    "or assign a fallback prefab on StreamedMapMagicCityBuilder.",
                    this);
                _loggedMissingCityCatalogWarning = true;
            }
            else if (streamedCityBuilder.HasAnyValidBuildingEntries)
            {
                _loggedMissingCityCatalogWarning = false;
            }

            var legacySpawner = GetComponent<Zombera.World.Spawning.WorldBuildingSpawner>();
            if (legacySpawner != null && legacySpawner.enabled) legacySpawner.enabled = false;
        }

        private void EnsureWorldBuildingMaterializerConfigured()
        {
            worldBuildingMaterializer = ResolveReference(worldBuildingMaterializer);
            if (!useProceduralStreamingWorld)
            {
                if (worldBuildingMaterializer != null)
                {
                    worldBuildingMaterializer.DestroyAllViews();
                    worldBuildingMaterializer.enabled = false;
                }

                return;
            }

            if (tileStreamBridge == null)
                EnsureProceduralStreamingBridge();

            if (worldBuildingMaterializer == null)
                return;

            worldBuildingMaterializer.Configure(ResolveWorldStateManager(), tileStreamBridge);
            worldBuildingMaterializer.enabled = IsWorldSessionStateActive();
        }

        private WorldStateManager ResolveWorldStateManager()
        {
            if (WorldGenerationBackend is WorldBuilderService service && service.StateManager != null)
                return service.StateManager;

            var stateManager = GetComponent<WorldStateManager>();
            if (stateManager == null)
                stateManager = GetComponentInChildren<WorldStateManager>(true);
            if (stateManager == null)
                stateManager = FindFirstObjectByType<WorldStateManager>(FindObjectsInactive.Include);
            return stateManager;
        }

        private void EnsureEasyRoadsRoadBridgeProvisioned()
        {
            if (!useProceduralStreamingWorld || !enableEasyRoadsRoadBridge)
            {
                easyRoadsRoadBridge = ResolveReference(easyRoadsRoadBridge);
                if (easyRoadsRoadBridge != null) easyRoadsRoadBridge.enabled = false;
                return;
            }

            if (tileStreamBridge == null) EnsureProceduralStreamingBridge();

            var preferredHost = useSingleRoadGameplayStackObject && roadGameplayService != null
                ? roadGameplayService.gameObject
                : gameObject;

            easyRoadsRoadBridge = ResolveReference(preferredHost.GetComponent<EasyRoadsRoadGameplayBridge>());
            if (easyRoadsRoadBridge == null && IsWorldSessionStateActive())
                easyRoadsRoadBridge = preferredHost.AddComponent<EasyRoadsRoadGameplayBridge>();

            if (easyRoadsRoadBridge != null)
            {
                easyRoadsRoadBridge.Configure(tileStreamBridge);
                easyRoadsRoadBridge.enabled = true;
            }
        }

        private static void DisableDuplicateRoadStackComponents(
            WorldTileStreamSource preferredTileBridge,
            EasyRoadsRoadGameplayBridge preferredRoadBridge)
        {
            DisableDuplicateRoadStackComponentInstances(preferredTileBridge);
            DisableDuplicateRoadStackComponentInstances(preferredRoadBridge);
        }

        private static void DisableDuplicateRoadStackComponentInstances<T>(T preferred) where T : Behaviour
        {
            if (preferred == null) return;

            var instances = FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < instances.Length; i++)
            {
                var instance = instances[i];
                if (instance == null || instance == preferred) continue;
                if (!instance.enabled) continue;
                instance.enabled = false;
            }
        }

        private T ProvisionComponent<T>(GameObject host) where T : Component
        {
            if (host == null) return null;
            var comp = host.GetComponent<T>();
            if (comp == null && IsWorldSessionStateActive())
                comp = host.AddComponent<T>();
            return comp;
        }

        private T ResolveReference<T>(T currentReference) where T : Component
        {
            if (currentReference != null) return currentReference;

            currentReference = GetComponent<T>();
            if (currentReference == null) currentReference = GetComponentInChildren<T>(true);
            if (currentReference == null)
                currentReference = FindFirstObjectByType<T>(FindObjectsInactive.Include);

            return currentReference;
        }
    }
}
