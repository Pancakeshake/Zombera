using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Stamps road corridors into Unity terrains (heights + road alphamap).
    ///     Prefer <see cref="StampRoadsIntoTerrain"/> for one Get/Set per tile.
    ///     <para>W + G stacked: the water guard acts only on cells the road wrote (G) and the upload is
    ///     narrowed to the bounding rect of the cells that still differ (W).</para>
    /// </summary>
    public static partial class RoadTerrainStamper
    {
        private struct StampSampleCtx
        {
            public float TerrainOriginX, TerrainOriginZ;
            public Vector3 TerrainSize;
            public float WidthMeters, SampleStep;
            public Rect TerrainStampRect;
            public int HeightRes, AlphaW, AlphaH;
            public int HeightRadiusX, HeightRadiusZ, AlphaRadiusX, AlphaRadiusZ;
            public float Falloff;
            public float[,] Heights;
            public float[,,] Alphas;
            public int RoadLayer, AlphaLayers;
            public int HeightStartX, HeightStartZ, AlphaStartX, AlphaStartZ;
            public IReadOnlyList<WaterCrossing> SkipBridgeSpans;
            public float SkipRadiusMeters;
            public int RoadId;
            public bool WriteHeights;
        }

        public static void StampRoadIntoTerrain(
            Terrain terrain,
            RoadPolyline road,
            RoadNetworkSettings settings,
            Rect tileQueryRect)
        {
            StampRoadIntoTerrain(terrain, road, settings, tileQueryRect, crossings: null);
        }

        public static void StampRoadIntoTerrain(
            Terrain terrain,
            RoadPolyline road,
            RoadNetworkSettings settings,
            Rect tileQueryRect,
            IReadOnlyList<WaterCrossing> crossings)
        {
            if (road == null) return;
            _singleRoadScratch[0] = road;
            StampRoadsIntoTerrain(terrain, _singleRoadScratch, settings, tileQueryRect, crossings);
        }

        private static readonly RoadPolyline[] _singleRoadScratch = new RoadPolyline[1];

        /// <summary>
        ///     Batches all intersecting roads into one height/alphamap window per terrain.
        ///     Highway corridors that get a later road-bed bake are alphamap-only (heights deferred).
        /// </summary>
        /// <returns>True when the terrain heightmap or alphamap was written.</returns>
        public static bool StampRoadsIntoTerrain(
            Terrain terrain,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            Rect tileQueryRect,
            IReadOnlyList<WaterCrossing> crossings,
            bool alphamapOnlyForHighways = true)
        {
            if (terrain == null || terrain.terrainData == null || roads == null || settings == null ||
                !settings.applyTerrainDeformationAndPaint)
                return false;

            var td = terrain.terrainData;
            var origin = terrain.transform.position;
            var size = td.size;
            var heightRes = td.heightmapResolution;
            var alphaW = td.alphamapWidth;
            var alphaH = td.alphamapHeight;
            var alphaLayers = td.alphamapLayers;
            if (heightRes <= 1 || alphaW <= 1 || alphaH <= 1 || alphaLayers <= 0)
                return false;

            var roadLayer = ResolveRoadLayerIndex(td);
            if (roadLayer < 0) roadLayer = 0;

            // Heights and paint are separate concerns and are gated separately. With the paint switch OFF the
            // corridor is still levelled for the road mesh, but its alphamap is left exactly as the natural
            // surface pass produced it - so the terrain keeps its own colour and only the mesh reads as a road.
            var paintCorridor = settings.paintRoadCorridorTerrain;

            var terrainRect = Rect.MinMaxRect(origin.x, origin.z, origin.x + size.x, origin.z + size.z);
            if (!TryBuildUnionStamp(
                    roads, settings, tileQueryRect, terrainRect, alphamapOnlyForHighways, paintCorridor,
                    out var unionRect, out var anyHeights, out var anyAlphas))
                return false;

            if (!TryBuildSampleRegion(unionRect.xMin, unionRect.xMax, origin.x, size.x, heightRes,
                    out var heightStartX, out var heightWidth) ||
                !TryBuildSampleRegion(unionRect.yMin, unionRect.yMax, origin.z, size.z, heightRes,
                    out var heightStartZ, out var heightHeight))
                return false;

            var alphaStartX = 0;
            var alphaStartZ = 0;
            var alphaWidth = 0;
            var alphaHeight = 0;
            if (paintCorridor &&
                (!TryBuildSampleRegion(unionRect.xMin, unionRect.xMax, origin.x, size.x, alphaW,
                     out alphaStartX, out alphaWidth) ||
                 !TryBuildSampleRegion(unionRect.yMin, unionRect.yMax, origin.z, size.z, alphaH,
                     out alphaStartZ, out alphaHeight)))
                return false;

            var heights = anyHeights
                ? td.GetHeights(heightStartX, heightStartZ, heightWidth, heightHeight)
                : null;
            // A: the window exactly as the terrain held it before this stamp. G needs it to undo clamps on
            // cells the road did not write; W narrows the upload to the cells that differ from it.
            var readHeights = heights != null ? CloneHeights(heights) : null;
            var alphas = anyAlphas
                ? td.GetAlphamaps(alphaStartX, alphaStartZ, alphaWidth, alphaHeight)
                : null;

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var writeHeights = anyHeights &&
                                   !(alphamapOnlyForHighways && road.roadClass == RoadClass.Highway);
                StampOneRoadIntoBuffers(
                    road, settings, tileQueryRect, terrainRect,
                    origin, size, heightRes, alphaW, alphaH, alphaLayers, roadLayer,
                    heightStartX, heightStartZ, alphaStartX, alphaStartZ,
                    heights, alphas, crossings, writeHeights);
            }

            return CommitStampBuffers(
                terrain, td, heights, readHeights, alphas,
                heightStartX, heightStartZ, heightWidth, heightHeight,
                alphaStartX, alphaStartZ);
        }

        private static bool CommitStampBuffers(
            Terrain terrain,
            TerrainData td,
            float[,] heights,
            float[,] readHeights,
            float[,,] alphas,
            int heightStartX,
            int heightStartZ,
            int heightWidth,
            int heightHeight,
            int alphaStartX,
            int alphaStartZ)
        {
            var wrote = false;
            if (heights != null)
            {
                // B: the road stamp's result, before the water guard runs (G).
                var stampedHeights = CloneHeights(heights);
                var guardLowered = TerrainHeightFlattener.PrepareHeightmapWrite(
                    terrain, heights, heightStartX, heightStartZ, heightWidth, heightHeight);
                if (guardLowered > 0)
                    RestoreCellsTheRoadDidNotWrite(heights, readHeights, stampedHeights);
                // W: upload only the bounding rect of the cells that still differ from A.
                if (TryResolveChangedWindow(heights, readHeights,
                        out var changedX, out var changedZ, out var changedWidth, out var changedHeight))
                    td.SetHeightsDelayLOD(
                        heightStartX + changedX, heightStartZ + changedZ,
                        SliceHeights(heights, changedX, changedZ, changedWidth, changedHeight));
                wrote = true;
            }

            if (alphas == null)
                return wrote;

            td.SetAlphamaps(alphaStartX, alphaStartZ, alphas);
            return true;
        }

        /// <summary>
        ///     Puts every cell the road stamp left bitwise alone (A == B) back to A, so the water-bed clamp
        ///     only survives where the road actually wrote. <c>PrepareHeightmapWrite</c>'s modified-bounds
        ///     record is deliberately untouched: it is still the window production reported.
        /// </summary>
        private static void RestoreCellsTheRoadDidNotWrite(
            float[,] heights,
            float[,] readHeights,
            float[,] stampedHeights)
        {
            if (readHeights == null || stampedHeights == null)
                return;

            var rows = Math.Min(heights.GetLength(0), readHeights.GetLength(0));
            var cols = Math.Min(heights.GetLength(1), readHeights.GetLength(1));
            for (var z = 0; z < rows; z++)
            {
                for (var x = 0; x < cols; x++)
                {
                    if (!SameBits(readHeights[z, x], stampedHeights[z, x]))
                        continue;
                    heights[z, x] = readHeights[z, x];
                }
            }
        }

        private static float[,] CloneHeights(float[,] heights)
        {
            var rows = heights.GetLength(0);
            var cols = heights.GetLength(1);
            var copy = new float[rows, cols];
            Array.Copy(heights, copy, heights.Length);
            return copy;
        }

        private static bool SameBits(float a, float b) =>
            BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

        /// <summary>Bounding rect of the cells that differ from <paramref name="reference"/>.</summary>
        private static bool TryResolveChangedWindow(
            float[,] heights,
            float[,] reference,
            out int offsetX,
            out int offsetZ,
            out int width,
            out int height)
        {
            offsetX = 0;
            offsetZ = 0;
            width = 0;
            height = 0;
            if (reference == null)
                return false;

            var rows = Math.Min(heights.GetLength(0), reference.GetLength(0));
            var cols = Math.Min(heights.GetLength(1), reference.GetLength(1));
            var minX = int.MaxValue;
            var minZ = int.MaxValue;
            var maxX = -1;
            var maxZ = -1;
            for (var z = 0; z < rows; z++)
            {
                for (var x = 0; x < cols; x++)
                {
                    if (SameBits(heights[z, x], reference[z, x]))
                        continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (z < minZ) minZ = z;
                    if (z > maxZ) maxZ = z;
                }
            }

            if (maxX < minX || maxZ < minZ)
                return false;

            offsetX = minX;
            offsetZ = minZ;
            width = maxX - minX + 1;
            height = maxZ - minZ + 1;
            return true;
        }

        private static float[,] SliceHeights(float[,] heights, int offsetX, int offsetZ, int width, int height)
        {
            var slice = new float[height, width];
            for (var z = 0; z < height; z++)
            for (var x = 0; x < width; x++)
                slice[z, x] = heights[offsetZ + z, offsetX + x];
            return slice;
        }
    }
}
