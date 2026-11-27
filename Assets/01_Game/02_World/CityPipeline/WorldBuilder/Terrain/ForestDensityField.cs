using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Regional canopy fraction per planning cell, driven by dominant biome, slope,
    ///     distance to water and distance to roads. Zero on water, pads and road corridors.
    ///     The offline gate reads the scatter this field feeds; it never rebuilds the formula.
    /// </summary>
    public sealed class ForestDensityField
    {
        private const float MaxDistanceMeters = 4000f;
        private const float DiagonalStep = 1.41421356f;

        public int Width { get; }
        public int Height { get; }
        public float CellSizeMeters { get; }
        public Vector2 OriginXZ { get; }
        public float[] Canopy01 { get; }
        /// <summary>Cells cleared for a road corridor (width/2 + settings clearance).</summary>
        public bool[] RoadCells { get; }
        /// <summary>Cells inside a city pad plus its clearance.</summary>
        public bool[] PadCells { get; }
        /// <summary>Cells whose hydrology depth is above the water threshold.</summary>
        public bool[] WaterCells { get; }

        private ForestDensityField(int width, int height, float cellSizeMeters, Vector2 originXZ,
            float[] canopy01, bool[] roadCells, bool[] padCells, bool[] waterCells)
        {
            Width = width;
            Height = height;
            CellSizeMeters = cellSizeMeters;
            OriginXZ = originXZ;
            Canopy01 = canopy01;
            RoadCells = roadCells;
            PadCells = padCells;
            WaterCells = waterCells;
        }

        public static ForestDensityField Build(
            BiomeField biomes,
            HydrologyPlan hydrology,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<RoadPolyline> roads,
            int seed,
            ForestDensitySettings settings,
            LandformField landforms = null)
        {
            if (biomes == null)
                return null;

            if (settings == null)
                settings = new ForestDensitySettings();

            var width = biomes.Width;
            var height = biomes.Height;
            var count = width * height;
            var cellSize = hydrology != null && hydrology.CellSizeMeters > 0.01f
                ? hydrology.CellSizeMeters
                : 15f;
            var origin = hydrology != null ? hydrology.OriginXZ : Vector2.zero;
            var canopy = new float[count];
            var padMask = BuildPadMask(pads, width, height, cellSize, origin, settings.PadClearanceMeters);
            var roadMask = BuildRoadMask(roads, width, height, cellSize, origin, settings.RoadClearanceMeters);
            var roadDistance = BuildDistanceMeters(roadMask, width, height, cellSize);
            var waterMask = BuildWaterMask(hydrology, width, height, settings.WaterDepthMeters);
            var hydrologyAligned = hydrology != null && hydrology.Width == width && hydrology.Height == height;
            var riparianDistance = BuildDistanceMeters(BuildWaterClassMask(hydrology, hydrologyAligned, count, false), width, height, cellSize);
            var oceanDistance = BuildDistanceMeters(BuildWaterClassMask(hydrology, hydrologyAligned, count, true), width, height, cellSize);
            var heights = landforms != null && landforms.Width == width && landforms.Height == height ? landforms.WorldHeights : null;

            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = z * width + x;
                    if (padMask[i])
                        continue;
                    if (hydrologyAligned && hydrology.DepthMeters[i] > settings.WaterDepthMeters)
                        continue;

                    var biomeIndex = biomes.DominantBiomeIndex[i];
                    if (biomeIndex < 0 || biomeIndex >= biomes.BiomeStableIds.Length)
                        continue;

                    var slope = i < biomes.Slope.Length ? biomes.Slope[i] : 0f;
                    var stableId = biomes.BiomeStableIds[biomeIndex];
                    var baseCover = Mathf.Max(Mathf.Max(settings.BaseCoverFor(stableId), settings.SteepCoverFor(stableId, slope)),
                        Mathf.Max(settings.RiparianCoverFor(stableId, riparianDistance[i]), settings.MontaneCoverFor(stableId)));
                    if (heights != null)
                        baseCover *= settings.TreelineFactor(heights[i]);
                    if (baseCover <= 0f)
                        continue;

                    var waterDistance = hydrologyAligned ? hydrology.DistanceToWaterMeters[i] : 0f;
                    canopy[i] = Mathf.Clamp01(baseCover
                        * settings.CoastFactor(oceanDistance[i])
                        * SlopeFactor(slope, settings)
                        * MoistureFactor(waterDistance, settings)
                        * RoadFactor(roadDistance[i], settings)
                        * Patch(x, z, seed)
                        * Noise(x, z));
                }
            }

            return new ForestDensityField(width, height, cellSize, origin, canopy, roadMask, padMask, waterMask);
        }

        private static bool[] BuildWaterMask(HydrologyPlan hydrology, int width, int height, float threshold)
        {
            var mask = new bool[width * height];
            if (hydrology == null || hydrology.Width != width || hydrology.Height != height)
                return mask;

            for (var i = 0; i < mask.Length; i++)
                mask[i] = hydrology.DepthMeters[i] > threshold;
            return mask;
        }

        private static bool[] BuildWaterClassMask(HydrologyPlan hydrology, bool aligned, int count, bool ocean)
        {
            var mask = new bool[count];
            if (!aligned || hydrology.WaterClass == null)
                return mask;

            for (var i = 0; i < count; i++)
            {
                var water = hydrology.WaterClass[i];
                mask[i] = ocean ? water == WorldWaterClass.Ocean : water == WorldWaterClass.Lake || water == WorldWaterClass.River;
            }

            return mask;
        }

        public float SampleWorld(Vector2 worldXZ)
        {
            var x = Mathf.FloorToInt((worldXZ.x - OriginXZ.x) / CellSizeMeters);
            var z = Mathf.FloorToInt((worldXZ.y - OriginXZ.y) / CellSizeMeters);
            if (x < 0 || z < 0 || x >= Width || z >= Height)
                return 0f;
            return Canopy01[z * Width + x];
        }

        private static float SlopeFactor(float slopeDegrees, ForestDensitySettings settings)
        {
            if (slopeDegrees <= settings.SlopeFullDegrees)
                return 1f;
            var t = Mathf.InverseLerp(settings.SlopeFullDegrees, settings.SlopeZeroDegrees, slopeDegrees);
            return Mathf.Lerp(1f, settings.MinimumSlopeFactor, t);
        }

        private static float MoistureFactor(float distanceMeters, ForestDensitySettings settings)
        {
            var reach = Mathf.Max(1f, settings.MoistureFullDistanceMeters);
            return settings.MoistureFloor + (1f - settings.MoistureFloor) * Mathf.Exp(-distanceMeters / reach);
        }

        private static float RoadFactor(float distanceMeters, ForestDensitySettings settings)
        {
            return 0.55f + 0.45f * Mathf.Clamp01(distanceMeters / Mathf.Max(1f, settings.RoadRampMeters));
        }

        private static float Patch(int x, int z, int seed)
        {
            var phase = seed;
            return 0.72f
                + 0.18f * Mathf.Sin(x * 0.010f + phase) * Mathf.Sin(z * 0.012f - phase)
                + 0.10f * Mathf.Sin(x * 0.027f - z * 0.019f + phase * 2f);
        }

        private static float Noise(int x, int z)
        {
            var hash = unchecked((uint)(x * 374761393 + z * 668265263));
            hash = unchecked((hash ^ (hash >> 13)) * 1274126177u);
            return 0.88f + 0.12f * ((hash >> 8) & 255u) / 255f;
        }

        private static bool[] BuildPadMask(
            IReadOnlyList<CityFlattenPad> pads,
            int width,
            int height,
            float cellSize,
            Vector2 origin,
            float clearance)
        {
            var mask = new bool[width * height];
            if (pads == null)
                return mask;

            for (var p = 0; p < pads.Count; p++)
            {
                var pad = pads[p];
                if (pad == null)
                    continue;

                var bounds = pad.PlateauBoundsXZ;
                var x0 = Mathf.Max(0, Mathf.FloorToInt((bounds.xMin - clearance - origin.x) / cellSize));
                var x1 = Mathf.Min(width - 1, Mathf.CeilToInt((bounds.xMax + clearance - origin.x) / cellSize));
                var z0 = Mathf.Max(0, Mathf.FloorToInt((bounds.yMin - clearance - origin.y) / cellSize));
                var z1 = Mathf.Min(height - 1, Mathf.CeilToInt((bounds.yMax + clearance - origin.y) / cellSize));
                for (var z = z0; z <= z1; z++)
                {
                    for (var x = x0; x <= x1; x++)
                        mask[z * width + x] = true;
                }
            }

            return mask;
        }

        private static bool[] BuildRoadMask(
            IReadOnlyList<RoadPolyline> roads,
            int width,
            int height,
            float cellSize,
            Vector2 origin,
            float clearance)
        {
            var mask = new bool[width * height];
            if (roads == null)
                return mask;

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var half = Mathf.Max(1f, road.widthMeters * 0.5f + clearance);
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    StampRoadSegment(mask, width, height, cellSize, origin,
                        road.pointsXZ[i - 1], road.pointsXZ[i], half);
            }

            return mask;
        }

        private static void StampRoadSegment(
            bool[] mask,
            int width,
            int height,
            float cellSize,
            Vector2 origin,
            Vector2 a,
            Vector2 b,
            float half)
        {
            var x0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - half - origin.x) / cellSize));
            var x1 = Mathf.Min(width - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + half - origin.x) / cellSize));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - half - origin.y) / cellSize));
            var z1 = Mathf.Min(height - 1, Mathf.CeilToInt((Mathf.Max(a.y, b.y) + half - origin.y) / cellSize));
            var halfSq = half * half;

            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var i = z * width + x;
                    if (mask[i])
                        continue;

                    var point = origin + new Vector2((x + 0.5f) * cellSize, (z + 0.5f) * cellSize);
                    if (DistancePointSegmentSq(point, a, b) <= halfSq)
                        mask[i] = true;
                }
            }
        }

        private static float[] BuildDistanceMeters(bool[] mask, int width, int height, float cellSize)
        {
            var distance = new float[width * height];
            for (var i = 0; i < distance.Length; i++)
                distance[i] = mask[i] ? 0f : MaxDistanceMeters;

            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = z * width + x;
                    var value = distance[i];
                    if (x > 0)
                        value = Mathf.Min(value, distance[i - 1] + cellSize);
                    if (z > 0)
                    {
                        value = Mathf.Min(value, distance[i - width] + cellSize);
                        if (x > 0)
                            value = Mathf.Min(value, distance[i - width - 1] + cellSize * DiagonalStep);
                        if (x + 1 < width)
                            value = Mathf.Min(value, distance[i - width + 1] + cellSize * DiagonalStep);
                    }

                    distance[i] = value;
                }
            }

            for (var z = height - 1; z >= 0; z--)
            {
                for (var x = width - 1; x >= 0; x--)
                {
                    var i = z * width + x;
                    var value = distance[i];
                    if (x + 1 < width)
                        value = Mathf.Min(value, distance[i + 1] + cellSize);
                    if (z + 1 < height)
                    {
                        value = Mathf.Min(value, distance[i + width] + cellSize);
                        if (x + 1 < width)
                            value = Mathf.Min(value, distance[i + width + 1] + cellSize * DiagonalStep);
                        if (x > 0)
                            value = Mathf.Min(value, distance[i + width - 1] + cellSize * DiagonalStep);
                    }

                    distance[i] = value;
                }
            }

            return distance;
        }

        private static float DistancePointSegmentSq(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq <= 0.0001f)
                return (point - a).sqrMagnitude;

            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return (point - (a + t * ab)).sqrMagnitude;
        }
    }
}
