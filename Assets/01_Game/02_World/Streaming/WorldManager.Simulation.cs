#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Debugging;
using Zombera.Systems;

#endregion

namespace Zombera.World
{
    public partial class WorldManager
    {
        public void ForceRefreshChunks()
        {
            if (!TryResolvePlayerTransform()) return;

            var secondaryFocus = SecondaryStreamingFocus != null
                ? SecondaryStreamingFocus.position
                : (Vector3?)null;
            chunkLoader?.UpdateStreaming(playerTransform.position, regionSystem, chunkGenerator, tileStreamBridge,
                secondaryFocus);
            chunkCache?.Clear();
        }

        public void TeleportPlayer(Transform target, Vector3 destination)
        {
            if (target == null) return;

            target.position = destination;
            playerTransform = target;
            ForceRefreshChunks();
        }

        private void RunChunkStreamingTick()
        {
            // These two run BEFORE the measured block, and a profile showed WorldManager.Update at 60.5 ms of
            // SELF time on one frame while every call after them measured <=1.1 ms - so the cost is in one of
            // these, not in the streaming work. Scoped to prove which.
            using (PerfTrace.Measure("World: ResolveRuntimeReferences", this))
            {
                ResolveRuntimeReferencesIfNeeded();
            }

            using (PerfTrace.Measure("World: EnforceWorldSpawnedBuildingMode", this))
            {
                EnforceWorldSpawnedBuildingMode();
            }

            if (!TryResolvePlayerTransform()) return;

            using (PerfTrace.Measure("World: ChunkLoader.UpdateStreaming", chunkLoader))
            {
                var secondaryFocus = SecondaryStreamingFocus != null
                    ? SecondaryStreamingFocus.position
                    : (Vector3?)null;
                chunkLoader?.UpdateStreaming(playerTransform.position, regionSystem, chunkGenerator, tileStreamBridge,
                    secondaryFocus);
            }

            // Split attribution for the remaining calls in this tick. A profile showed WorldManager.Update at
            // 60.5 ms of SELF time on one frame - 77% of a 78.6 ms frame - while ChunkLoader.UpdateStreaming
            // measured only 1.1 ms, so the cost is in one of the calls below and the tree could not say which
            // because they had no markers of their own. These cost nothing when perfTrace is off.
            using (PerfTrace.Measure("World: mapState.TickPlayer", mapStateService))
            {
                mapStateService?.TickPlayer(playerTransform.position);
            }

            using (PerfTrace.Measure("World: tileStreamBridge.RefreshTileMetrics", tileStreamBridge))
            {
                tileStreamBridge?.RefreshTileMetrics();
            }

            using (PerfTrace.Measure("World: buildingMaterializer.UpdateStreaming", worldBuildingMaterializer))
            {
                worldBuildingMaterializer?.UpdateStreaming(playerTransform.position);
            }

            using (PerfTrace.Measure("World: simulationManager.RefreshSimulationLayers", worldSimulationManager))
            {
                worldSimulationManager?.RefreshSimulationLayers(playerTransform.position);
            }

            using (PerfTrace.Measure("World: lootSpawner.TickNearPlayer", lootSpawner))
            {
                lootSpawner?.TickNearPlayer(playerTransform.position);
            }
        }

        private void RunWorldSimulationTick()
        {
            // ONE scope around the only remaining suspect. This is the branch that used to cost 221 ms a tick:
            // IsCharacterSimulationReady is now a latched property read, so if a hitch ever returns here this
            // marker says so without re-instrumenting. Its inner calls were scoped during the investigation and
            // all measured <=9.6 ms, so those scopes were removed rather than left as noise.
            using (PerfTrace.Measure("World: RunWorldSimulationTick", this, log: false))
            {
                if (!IsCharacterSimulationReady()) return;

                if (!TryResolvePlayerTransform()) return;

                EnsureZombieManagerReady();

                if (worldSimulationManager != null)
                    worldSimulationManager.TickSimulation(worldSimulationInterval, playerTransform.position);
                else
                    worldEventSystem?.TickDynamicEvents(playerTransform.position);

                CoreEventBus.PublishGlobal(new WorldSimulationTickEvent
                {
                    DeltaTime = worldSimulationInterval,
                    PlayerPosition = playerTransform.position
                });

                if (CoreEventBus.Instance == null) zombieManager?.TickAmbientSpawn(playerTransform.position);

                worldEventSystem?.TickDynamicEvents(playerTransform.position);
            }
        }

