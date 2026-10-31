// HouseWallBreachHost.Rebake.cs
// Tile/rebake half of HouseWallBreachHost, split out so the owner file stays under the repo's 500-line limit.
// One rebake per TILE, not one per edge, is the rule: HouseWallBreachRules.BatchByTile unions the breached-edge
// boxes per tile and this file submits exactly one RequestRegionRebake for each batch.

using UnityEngine;
using Zombera.NavMeshRegions;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Building.Navigation
{
    public sealed partial class HouseWallBreachHost
    {
        private int RequestRebakesPerTile()
        {
            if (_boxes.Count == 0) return 0;

            TryGetTileGeometry(out var originX, out var originZ, out var tileSize);
            var count = HouseWallBreachRules.BatchByTile(_boxes, originX, originZ, tileSize, _batches);
            if (count > MaxRebakesPerApply)
            {
                if (!_rebakeCapLogged)
                {
                    _rebakeCapLogged = true;
                    Debug.LogWarning("[HouseWallBreach] " + count + " tile batches exceed the cap of " +
                                     MaxRebakesPerApply + "; only the first " + MaxRebakesPerApply +
                                     " are rebaked.", this);
                }

                count = MaxRebakesPerApply;
            }

            var requests = 0;
            for (var i = 0; i < count; i++)
            {
                if (RequestRebake(ToBounds(_batches[i])) >= 0) requests++;
            }

            _batches.Clear();
            return requests;
        }

        private int RequestRebake(Bounds bounds)
        {
            var service = ResolveService();
            if (service == null) return -1;

            return service.RequestRegionRebake(bounds, NavMeshRegionReason.Structure);
        }

        private StreamingNavMeshTileService ResolveService()
        {
            if (_service != null && _service.isActiveAndEnabled && _service.IsDrivingRuntimeNavMesh) return _service;

            _service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
            return _service;
        }

        private static Bounds ToBounds(HouseWallBreachTileBatch batch)
        {
            var size = new Vector3(
                Mathf.Max(MinRebakeSizeMeters, batch.MaxX - batch.MinX),
                Mathf.Max(MinRebakeSizeMeters, batch.MaxY - batch.MinY),
                Mathf.Max(MinRebakeSizeMeters, batch.MaxZ - batch.MinZ));
            var center = new Vector3(
                batch.MinX + (batch.MaxX - batch.MinX) * 0.5f,
                batch.MinY + (batch.MaxY - batch.MinY) * 0.5f,
                batch.MinZ + (batch.MaxZ - batch.MinZ) * 0.5f);
            return new Bounds(center, size);
        }

        /// <summary>Tile grid of the live session, falling back to the settings constant when no bridge is up.</summary>
        private static void TryGetTileGeometry(out float originX, out float originZ, out float tileSize)
        {
            tileSize = WorldMapSizeSettings.TileSizeMeters;
            originX = 0f;
            originZ = 0f;

            var bridge = WorldTileStreamSourceUtility.FindBridge();
            if (bridge != null)
            {
                var session = bridge.Session;
                if (session.TileSizeMeters > 0f)
                {
                    tileSize = session.TileSizeMeters;
                    originX = session.WorldOriginXZ.x;
                    originZ = session.WorldOriginXZ.y;
                    return;
                }
            }

            if (!ProceduralWorldSession.IsActive) return;

            originX = ProceduralWorldSession.OriginTileX * tileSize;
            originZ = ProceduralWorldSession.OriginTileZ * tileSize;
        }
    }
}
