using UnityEngine;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World.Roads;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        private void Awake()
        {
            AssignRuntimeInstanceIfDriving();
            if (playerSpawner == null) playerSpawner = FindFirstObjectByType<PlayerSpawner>();
            if (playerSpawner != null) _ownerScene = playerSpawner.gameObject.scene;
        }

        private void OnEnable()
        {
            AssignRuntimeInstanceIfDriving();
            TunnelNavMeshBakeHooks.RequestEnqueueOverlappingFloors = EnqueueOverlappingFloorsIfPresent;
            if (roadSystem == null) roadSystem = FindFirstObjectByType<ProceduralRoadSystem>();

            if (roadSystem != null)
                roadSystem.RoadsApplied += HandleRoadsApplied;

            SubscribeWorldTileStream();
        }

        /// <summary>
        ///     Claims the static runtime handle, but ONLY when this service actually drives the runtime NavMesh.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE SHIPPED SCENE CARRIES TWO OF THESE. One lives on the WorldManager and loads the baked tiles at
        ///     runtime; the other sits under the WorldBuilder stack and exists to BAKE tiles during the world
        ///     build. <c>driveRuntimeNavMesh</c> defaults to true, so the builder's service used to register here
        ///     too - and with two enabled services the winner was whichever enabled LAST, an enable-order coin
        ///     flip. Measured 2026-10-17 in World.unity: both reported IsDriving=True and
        ///     WorldManager.navMeshTileService was null while two working services sat in the scene.
        ///     </para>
        ///     <para>
        ///     This project has already paid for exactly this class of ambiguity once: an arbitrary pick made the
        ///     editor NavMesh bake land on the EMPTY WorldBuilderService, bake 0 of 144 tiles, and fail
        ///     QueueNavMesh after burning its full 120 s (see WorldBuilderStackProvisioner). A handle chosen by
        ///     enable order is the same defect, so it is closed here rather than left to luck.
        ///     </para>
        ///     <para>
        ///     A non-driving service can therefore never capture <see cref="_runtimeInstance" />. Its own
        ///     tile-stream handlers already early-return on the same flag, so nothing that used to run stops
        ///     running: this only stops a baker from impersonating the loader.
        ///     </para>
        /// </remarks>
        private void AssignRuntimeInstanceIfDriving()
        {
            if (!IsDrivingRuntimeNavMesh) return;

            _runtimeInstance = this;
        }

        private void OnDisable()
        {
            if (TunnelNavMeshBakeHooks.RequestEnqueueOverlappingFloors == EnqueueOverlappingFloorsIfPresent)
                TunnelNavMeshBakeHooks.RequestEnqueueOverlappingFloors = null;

            if (_runtimeInstance == this)
                _runtimeInstance = null;

            if (roadSystem != null)
                roadSystem.RoadsApplied -= HandleRoadsApplied;

            UnsubscribeWorldTileStream();
            _pendingTileBakeQueue.Clear();
            _pendingTileBakeSet.Clear();
            _pendingTileByCoord.Clear();
            CancelAllPendingAsyncTileBakes();
            ClearRegionRebakeState();
            RemoveAllTiles();
        }

        private void Update()
        {
            var bakedAnyFromAsync = DrainCompletedAsyncTileBakes();
            if (bakedAnyFromAsync)
            {
                LastBootstrapHadTriangles = true;
                MaybePruneAfterSuccessfulBake();
            }

            ProcessQueuedTileBakes();
            TickRegionRebakes();
            ProcessSeamLinkQueue();
        }
    }
}
