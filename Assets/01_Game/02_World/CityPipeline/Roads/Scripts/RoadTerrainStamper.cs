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
            public float TerrainWorldY;
            public float BankExtensionMeters;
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

            /// <summary>The road class of the sample, so the counters can separate highway work.</summary>
            public RoadClass RoadClass;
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
            bool alphamapOnlyForHighways = true,
            RampEmbankmentGuard embankmentGuard = null)
        {
            if (!TryResolveStampTerrain(terrain, roads, settings, out var td))
                return false;

            var origin = terrain.transform.position;
            var size = td.size;
            if (!TryReadStampDimensions(
                    td, settings, out var heightRes, out var alphaW, out var alphaH, out var alphaLayers,
                    out var roadLayer, out var paintCorridor))
                return false;

            var terrainRect = Rect.MinMaxRect(origin.x, origin.z, origin.x + size.x, origin.z + size.z);
            if (!TryBuildUnionStamp(
                    roads, settings, tileQueryRect, terrainRect, alphamapOnlyForHighways, paintCorridor,
                    crossings, out var unionRect, out var anyHeights, out var anyAlphas))
                return false;

            if (!TryResolveSampleRegions(
                    unionRect, origin, size, heightRes, alphaW, alphaH, paintCorridor,
                    out var heightStartX, out var heightStartZ, out var heightWidth, out var heightHeight,
                    out var alphaStartX, out var alphaStartZ, out var alphaWidth, out var alphaHeight))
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

            StampRoadCorridors(
                roads, settings, tileQueryRect, terrainRect,
                origin, size, heightRes, alphaW, alphaH, alphaLayers, roadLayer,
                heightStartX, heightStartZ, alphaStartX, alphaStartZ,
                heights, alphas, crossings, alphamapOnlyForHighways, anyHeights);

            var rampMask = heights != null ? new bool[heightHeight, heightWidth] : null;
            if (heights != null && crossings != null && crossings.Count > 0)
            {
                StampRampEmbankments(
                    heights, readHeights, origin, size, heightRes,
                    heightStartX, heightStartZ, settings, crossings, embankmentGuard, rampMask);
            }

            return CommitStampBuffers(
                terrain, td, heights, readHeights, alphas,
                heightStartX, heightStartZ, heightWidth, heightHeight,
                alphaStartX, alphaStartZ, rampMask);
        }

        /// <summary>Guard plus the one <see cref="TerrainData"/> read the stamp works from.</summary>
        private static bool TryResolveStampTerrain(
            Terrain terrain,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            out TerrainData td)
        {
            td = null;
            if (terrain == null || terrain.terrainData == null || roads == null || settings == null ||
                !settings.applyTerrainDeformationAndPaint)
                return false;

            td = terrain.terrainData;
            return true;
        }

        /// <summary>Resolution, road layer and paint gate of the tile; false when the tile carries no writable map.</summary>
        private static bool TryReadStampDimensions(
            TerrainData td,
            RoadNetworkSettings settings,
            out int heightRes,
            out int alphaW,
            out int alphaH,
            out int alphaLayers,
            out int roadLayer,
            out bool paintCorridor)
        {
            heightRes = td.heightmapResolution;
            alphaW = td.alphamapWidth;
            alphaH = td.alphamapHeight;
            alphaLayers = td.alphamapLayers;
            roadLayer = 0;
            paintCorridor = false;
            if (heightRes <= 1 || alphaW <= 1 || alphaH <= 1 || alphaLayers <= 0)
                return false;

            roadLayer = ResolveRoadLayerIndex(td);
            if (roadLayer < 0) roadLayer = 0;

            // Heights and paint are separate concerns and are gated separately. With the paint switch OFF the
            // corridor is still levelled for the road mesh, but its alphamap is left exactly as the natural
            // surface pass produced it - so the terrain keeps its own colour and only the mesh reads as a road.
            paintCorridor = settings.paintRoadCorridorTerrain;
            return true;
        }

        /// <summary>Height and (when painting) alphamap sample windows for the stamp's union rect.</summary>
        private static bool TryResolveSampleRegions(
            Rect unionRect,
            Vector3 origin,
            Vector3 size,
            int heightRes,
            int alphaW,
            int alphaH,
            bool paintCorridor,
            out int heightStartX,
            out int heightStartZ,
            out int heightWidth,
            out int heightHeight,
            out int alphaStartX,
            out int alphaStartZ,
            out int alphaWidth,
            out int alphaHeight)
        {
            heightStartX = 0;
            heightStartZ = 0;
            heightWidth = 0;
            heightHeight = 0;
            alphaStartX = 0;
            alphaStartZ = 0;
            alphaWidth = 0;
            alphaHeight = 0;
            if (!TryBuildSampleRegion(unionRect.xMin, unionRect.xMax, origin.x, size.x, heightRes,
                    out heightStartX, out heightWidth) ||
                !TryBuildSampleRegion(unionRect.yMin, unionRect.yMax, origin.z, size.z, heightRes,
                    out heightStartZ, out heightHeight))
                return false;

            if (paintCorridor &&
                (!TryBuildSampleRegion(unionRect.xMin, unionRect.xMax, origin.x, size.x, alphaW,
                     out alphaStartX, out alphaWidth) ||
                 !TryBuildSampleRegion(unionRect.yMin, unionRect.yMax, origin.z, size.z, alphaH,
                     out alphaStartZ, out alphaHeight)))
                return false;
            return true;
        }

        /// <summary>Writes every road corridor into the fetched height/alphamap buffers.</summary>
        private static void StampRoadCorridors(
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            Rect tileQueryRect,
            Rect terrainRect,
            Vector3 origin,
            Vector3 size,
            int heightRes,
            int alphaW,
            int alphaH,
            int alphaLayers,
            int roadLayer,
            int heightStartX,
            int heightStartZ,
            int alphaStartX,
            int alphaStartZ,
            float[,] heights,
            float[,,] alphas,
            IReadOnlyList<WaterCrossing> crossings,
            bool alphamapOnlyForHighways,
            bool anyHeights)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                // A highway's heights belong to the road-bed bake, EXCEPT where a walked ramp crosses it. The
                // ramp is no longer written by the circle pass at all: the cell-wise embankment pass below owns
                // every ramp cell, so there is exactly one writer and no last-write-wins wobble. A non-highway
                // road keeps its normal corridor write; the embankment overwrites only the ramp cells.
                var rampOnly = alphamapOnlyForHighways && road.roadClass == RoadClass.Highway;
                var writeHeights = anyHeights && !rampOnly;
                StampOneRoadIntoBuffers(
                    road, settings, tileQueryRect, terrainRect,
                    origin, size, heightRes, alphaW, alphaH, alphaLayers, roadLayer,
                    heightStartX, heightStartZ, alphaStartX, alphaStartZ,
                    heights, alphas, crossings, writeHeights);
            }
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
            int alphaStartZ,
            bool[,] rampMask)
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
                // THE EMBANKMENT OWNS ITS CELLS. The water guard is a safety net for ground a road write should
                // not lift into a channel; the ramp carriageway is the roadbed itself and the guard's coarse
                // water raster would otherwise clamp the joint 11 m below its own deck. Only the side slope is
                // capped by the guard (RampEmbankmentGuard), so restore the cells the embankment actually wrote.
                RestoreRampCells(heights, stampedHeights, rampMask);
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

        /// <summary>Puts every cell the cell-wise embankment wrote back after the water guard has run.</summary>
        private static void RestoreRampCells(
            float[,] heights,
            float[,] stampedHeights,
            bool[,] rampMask)
        {
            if (heights == null || stampedHeights == null || rampMask == null)
                return;

            var rows = Math.Min(heights.GetLength(0), Math.Min(stampedHeights.GetLength(0), rampMask.GetLength(0)));
            var cols = Math.Min(heights.GetLength(1), Math.Min(stampedHeights.GetLength(1), rampMask.GetLength(1)));
            for (var z = 0; z < rows; z++)
            for (var x = 0; x < cols; x++)
            {
                if (rampMask[z, x])
                    heights[z, x] = stampedHeights[z, x];
            }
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
