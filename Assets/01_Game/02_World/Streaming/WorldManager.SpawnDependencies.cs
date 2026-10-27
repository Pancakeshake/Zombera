using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;
using Zombera.World.Simulation;

namespace Zombera.World
{
    public partial class WorldManager
    {
        private static readonly CharacterSpawnDependencyStage[] SpawnDependencyOrder =
        {
            CharacterSpawnDependencyStage.Terrain,
            CharacterSpawnDependencyStage.Roads,
            CharacterSpawnDependencyStage.Buildings,
            CharacterSpawnDependencyStage.NavMesh,
            CharacterSpawnDependencyStage.Objects
        };

        private readonly List<WorldTileInfo> _spawnReadinessTileBuffer = new(32);

        public bool IsCharacterSpawnDependencyStageReady(CharacterSpawnDependencyStage stage)
        {
            if (!useProceduralStreamingWorld) return true;

            ResolveSpawnDependencyReferences();

            return stage switch
            {
                CharacterSpawnDependencyStage.Terrain => IsTerrainStageReady(),
                CharacterSpawnDependencyStage.Roads => IsRoadStageReady(),
                CharacterSpawnDependencyStage.Buildings => IsBuildingStageReady(),
                CharacterSpawnDependencyStage.NavMesh => IsNavMeshStageReady(),
                CharacterSpawnDependencyStage.Objects => IsObjectStageReady(),
                _ => true
            };
        }

        public static string GetCharacterSpawnDependencyStageLabel(CharacterSpawnDependencyStage stage)
        {
            return stage switch
            {
                CharacterSpawnDependencyStage.Terrain => "terrain",
                CharacterSpawnDependencyStage.Roads => "roads",
                CharacterSpawnDependencyStage.Buildings => "buildings",
                CharacterSpawnDependencyStage.NavMesh => "navmesh",
                CharacterSpawnDependencyStage.Objects => "objects",
                _ => "unknown"
            };
        }

        public bool IsCharacterSpawnDependencyOrderReady(out string pendingStage)
        {
            pendingStage = string.Empty;

            for (var i = 0; i < SpawnDependencyOrder.Length; i++)
            {
                var stage = SpawnDependencyOrder[i];
                if (IsCharacterSpawnDependencyStageReady(stage)) continue;

                pendingStage = GetCharacterSpawnDependencyStageLabel(stage);
                return false;
            }

            return true;
        }

        private bool IsNavMeshStageReady()
        {
            if (navMeshTileService == null || !navMeshTileService.isActiveAndEnabled) return true;

            var focus = ResolveNavMeshSpawnFocusPosition();
            if (navMeshTileService.IsNavMeshReadyNear(focus)) return true;

            if (navMeshTileService.HasAnyBakedTiles
                && navMeshTileService.PendingTileBakeCount == 0
                && UnitNavUtils.IsNavMeshReadyAt(focus))
                return true;

            // A NAVMESH THAT IS ALREADY THERE IS READY. HasAnyBakedTiles counts only tiles THIS session baked, so
            // it is zero for the shipped world, whose NavMesh is baked by the editor pipeline and merely loaded.
            // The gate then demanded a bake that would never happen and waited out its full timeout - measured at
            // exactly 45.1 s between the "Nav Mesh" and "Players" stages, against a scene holding 208 187
            // triangles. Requiring nothing pending and NavMesh actually covering the focus point keeps this from
            // masking a genuinely missing bake: if there is no NavMesh at the focus, this still returns false.
            return navMeshTileService.PendingTileBakeCount == 0
                   && navMeshTileService.HasBakedNavMeshInScene
                   && UnitNavUtils.IsNavMeshReadyAt(focus);
        }

