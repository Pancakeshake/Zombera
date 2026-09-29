using UnityEngine;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>
        /// True when NavMesh is sampled near the position and no tile bake is pending for that location.
        /// </summary>
        public bool IsNavMeshReadyNear(Vector3 worldPosition)
        {
            if (!IsDrivingRuntimeNavMesh) return true;
            if (!float.IsFinite(worldPosition.x) || !float.IsFinite(worldPosition.z)) return false;

            if (TryFindTileAtWorldPosition(worldPosition, out _, out var coord)
                && IsTileNavMeshWorkPending(coord))
                return false;

            if (TryFindTileAtWorldPosition(worldPosition, out _, out coord)
                && !_tiles.ContainsKey(coord))
                return false;

            return UnitNavUtils.IsNavMeshReadyAt(worldPosition);
        }

        private bool IsTileNavMeshWorkPending(WorldTileCoord coord)
        {
            return _pendingTileBakeSet.Contains(coord)
                   || _pendingAsyncTileBakes.ContainsKey(coord)
                   || _pendingTileByCoord.ContainsKey(coord);
        }

        /// <summary>
        ///     True when the TILE under a world position has nothing left to do, and explains the answer.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS NOT <see cref="IsNavMeshReadyNear" />. That method asks "can an agent stand exactly here",
        ///     which requires the NavMesh to be within 1.5 m of the query point - correct as an agent-placement test,
        ///     but unusable as a loading gate. The loading stage drives its rebuild burst from the same position it
        ///     asks about, so a gate that fails for a reason the burst cannot fix never opens: measured, the stage
        ///     burned its whole 45 s timeout while re-queueing the same nine tiles 52 times, with 471 cache hits and
        ///     zero misses.
        ///     <para>
        ///         This asks the question the stage can actually act on and complete: is the tile containing that
        ///         position baked, or is a bake for it still in flight? A tile that is not on the stream at all is
        ///         reported settled rather than pending, because there is no work to wait for - gating forever on a
        ///         tile that will never exist is the failure this replaces.
        ///     </para>
        ///     <para>
        ///         <paramref name="reason" /> is for the loading screen and the stage log; it is the difference
        ///         between "still working" and "waiting for something that will never arrive".
        ///     </para>
        /// </remarks>
        public bool IsNavMeshTileSettledAt(Vector3 worldPosition, out string reason)
        {
            if (!IsDrivingRuntimeNavMesh)
            {
                reason = "service-inactive";
                return true;
            }

            if (!float.IsFinite(worldPosition.x) || !float.IsFinite(worldPosition.z))
            {
                reason = "focus-not-finite";
                return false;
            }

            if (!TryFindTileAtWorldPosition(worldPosition, out _, out var coord))
            {
                reason = "no-tile";
                return true;
            }

            if (IsTileNavMeshWorkPending(coord))
            {
                reason = "pending";
                return false;
            }

            if (_tiles.ContainsKey(coord))
            {
                reason = "settled";
                return true;
            }

            reason = "not-registered";
            return false;
        }

        private bool TryFindTileAtWorldPosition(
            Vector3 worldPosition,
            out WorldTileInfo tile,
            out WorldTileCoord coord)
        {
            tile = default;
            coord = default;
            var xz = new Vector2(worldPosition.x, worldPosition.z);

            foreach (var kvp in _pendingTileByCoord)
            {
                var candidate = kvp.Value;
                if (!candidate.WorldRectXZ.Contains(xz)) continue;

                tile = candidate;
                coord = kvp.Key;
                return true;
            }

            if (worldTileStream == null) return false;

            _streamTileScratch.Clear();
            worldTileStream.CopyTilesAtOrAbove(WorldTileState.TerrainReady, _streamTileScratch);
            for (var i = 0; i < _streamTileScratch.Count; i++)
            {
                var candidate = _streamTileScratch[i];
                if (!candidate.WorldRectXZ.Contains(xz)) continue;

                tile = candidate;
                coord = candidate.Coord;
                return true;
            }

            return false;
        }
    }
}