        private bool IsCharacterSimulationReady()
        {
            if (!enforceOrderedCharacterSpawn) return true;

            // TERMINAL LATCH ON THE PLAYER SPAWN, NOT A RE-ASKED DEPENDENCY GRAPH.
            //
            // WHAT THIS REPLACES, AND WHY. This used to call IsCharacterSpawnDependencyOrderReady() on every
            // simulation tick, which walked the ordered stage list and, for the NavMesh stage, ran
            // IsNavMeshStageReady -> ResolveNavMeshSpawnFocusPosition -> a scene-wide PlayerSpawner search plus
            // NavMesh sampling. Measured: 191.3 ms over 4 calls, 86% of a 221.2 ms RunWorldSimulationTick and up
            // to 53.5 ms per call, which is what a hand-played profile showed as WorldManager.Update at
            // 60.23 ms of an 83.8 ms frame - a ~60 ms hitch every time the simulation branch fired, for the
            // entire session.
            //
            // THE ORDERED GATE WAS BUILT FOR A WORLD THAT NO LONGER EXISTS. It was written when NavMesh was
            // GENERATED at session start before characters spawned. The shipped world now loads a CACHED
            // NavMesh (hasAnyBakedTiles=True, HasBakedNavMeshInScene=True on every measured run), and the
            // ordered chain is separately honoured by GameManager's loading-stage sequence
            // (Terrain -> NavMesh -> Players -> Zombies) and by PlayerSpawner/WorldSpawnCoordinator, which carry
            // their OWN copies of the same stage list. WorldManager's copy had exactly one caller: this gate.
            //
            // SO THE GATE WAS NOT PROTECTING SPAWNING. It only decided whether RunWorldSimulationTick ran at
            // all - i.e. whether the special validation zombie spawned and whether world events ticked. It did
            // not gate the player or the squad. Paying a scene traversal per second for that, forever, was not
            // a trade worth making.
            //
            // WHY A LATCH IS CORRECT HERE, WHEN AN EARLIER LATCH ATTEMPT WAS REFUTED. That attempt latched the
            // DEPENDENCY ORDER, which genuinely regresses - IsCharacterSpawnDependencyOrderReady returns false
            // again whenever streaming leaves the tile under the player transiently pending, and the test proved
            // it (it still ran 3 times with the latch in place). This latches HasFinalizedWorldPlayerSpawn
            // instead, which is terminal by construction: PlayerSpawner.SpawnPipeline sets it once and only
            // Bootstrap clears it. A condition that cannot regress makes a latch valid; the earlier one could,
            // which is exactly why it did not work.
            if (_characterSimulationReady) return true;

            if (_cachedPlayerSpawner == null)
                _cachedPlayerSpawner = FindFirstObjectByType<PlayerSpawner>(FindObjectsInactive.Include);

            if (_cachedPlayerSpawner != null && !_cachedPlayerSpawner.HasFinalizedWorldPlayerSpawn)
                return false;

            _characterSimulationReady = true;
            return true;
        }

        /// <summary>
        ///     Latched "the world has a finalised player, so character simulation may run". Cleared per session by
        ///     <c>SetSimulationActive(false)</c>. See <see cref="IsCharacterSimulationReady" /> for why this is
        ///     terminal while the dependency order is not.
        /// </summary>
        private bool _characterSimulationReady;

        private bool TryResolvePlayerTransform()
        {
            if (playerTransform != null) return true;

            if (UnitManager.Instance == null) return false;

            var players = UnitManager.Instance.GetUnitsByRole(UnitRole.Player, _playerUnitBuffer);

            if (players.Count <= 0 || players[0] == null) return false;

            playerTransform = players[0].transform;
            return true;
        }

        private void EnsureZombieManagerReady()
        {
            if (zombieManager == null) zombieManager = FindFirstObjectByType<ZombieManager>();

            if (zombieManager == null)
            {
                var runtimeRoot = GameObject.Find("RuntimeWorldSystems");
                if (runtimeRoot == null) runtimeRoot = new GameObject("RuntimeWorldSystems");

                zombieManager = runtimeRoot.AddComponent<ZombieManager>();
            }

            if (zombieManager != null && !zombieManager.IsInitialized) zombieManager.Initialize();
        }

        private void TrySpawnValidationZombieNearPlayer()
        {
            if (_validationZombieAttemptFinished) return;
            if (!IsCharacterSimulationReady()) return;

            var now = Time.unscaledTime;
            if (now < _nextValidationZombieAttemptAt) return;

            _nextValidationZombieAttemptAt = now + Mathf.Max(0.25f, validationZombieAttemptIntervalSeconds);

            if (!TryResolvePlayerTransform()) return;

            EnsureZombieManagerReady();
            if (zombieManager == null) return;

            if (!zombieManager.ValidationSpawnEnabled || zombieManager.HasSpawnedValidationZombieNearPlayer)
            {
                _validationZombieAttemptFinished = true;
                return;
            }

            if (zombieManager.TrySpawnValidationZombieNearPlayer(playerTransform.position))
                _validationZombieAttemptFinished = true;
        }
    }
}
