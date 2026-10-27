using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    /// <summary>
    ///     Runtime tile-activation hook for the NavMesh service.
    ///     <para>
    ///     Scope: expose a single-tile rebake request that re-uses the service's existing private
    ///     <c>QueueTileBake</c> path. It adds no bake logic, no scheduling and no stream subscription - it only
    ///     validates the request against the tile stream the service already holds and enqueues the tile.
    ///     </para>
    /// </summary>
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>
        ///     Re-queues one world tile through the existing private QueueTileBake path (a baked tile is replaced; the
        ///     cache is tried first). Returns false when the service has no tile stream, the tile is unknown, or its
        ///     terrain is missing/inactive. Gated exactly like other runtime world work (LoadingWorld/Playing/Paused).
        /// </summary>
        public bool RequestTileRebake(WorldTileCoord coord)
        {
            if (worldTileStream == null) return false;
            if (!worldTileStream.TryGetTile(coord, out var tile)) return false;
            if (tile.Terrain == null) return false;
            if (!tile.Terrain.gameObject.activeInHierarchy) return false;
            if (!IsWorldSessionStateForNavMeshWork()) return false;

            QueueTileBake(tile);
            return true;
        }
    }
}