        /// <summary>
        ///     Where NavMesh readiness should be tested.
        /// </summary>
        /// <remarks>
        ///     THE SCENE SEARCH WAS THE RECURRING HITCH. This used to call
        ///     <c>FindFirstObjectByType&lt;PlayerSpawner&gt;()</c> on EVERY call, and it is called from
        ///     IsNavMeshStageReady, which runs inside the dependency-order loop, which runs inside
        ///     IsCharacterSimulationReady on the world-simulation tick. Measured at join and in gameplay:
        ///     IsCharacterSimulationReady cost 191.3 ms over 4 calls - 86% of a 221.2 ms RunWorldSimulationTick,
        ///     with a 53.5 ms max - and that is what produced the ~60 ms hitch every time the simulation branch
        ///     fired, seen as WorldManager.Update at 60.23 ms of an 83.8 ms frame in a hand-played profile.
        ///
        ///     A scene holding 125,820 renderers makes a whole-scene find expensive, and the answer was already
        ///     in the class: <c>_cachedPlayerSpawner</c>. IsCharacterSimulationReady caches into it for its own
        ///     check but this method did not use it. The position is not re-resolved per call because a spawned
        ///     player's Transform is the value that matters and the spawner does not move; when nothing is
        ///     cached yet this still does the find, so first use is unchanged.
        /// </remarks>
        private Vector3 ResolveNavMeshSpawnFocusPosition()
        {
            if (_cachedPlayerSpawner == null)
                _cachedPlayerSpawner = FindFirstObjectByType<PlayerSpawner>(FindObjectsInactive.Include);

            var spawner = _cachedPlayerSpawner;

            if (spawner != null)
            {
                if (spawner.SpawnedPlayer != null)
                    return spawner.SpawnedPlayer.transform.position;

                return spawner.transform.position;
            }

            if (playerTransform != null)
                return playerTransform.position;

            return Vector3.zero;
        }

        /// <summary>
        ///     True when no usable, DRIVING StreamingNavMeshTileService is bound to this world.
        /// </summary>
        /// <remarks>
        ///     THIS IS THE GUARD THAT MAKES THE LAZY RESOLUTION HAPPEN IN TIME. <c>InitializeWorld</c> only
        ///     configures the navmesh service when the field is already assigned, so a null field silently skips
        ///     <c>ConfigureWorldTileStream</c> and the service keeps the null stream it starts every session with.
        ///     The world still booted, which is why this went unnoticed: the Nav Mesh stage then waited out its
        ///     whole 45 s timeout against a service that could never enqueue a single tile
        ///     (<c>pendingTileBakes=0</c>, <c>navMeshTriangles=0</c>), the player spawned onto no NavMesh, and the
        ///     session aborted at validation with "World scene has no active Player unit".
        ///     <para>
        ///         DRIVING IS PART OF "USABLE". The WorldBuilder stack carries a second, enabled but bake-only
        ///         service. Accepting it here handed <c>ConfigureWorldTileStream</c> the one instance whose stream
        ///         handlers all early-return on <see cref="StreamingNavMeshTileService.IsDrivingRuntimeNavMesh" />,
        ///         so the tile stream was wired to a service that ignored it while the driver stayed streamless.
        ///         Treating it as missing makes <c>InitializeWorld</c> re-resolve to the authority instead.
        ///     </para>
        /// </remarks>
        private bool HasMissingNavMeshTileService() =>
            navMeshTileService == null
            || !navMeshTileService.isActiveAndEnabled
            || !navMeshTileService.IsDrivingRuntimeNavMesh;

        /// <summary>
        ///     Finds the DRIVING navmesh service for the world's active tile stream.
        /// </summary>
        /// <remarks>
        ///     The shipped scene carries TWO StreamingNavMeshTileService components - one on the WorldManager, one
        ///     under [SYSTEMS]/WorldBuilder beside the catalog - and this project has already been bitten by an
        ///     arbitrary pick between the two. When the bridge is known, a service on that same GameObject is the
        ///     one wired to it, but only if it drives: the collocated instance can be the bake-only provider, and
        ///     wiring the stream to it leaves the runtime authority empty. Otherwise the single driving authority
        ///     is the answer, so the stream always reaches the service that will act on it.
        /// </remarks>
        private StreamingNavMeshTileService ResolveNavMeshTileServiceForBridge()
        {
            if (tileStreamBridge != null)
            {
                var collocated = tileStreamBridge.GetComponent<StreamingNavMeshTileService>();
                if (collocated != null && collocated.IsDrivingRuntimeNavMesh) return collocated;
            }

            return StreamingNavMeshTileService.ResolveRuntimeAuthority();
        }

