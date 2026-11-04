#if UNITY_EDITOR
// LandscapingL3Probe.Session.Adopted.cs
// Tile resolution for the two worlds this probe must run in. A catalog session picks the nearest
// ContentReady tile as before; the SHIPPED Boot session never produces one (terrains are ADOPTED at
// TerrainReady), so it falls back to the active terrain under/nearest the player, mapped to its grid
// coordinate with the same rounding TerrainAdoption uses. It records which trigger the runtime would use.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Landscaping;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Landscaping;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        internal const string TriggerCatalog = "catalog";
        internal const string TriggerAdopted = "adopted";

        /// <summary>Landscaping's tile frame assumes the session starts at XZ 0,0 to within this many metres.</summary>
        internal const float SupportedOriginToleranceM = LandscapingRuntime.SupportedOriginToleranceM;

        private static string _triggerPath = TriggerAdopted;

        /// <summary>
        ///     Reads and records the session frame BEFORE anything is written. `WorldSampleGrid` maps metres
        ///     to tiles absolutely (tile = floor(x / 1000)); a non-zero origin would put the dig on a different
        ///     tile than the adopted/streamed terrain, so the probe refuses to run at all.
        /// </summary>
        private static bool TryResolveWorldFrame(WorldTileStreamSource stream, out string reason)
        {
            reason = null;
            WorldMapSession session = stream.Session;
            _lastResolved = new ResolvedSession
            {
                worldOriginX = session.WorldOriginXZ.x,
                worldOriginZ = session.WorldOriginXZ.y,
                tilesPerSide = session.TilesPerSide,
                tileSizeMeters = session.TileSizeMeters > 0f
                    ? session.TileSizeMeters
                    : LandscapeConstants.TileSizeMeters
            };
            if (LandscapingRuntime.IsSupportedOrigin(_lastResolved.worldOriginX, _lastResolved.worldOriginZ))
                return true;

            reason = "world origin non-zero; landscaping frame assumes 0,0 (origin=" +
                     F(_lastResolved.worldOriginX) + "," + F(_lastResolved.worldOriginZ) + " m, " +
                     "tilesPerSide=" + _lastResolved.tilesPerSide +
                     ", tileSize=" + F(_lastResolved.tileSizeMeters) + " m).";
            return false;
        }

        /// <summary>Catalog first, then the adopted-scene fallback. Fills _terrain/_data/_tileX/_tileZ.</summary>
        private static bool ResolveTile(WorldTileStreamSource stream, out int tileCount, out float distanceM,
                                        out string reason)
        {
            reason = null;
            distanceM = 0f;
            var tiles = new List<WorldTileInfo>(64);
            stream.CopyTilesAtOrAbove(WorldTileState.ContentReady, tiles);
            tileCount = tiles.Count;
            if (tiles.Count > 0 && TryChooseCatalogTile(tiles, out distanceM))
            {
                _triggerPath = TriggerCatalog;
                return true;
            }

            return TryChooseAdoptedTile(stream, out distanceM, out reason);
        }

        private static bool TryChooseCatalogTile(List<WorldTileInfo> tiles, out float distanceM)
        {
            distanceM = 0f;
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < tiles.Count; i++)
            {
                if (!WorldTileInfoUtility.TryGetLiveTerrain(tiles[i], out var terrain))
                    continue;
                var rect = tiles[i].WorldRectXZ;
                var dx = Mathf.Max(rect.xMin - _player.x, 0f, _player.x - rect.xMax);
                var dz = Mathf.Max(rect.yMin - _player.z, 0f, _player.z - rect.yMax);
                var distance = dx * dx + dz * dz;
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = i;
            }

            if (best < 0)
                return false;

            var chosen = tiles[best];
            if (!WorldTileInfoUtility.TryGetLiveTerrain(chosen, out _terrain) || _terrain.terrainData == null)
                return false;

            _data = _terrain.terrainData;
            _tileX = chosen.Coord.X;
            _tileZ = chosen.Coord.Z;
            distanceM = Mathf.Sqrt(bestDistance);
            return true;
        }

        /// <summary>
        ///     Adopted fallback: the active terrain nearest the player, inside the session bounds. Its tile
        ///     comes from the terrain ORIGIN (not its centre): the grid is exact tile multiples from the
        ///     session origin, which is the rule TerrainAdoption adopts under.
        /// </summary>
        private static bool TryChooseAdoptedTile(WorldTileStreamSource stream, out float distanceM,
                                                 out string reason)
        {
            distanceM = 0f;
            reason = null;
            WorldMapSession session = stream.Session;
            if (session.TilesPerSide <= 0)
            {
                reason = "no ContentReady world tile and the session has no tile grid.";
                return false;
            }

            Terrain best = null;
            var bestDistance = float.MaxValue;
            var terrains = Terrain.activeTerrains;
            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null)
                    continue;

                var position = terrain.transform.position;
                var size = terrain.terrainData.size;
                if (!session.WorldBoundsXZ.Contains(new Vector2(position.x + size.x * 0.5f,
                                                               position.z + size.z * 0.5f)))
                    continue;

                var dx = Mathf.Max(position.x - _player.x, 0f, _player.x - (position.x + size.x));
                var dz = Mathf.Max(position.z - _player.z, 0f, _player.z - (position.z + size.z));
                var distance = dx * dx + dz * dz;
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = terrain;
            }

            if (best == null)
            {
                reason = "no ContentReady world tile and no active adopted terrain inside the session bounds.";
                return false;
            }

            var origin = session.WorldOriginXZ;
            var tileSize = session.TileSizeMeters > 0f
                ? session.TileSizeMeters
                : LandscapeConstants.TileSizeMeters;
            var bestPosition = best.transform.position;
            LandscapeTileMapping.FromTerrainOrigin(bestPosition.x, bestPosition.z, origin.x, origin.y, tileSize,
                                                  out _tileX, out _tileZ);
            if (_tileX < 0 || _tileZ < 0 || _tileX >= session.TilesPerSide || _tileZ >= session.TilesPerSide)
            {
                reason = "the nearest adopted terrain sits off the session grid (" + _tileX + "," + _tileZ + ").";
                return false;
            }

            _terrain = best;
            _data = best.terrainData;
            distanceM = Mathf.Sqrt(bestDistance);
            return true;
        }
    }
}
#endif
