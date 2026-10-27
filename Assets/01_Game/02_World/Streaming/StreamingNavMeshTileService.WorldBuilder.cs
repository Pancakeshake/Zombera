using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    /// <summary>
    ///     World-builder tile stream subscriptions and ContentReady / RoadsApplied enqueue.
    /// </summary>
    public sealed partial class StreamingNavMeshTileService
    {
        public void ConfigureWorldTileStream(
            WorldTileStreamSource stream,
            IWorldGenerationBackend backend)
        {
            UnsubscribeWorldTileStream();
            worldTileStream = stream;
            _worldGenerationBackend = backend;
            SubscribeWorldTileStream();

            // A new session starts unready even if the previous one left the static flag set.
            if (IsDrivingRuntimeNavMesh) ResetRuntimeNavMeshReady();
            if (!IsDrivingRuntimeNavMesh || worldTileStream == null) return;

            RequestBootstrapBurstAfterStreamConfigured();
        }

        /// <summary>
        ///     Requests ONE bootstrap bake burst for a stream that was just wired to the driving service.
        /// </summary>
        /// <remarks>
        ///     WIRING A STREAM IS NOT THE SAME AS LOADING NAVMESH. The player-facing bootstrap
        ///     (<c>PlayerSpawner</c> pre-join) runs long before <c>InitializeWorld</c> wires this stream and adopted
        ///     the standing terrains, so it queues 0 tiles, gives up, and nothing asks again: a loaded world raises
        ///     no ContentReady event, and the per-tile handler only fires on one. This burst is the ask that closes
        ///     that gap. <c>RebuildAllDeployedTilesInPlayerScene</c> already does the cache preload before the
        ///     nearest-N enqueue, so the burst registers cached bakes first and falls back to real bakes only for
        ///     tiles without a cache entry.
        /// </remarks>
        private void RequestBootstrapBurstAfterStreamConfigured()
        {
            var hasFocus = TryResolveBootstrapFocus(out var focus);
            Debug.Log(
                "[NavMeshBake] stream configured; bootstrap burst requested focus="
                + (hasFocus ? focus.x.ToString("0.#") + "," + focus.z.ToString("0.#") : "none"),
                this);

            if (!isActiveAndEnabled) return;
            StartCoroutine(BootstrapBurstAfterStreamConfigured(hasFocus ? focus : (Vector3?)null));
        }

        private IEnumerator BootstrapBurstAfterStreamConfigured(Vector3? focus)
        {
            // AFTER ADOPTION, NOT BEFORE. Adoption runs in the backend session coroutine
            // (WorldBuilderService.RuntimeSession.cs:55), started from WorldManager.Initialization.cs:158 - the
            // same call chain, so it can land after _this_ wiring call (WorldManager.Initialization.cs:124-128).
            // One frame puts the burst behind that registration; otherwise it would recompute the queue against
            // a catalog with no adopted tiles yet and ask nothing.
            yield return null;

            if (!IsDrivingRuntimeNavMesh || worldTileStream == null) yield break;
            RebuildAllDeployedTilesInPlayerScene(focus);
            MarkRuntimeNavMeshReady();
        }

        /// <summary>
        ///     The spawn/player focus if it can be read without a scene search; false when neither is known yet.
        /// </summary>
        private bool TryResolveBootstrapFocus(out Vector3 focus)
        {
            focus = default;

            if (playerSpawner != null)
            {
                focus = playerSpawner.SpawnedPlayer != null
                    ? playerSpawner.SpawnedPlayer.transform.position
                    : playerSpawner.transform.position;
                return true;
            }

            var playerUnit = UnitManager.HasInstance ? UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player) : null;
            if (playerUnit == null) return false;

            focus = playerUnit.transform.position;
            return true;
        }

        private void SubscribeWorldTileStream()
        {
            if (worldTileStream == null || _subscribedWorldTileStream) return;
            worldTileStream.TileStateChanged += HandleWorldTileStateChanged;
            worldTileStream.BeforeTileReset += HandleWorldTileBeforeReset;
            _subscribedWorldTileStream = true;
        }

        private void UnsubscribeWorldTileStream()
        {
            if (!_subscribedWorldTileStream || worldTileStream == null)
            {
                _subscribedWorldTileStream = false;
                return;
            }

            worldTileStream.TileStateChanged -= HandleWorldTileStateChanged;
            worldTileStream.BeforeTileReset -= HandleWorldTileBeforeReset;
            _subscribedWorldTileStream = false;
        }

        private void HandleWorldTileStateChanged(WorldTileTransition transition)
        {
            if (!IsDrivingRuntimeNavMesh) return;
            if (!IsWorldSessionStateForNavMeshWork()) return;
            // When a road system is present, wait for RoadsApplied so navmesh includes road colliders.
            if (roadSystem != null) return;
            if (transition.Current != WorldTileState.ContentReady) return;
            if (transition.Tile.Terrain == null || transition.Tile.Terrain.terrainData == null) return;

            QueueTileBake(transition.Tile);
        }

        private void HandleWorldTileBeforeReset(WorldTileInfo tile)
        {
            if (!IsDrivingRuntimeNavMesh) return;
            if (!IsWorldSessionStateForNavMeshWork()) return;
            RemoveTile(tile.Coord);
        }

        private void HandleRoadsApplied(WorldTileInfo tile)
        {
            if (!IsDrivingRuntimeNavMesh) return;
            if (!IsWorldSessionStateForNavMeshWork()) return;
            if (tile.Terrain == null || tile.Terrain.terrainData == null) return;

            if (tile.Terrain.gameObject != null)
            {
                var tileScene = tile.Terrain.gameObject.scene;
                if (!_ownerScene.IsValid()) _ownerScene = tileScene;
                if (_ownerScene.IsValid() && tileScene != _ownerScene)
                {
                    LogSceneMismatch("roads-applied enqueue", tileScene);
                    return;
                }
            }

            QueueTileBake(tile);
        }

        private void RebindNearbyUnitsAfterWorldTileBaked(WorldTileInfo tile)
        {
            if (!UnitManager.HasInstance) return;

            var rect = tile.WorldRectXZ;
            var center = new Vector3(rect.center.x, 0f, rect.center.y);
            var searchRadius = Mathf.Max(rect.width, rect.height) * 0.5f + 10f;
            var unitBuffer = new List<Unit>(16);
            var nearbyUnits = UnitManager.Instance.FindNearbyUnits(center, searchRadius, unitBuffer);

            for (var i = 0; i < nearbyUnits.Count; i++)
            {
                var unit = nearbyUnits[i];
                if (unit == null) continue;

                var pos = unit.transform.position;
                if (!rect.Contains(new Vector2(pos.x, pos.z))) continue;
                if (!unit.TryGetComponent<UnitController>(out var controller)) continue;
                if (controller.AgentIsOnNavMesh) continue;
                if (!UnitNavUtils.IsNavMeshReadyAt(pos)) continue;
                controller.TryEnableAgentOnNavMesh();
            }
        }
    }
}