        private void ResolveSpawnDependencyReferences()
        {
            if (roadNetworkSystem == null)
                roadNetworkSystem = FindFirstObjectByType<WorldRoadNetworkSystem>();

            if (proceduralRoadSystem == null)
                proceduralRoadSystem = FindFirstObjectByType<ProceduralRoadSystem>();

            if (HasMissingNavMeshTileService())
                navMeshTileService = ResolveNavMeshTileServiceForBridge();

            if (easyRoadsRoadBridge == null && enableEasyRoadsRoadBridge)
            {
                easyRoadsRoadBridge = GetComponent<EasyRoadsRoadGameplayBridge>();
                if (easyRoadsRoadBridge == null)
                    easyRoadsRoadBridge = GetComponentInChildren<EasyRoadsRoadGameplayBridge>(true);
                if (easyRoadsRoadBridge == null)
                    easyRoadsRoadBridge = FindFirstObjectByType<EasyRoadsRoadGameplayBridge>();
            }

            if (streamedCityBuilder == null && enableStreamedCityBuilder)
            {
                streamedCityBuilder = GetComponent<WorldStreamedCityBuilder>();
                if (streamedCityBuilder == null)
                    streamedCityBuilder = GetComponentInChildren<WorldStreamedCityBuilder>(true);
                if (streamedCityBuilder == null)
                    streamedCityBuilder = FindFirstObjectByType<WorldStreamedCityBuilder>(FindObjectsInactive.Include);
            }

            if (runtimeCityAreaBuilder == null && enableRuntimeCityAreaBuilder)
            {
                runtimeCityAreaBuilder = GetComponent<WorldRuntimeCityAreaBuilder>();
                if (runtimeCityAreaBuilder == null)
                    runtimeCityAreaBuilder = GetComponentInChildren<WorldRuntimeCityAreaBuilder>(true);
                if (runtimeCityAreaBuilder == null)
                    runtimeCityAreaBuilder = FindFirstObjectByType<WorldRuntimeCityAreaBuilder>(FindObjectsInactive.Include);
            }

            if (lootSpawner == null)
                lootSpawner = FindFirstObjectByType<LootSpawner>();

            tileStreamBridge?.RefreshTileMetrics();
        }

        private bool IsTerrainStageReady()
        {
            var threshold = ResolveContentReadyTileThreshold();
            if (StreamedWorldMetrics.InitialPlayAreaCompleteEvents > 0)
                return true;
            if (StreamedWorldMetrics.ContentReadyTiles >= threshold)
                return true;
            if (StreamedWorldMetrics.TileAppliedForGameplayEvents >= threshold)
                return true;

            return CountTilesAtOrAbove(WorldTileState.ContentReady) >= threshold;
        }

        private int ResolveContentReadyTileThreshold()
        {
            return ProceduralWorldSession.IsSingleTileStressSession() ? 1 : 4;
        }

        private int CountTilesAtOrAbove(WorldTileState minimum)
        {
            if (tileStreamBridge == null)
                return 0;

            tileStreamBridge.CopyTilesAtOrAbove(minimum, _spawnReadinessTileBuffer);
            return _spawnReadinessTileBuffer.Count;
        }

