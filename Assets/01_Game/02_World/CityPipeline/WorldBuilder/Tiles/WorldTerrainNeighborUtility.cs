using System;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder.Tiles
{
    /// <summary>
    ///     Links Unity Terrain neighbors across the catalog and stitches shared heightmap edges
    ///     so LOD seams do not leave cyan slits (ocean / clear color) between tiles.
    ///     <para>
    ///         T: an edge whose destination cells already hold the source values bitwise is not uploaded.
    ///         <c>SyncHeightmap</c> is still issued for every stitched pair, because
    ///         <c>CityPrefabRoadNetworkBuilder.Publishing</c> deliberately bakes highway road beds with
    ///         <c>syncGpu: false</c> and relies on this stitch to flush those delayed writes.
    ///     </para>
    /// </summary>
    public static class WorldTerrainNeighborUtility
    {
        public static void LinkAll(WorldTileCatalog catalog)
        {
            if (catalog?.Session == null)
                return;

            var side = Mathf.Max(1, catalog.Session.TilesPerSide);
            for (var z = 0; z < side; z++)
            {
                for (var x = 0; x < side; x++)
                {
                    if (!TryLive(catalog, x, z, out var terrain))
                        continue;

                    TryLive(catalog, x - 1, z, out var left);
                    TryLive(catalog, x, z + 1, out var top);
                    TryLive(catalog, x + 1, z, out var right);
                    TryLive(catalog, x, z - 1, out var bottom);
                    terrain.SetNeighbors(left, top, right, bottom);
                }
            }
        }

        /// <summary>
        ///     Stitch shared height edges then re-link neighbors. Call after mid-pipeline height writes
        ///     (pads, road stamp, highway beds) so Finalize is not the only seam authority.
        /// </summary>
        public static void StitchAndLink(WorldTileCatalog catalog)
        {
            StitchSharedEdges(catalog);
            LinkAll(catalog);
        }

        /// <summary>
        ///     Copies each tile's east/north edge heights onto the west/south edge of its neighbor.
        ///     Lower-coord tiles own the shared edge so both sides match exactly.
        /// </summary>
        public static void StitchSharedEdges(WorldTileCatalog catalog)
        {
            if (catalog?.Session == null)
                return;

            var side = Mathf.Max(1, catalog.Session.TilesPerSide);
            for (var z = 0; z < side; z++)
            {
                for (var x = 0; x < side; x++)
                {
                    if (!TryLive(catalog, x, z, out var terrain))
                        continue;

                    if (TryLive(catalog, x + 1, z, out var east))
                        StitchEastEdge(terrain, east);
                    if (TryLive(catalog, x, z + 1, out var north))
                        StitchNorthEdge(terrain, north);
                }
            }
        }

        private static bool TryLive(WorldTileCatalog catalog, int x, int z, out Terrain terrain)
        {
            terrain = null;
            if (x < 0 || z < 0)
                return false;
            if (!catalog.TryGetTile(new WorldTileCoord(x, z), out var info))
                return false;
            return WorldTileInfoUtility.TryGetLiveTerrain(info, out terrain);
        }

        private static void StitchEastEdge(Terrain west, Terrain east)
        {
            var westData = west.terrainData;
            var eastData = east.terrainData;
            if (westData == null || eastData == null)
                return;
            if (westData.heightmapResolution != eastData.heightmapResolution)
                return;

            var res = westData.heightmapResolution;
            var edge = westData.GetHeights(res - 1, 0, 1, res);
            var current = eastData.GetHeights(0, 0, 1, res);
            if (!EdgesMatch(edge, current))
                eastData.SetHeights(0, 0, edge);
            eastData.SyncHeightmap();
        }

        private static void StitchNorthEdge(Terrain south, Terrain north)
        {
            var southData = south.terrainData;
            var northData = north.terrainData;
            if (southData == null || northData == null)
                return;
            if (southData.heightmapResolution != northData.heightmapResolution)
                return;

            var res = southData.heightmapResolution;
            var edge = southData.GetHeights(0, res - 1, res, 1);
            var current = northData.GetHeights(0, 0, res, 1);
            if (!EdgesMatch(edge, current))
                northData.SetHeights(0, 0, edge);
            northData.SyncHeightmap();
        }

        /// <summary>True when every destination cell already holds the source value bitwise.</summary>
        private static bool EdgesMatch(float[,] source, float[,] destination)
        {
            if (source == null || destination == null)
                return false;
            if (source.GetLength(0) != destination.GetLength(0) ||
                source.GetLength(1) != destination.GetLength(1))
                return false;

            var rows = source.GetLength(0);
            var cols = source.GetLength(1);
            for (var z = 0; z < rows; z++)
            for (var x = 0; x < cols; x++)
            {
                if (BitConverter.SingleToInt32Bits(source[z, x]) !=
                    BitConverter.SingleToInt32Bits(destination[z, x]))
                    return false;
            }

            return true;
        }
    }
}