        private bool IsRoadStageReady()
        {
            if (enableRuntimeCityAreaBuilder
                && runtimeCityAreaBuilder != null
                && runtimeCityAreaBuilder.isActiveAndEnabled)
            {
                if (!IsTerrainStageReady())
                    return false;

                if (runtimeCityAreaBuilder.SpawnCityRoadMeshes)
                    return runtimeCityAreaBuilder.HasCompletedRoadsForFocusTile();

                return true;
            }

            if (enablePolylineRoadGraph && roadGameplayService != null
                && roadGameplayService.RoadGraph != null
                && roadGameplayService.RoadGraph.Segments.Count > 0)
            {
                return true;
            }

            if (proceduralRoadSystem != null && proceduralRoadSystem.isActiveAndEnabled)
            {
                if (proceduralRoadSystem.ProcessedTileCount > 0)
                {
                    var requiredProcessedTiles = ProceduralWorldSession.IsSingleTileStressSession() ? 1 : 2;
                    return StreamedWorldMetrics.InitialPlayAreaCompleteEvents > 0
                           || proceduralRoadSystem.ProcessedTileCount >= requiredProcessedTiles;
                }

                if (ProceduralWorldSession.IsSingleTileStressSession() && IsTerrainStageReady())
                    return true;

                // ROADS ALREADY IN THE SCENE ARE READY, AND THE SPAWN GATE MUST AGREE.
                //
                // ProcessedTileCount counts only what THIS session built, so it is zero on the shipped world, whose
                // road meshes come from the editor world-build pipeline and are simply loaded. The gate therefore
                // demanded a per-tile rebuild that would never happen: measured, the ordered spawn burned 20.11 s
                // on the road stage and then skipped roads, buildings, navmesh and objects together - a twenty
                // second wait whose outcome was already decided at zero.
                //
                // This is the same correction the NavMesh stage above already carries (see IsNavMeshStageReady), and
                // it deliberately cannot mask a genuinely missing road surface: HasBakedRoadGeometryInScene looks for
                // a network root that actually has children, so a world with no road geometry still returns false,
                // and the terrain requirement is kept so nothing spawns before the ground itself is there.
                // A road surface can only be meaningful once the ground under it exists, so terrain is still required.
                if (!IsTerrainStageReady())
                    return false;

                return proceduralRoadSystem.HasBakedRoadGeometryInSceneCached();
            }

            if (enableEasyRoadsRoadBridge && easyRoadsRoadBridge != null && easyRoadsRoadBridge.isActiveAndEnabled)
            {
                if (easyRoadsRoadBridge.HasProcessedRoadSync || easyRoadsRoadBridge.HasValidRoadData)
                    return true;

                return IsTerrainStageReady() && easyRoadsRoadBridge.PendingRoadSyncRequestCount == 0;
            }

            if (roadNetworkSystem == null || !roadNetworkSystem.isActiveAndEnabled) return true;
            if (!roadNetworkSystem.UsesLegacyRoadRuntime) return true;
            if (roadNetworkSystem.HasProcessedTileRoads) return true;

            return IsTerrainStageReady() && roadNetworkSystem.PendingTileRoadRequestCount == 0;
        }

        private bool IsBuildingStageReady()
        {
            if (worldGenerationManager != null && worldGenerationManager.isActiveAndEnabled)
            {
                // A MANAGER THAT IS NOT GENERATING IS NOT GOING TO BECOME READY.
                //
                // IsBuildingsReady is only ever set at the END of WorldGenerationManager.GenerateWorldSequence,
                // and that coroutine starts only when generateOnStart is set or StartGeneration() is called. On the
                // shipped world it never runs - the scene's buildings come from the editor world-build pipeline - so
                // the flag stays false for the whole session and this gate can never open.
                //
                // Measured: "Ordered spawn stage skipped: 'buildings' after 20.02s (reason=global ordered-spawn
                // timeout reached)" - twenty seconds spent waiting for a coroutine that was never started, in the
                // middle of the Players loading stage. Same defect the road stage above already carries a fix for.
                //
                // While the manager IS generating, its flag is the right thing to wait on and is still honoured.
                if (worldGenerationManager.IsGenerating)
                    return worldGenerationManager.IsBuildingsReady;

                if (worldGenerationManager.IsBuildingsReady) return true;

                // Idle and not ready: fall through to the streaming checks below rather than answering false, which
                // no amount of waiting could ever change.
            }

            if (enableRuntimeCityAreaBuilder
                && runtimeCityAreaBuilder != null
                && runtimeCityAreaBuilder.isActiveAndEnabled)
            {
                if (!IsTerrainStageReady())
                    return false;

                return runtimeCityAreaBuilder.HasCompletedCityBuildForFocusTile();
            }

            if (!enableStreamedCityBuilder) return true;
            if (streamedCityBuilder == null || !streamedCityBuilder.isActiveAndEnabled) return true;
            if (streamedCityBuilder.HasProcessedCityTiles) return true;

            return IsTerrainStageReady() && streamedCityBuilder.PendingCityTileRequestCount == 0;
        }

        private bool IsObjectStageReady()
        {
            var lootReady = lootSpawner == null || lootSpawner.HasCompletedInitialObjectBootstrap;
            if (!lootReady)
                return false;

            if (chunkLoader == null || !chunkLoader.isActiveAndEnabled)
                return IsTerrainStageReady();

            if (StreamedWorldMetrics.ChunksLoadedThisSession > 0)
                return true;

            // Chunk merge may lag first ContentReady tiles; don't hard-block forever.
            return IsTerrainStageReady() && StreamedWorldMetrics.InitialPlayAreaCompleteEvents > 0;
        }
    }
}
