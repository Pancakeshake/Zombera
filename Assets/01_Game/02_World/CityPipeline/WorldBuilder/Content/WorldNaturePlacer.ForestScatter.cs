using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public readonly struct ForestTreePlacement
    {
        public readonly float X;
        public readonly float Z;
        public readonly float HeightWorldY;
        public readonly int BiomeIndex;

        public ForestTreePlacement(float x, float z, float heightWorldY, int biomeIndex)
        {
            X = x;
            Z = z;
            HeightWorldY = heightWorldY;
            BiomeIndex = biomeIndex;
        }
    }

    /// <summary>Field plus its scatter: the one object <see cref="Place"/> and the harness both use.</summary>
    public sealed class ForestPlacementPlan
    {
        public ForestDensityField Field { get; }
        public ForestScatterResult Scatter { get; }

        public ForestPlacementPlan(ForestDensityField field, ForestScatterResult scatter)
        {
            Field = field;
            Scatter = scatter;
        }
    }

    /// <summary>Deterministic forest scatter and its gate metrics.</summary>
    public sealed class ForestScatterResult
    {
        public ForestTreePlacement[] Trees { get; }
        public int[] TreeCounts { get; }
        public ulong TreeHash { get; }
        public int ForestCells { get; }
        public int PlantableForestCells { get; }
        public int GrassCells { get; }
        public float ForestCover { get; }
        public float ForestCoverAll { get; }
        public float GrassCover { get; }
        public int TreesOnWater { get; }
        public int TreesOnRoads { get; }
        public int TreesOnPads { get; }
        public int TreesOnLots { get; }

        public ForestScatterResult(
            ForestTreePlacement[] trees,
            int[] treeCounts,
            ulong treeHash,
            int forestCells,
            int plantableForestCells,
            int grassCells,
            float forestCover,
            float forestCoverAll,
            float grassCover,
            int treesOnWater,
            int treesOnRoads,
            int treesOnPads,
            int treesOnLots)
        {
            Trees = trees;
            TreeCounts = treeCounts;
            TreeHash = treeHash;
            ForestCells = forestCells;
            PlantableForestCells = plantableForestCells;
            GrassCells = grassCells;
            ForestCover = forestCover;
            ForestCoverAll = forestCoverAll;
            GrassCover = grassCover;
            TreesOnWater = treesOnWater;
            TreesOnRoads = treesOnRoads;
            TreesOnPads = treesOnPads;
            TreesOnLots = treesOnLots;
        }
    }

    /// <summary>Forest placement shared by the product placer and the offline harness.</summary>
    public sealed partial class WorldNaturePlacer
    {
        /// <summary>Builds the field and tree list; <see cref="Place"/> and the harness both call this.</summary>
        public static ForestPlacementPlan BuildForestPlan(
            WorldBuildArtifacts artifacts,
            int seed,
            ForestDensitySettings settings)
        {
            if (artifacts?.Biomes == null)
                return null;

            var field = ForestDensityField.Build(
                artifacts.Biomes,
                artifacts.Hydrology,
                artifacts.CityPads,
                artifacts.Roads?.Roads,
                seed,
                settings,
                artifacts.Landforms);
            if (field == null)
                return null;

            var scatter = ScatterForest(
                field,
                artifacts.Biomes,
                artifacts.Hydrology,
                artifacts.CityPads,
                artifacts.Roads?.Roads,
                artifacts.Landforms,
                seed,
                settings);
            return new ForestPlacementPlan(field, scatter);
        }

        public static ForestScatterResult ScatterForest(
            ForestDensityField field,
            BiomeField biomes,
            HydrologyPlan hydrology,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<RoadPolyline> roads,
            LandformField landforms,
            int seed,
            ForestDensitySettings settings)
        {
            if (field == null || biomes == null || field.Canopy01 == null)
                return EmptyResult();

            if (settings == null)
                settings = new ForestDensitySettings();

            var width = field.Width;
            var height = field.Height;
            var cell = field.CellSizeMeters;
            var origin = field.OriginXZ;
            var trees = new List<ForestTreePlacement>(width * height / 8);
            var counts = new int[width * height];
            var nearRoad = Dilate(field.RoadCells, width, height, 2);
            var forestIndex = IndexOf(biomes.BiomeStableIds, WorldBiomeIds.Forest);
            var grassIndex = IndexOf(biomes.BiomeStableIds, WorldBiomeIds.Plains);

            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var cellIndex = z * width + x;
                    var cover = field.Canopy01[cellIndex];
                    if (cover <= settings.MinScatterDensity)
                        continue;

                    for (var k = 0; k < 4; k++)
                    {
                        var fx = 0.25f + (k & 1) * 0.5f;
                        var fz = 0.25f + (k >> 1) * 0.5f;
                        var jitterX = (Hash01(seed, x, z, k * 2) - 0.5f) * 0.24f;
                        var jitterZ = (Hash01(seed, x, z, k * 2 + 1) - 0.5f) * 0.24f;
                        if (Hash01(seed, x, z, 100 + k) >= cover)
                            continue;

                        var worldX = origin.x + (x + fx + jitterX) * cell;
                        var worldZ = origin.y + (z + fz + jitterZ) * cell;
                        if (field.WaterCells[cellIndex])
                            continue;
                        if (InsidePad(pads, worldX, worldZ))
                            continue;
                        if (nearRoad[cellIndex] && WithinRoadClearance(roads, worldX, worldZ,
                                settings.TreeRoadClearanceMeters))
                            continue;

                        trees.Add(new ForestTreePlacement(worldX, worldZ,
                            SampleHeight(landforms, worldX, worldZ, origin, cell, width, height),
                            cellIndex < biomes.DominantBiomeIndex.Length
                                ? biomes.DominantBiomeIndex[cellIndex]
                                : -1));
                        counts[cellIndex]++;
                    }
                }
            }

            var treeArray = trees.ToArray();
            var forestCells = 0;
            var plantableCells = 0;
            var grassCells = 0;
            var forestCoverSum = 0f;
            var forestAllSum = 0f;
            var grassCoverSum = 0f;
            var canopyArea = Mathf.PI * settings.TreeCanopyRadiusMeters * settings.TreeCanopyRadiusMeters;

            for (var i = 0; i < counts.Length; i++)
            {
                var cover = Mathf.Min(1f, counts[i] * canopyArea / (cell * cell));
                var biome = i < biomes.DominantBiomeIndex.Length ? biomes.DominantBiomeIndex[i] : -1;
                if (biome == forestIndex)
                {
                    forestCells++;
                    forestAllSum += cover;
                    if (!field.WaterCells[i] && !field.PadCells[i])
                    {
                        plantableCells++;
                        forestCoverSum += cover;
                    }
                }

                if (biome == grassIndex)
                {
                    grassCells++;
                    grassCoverSum += cover;
                }
            }

            var onWater = 0;
            var onRoads = 0;
            var onPads = 0;
            for (var t = 0; t < treeArray.Length; t++)
            {
                var tree = treeArray[t];
                var xi = Mathf.Clamp(Mathf.FloorToInt((tree.X - origin.x) / cell), 0, width - 1);
                var zi = Mathf.Clamp(Mathf.FloorToInt((tree.Z - origin.y) / cell), 0, height - 1);
                var i = zi * width + xi;
                if (field.WaterCells[i])
                    onWater++;
                if (field.PadCells[i] || InsidePad(pads, tree.X, tree.Z))
                    onPads++;
                if (nearRoad[i] && WithinRoadClearance(roads, tree.X, tree.Z,
                        settings.TreeRoadClearanceMeters))
                    onRoads++;
            }

            return new ForestScatterResult(
                treeArray,
                counts,
                HashTrees(treeArray),
                forestCells,
                plantableCells,
                grassCells,
                plantableCells > 0 ? forestCoverSum / plantableCells : 0f,
                forestCells > 0 ? forestAllSum / forestCells : 0f,
                grassCells > 0 ? grassCoverSum / grassCells : 0f,
                onWater,
                onRoads,
                onPads,
                0);
        }

        private static ForestScatterResult EmptyResult() => new(
            Array.Empty<ForestTreePlacement>(),
            Array.Empty<int>(),
            0UL,
            0,
            0,
            0,
            0f,
            0f,
            0f,
            0,
            0,
            0,
            0);

        private static float SampleHeight(
            LandformField landforms, float x, float z, Vector2 origin, float cell, int width, int height)
        {
            if (landforms == null || landforms.Width != width || landforms.Height != height)
                return 0f;
            var xi = Mathf.Clamp(Mathf.FloorToInt((x - origin.x) / cell), 0, width - 1);
            var zi = Mathf.Clamp(Mathf.FloorToInt((z - origin.y) / cell), 0, height - 1);
            return landforms.WorldHeights[zi * width + xi];
        }

        private static int IndexOf(string[] values, string wanted)
        {
            if (values == null)
                return -1;
            for (var i = 0; i < values.Length; i++)
                if (values[i] == wanted)
                    return i;
            return -1;
        }

        private static bool[] Dilate(bool[] mask, int width, int height, int passes)
        {
            if (mask == null || mask.Length != width * height)
                return new bool[width * height];

            var current = mask;
            for (var pass = 0; pass < passes; pass++)
            {
                var next = (bool[])current.Clone();
                for (var z = 0; z < height; z++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var i = z * width + x;
                        if (current[i])
                            continue;
                        if ((x > 0 && current[i - 1]) || (x + 1 < width && current[i + 1]) ||
                            (z > 0 && current[i - width]) || (z + 1 < height && current[i + width]) ||
                            (x > 0 && z > 0 && current[i - width - 1]) ||
                            (x + 1 < width && z > 0 && current[i - width + 1]) ||
                            (x > 0 && z + 1 < height && current[i + width - 1]) ||
                            (x + 1 < width && z + 1 < height && current[i + width + 1]))
                            next[i] = true;
                    }
                }

                current = next;
            }

            return current;
        }

        private static bool InsidePad(IReadOnlyList<CityFlattenPad> pads, float x, float z)
        {
            if (pads == null)
                return false;
            var point = new Vector2(x, z);
            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad != null && pad.PlateauBoundsXZ.Contains(point))
                    return true;
            }

            return false;
        }

        private static bool WithinRoadClearance(IReadOnlyList<RoadPolyline> roads, float x, float z, float extra)
        {
            if (roads == null)
                return false;
            var point = new Vector2(x, z);
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                var half = road.widthMeters * 0.5f + extra;
                var halfSq = half * half;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    if (DistancePointSegmentSq(point, road.pointsXZ[i - 1], road.pointsXZ[i]) <= halfSq)
                        return true;
            }

            return false;
        }

        private static float Hash01(int seed, int x, int z, int k)
        {
            var value = (ulong)(uint)x * 73856093UL
                        ^ (ulong)(uint)z * 19349663UL
                        ^ (ulong)(uint)(seed & 0x7FFFFFFF) * 83492791UL
                        ^ (ulong)(k + 1) * 2654435761UL;
            value ^= value >> 33;
            value *= 0xFF51AFD7ED558CCDUL;
            value ^= value >> 33;
            return (value & 0xFFFFFFUL) / 16777216f;
        }

        private static ulong HashTrees(ForestTreePlacement[] trees)
        {
            var hash = 14695981039346656037UL;
            for (var i = 0; i < trees.Length; i++)
            {
                hash ^= (ulong)(uint)Mathf.RoundToInt(trees[i].X * 1000f);
                hash *= 1099511628211UL;
                hash ^= (ulong)(uint)Mathf.RoundToInt(trees[i].Z * 1000f);
                hash *= 1099511628211UL;
            }

            return hash;
        }
    }
}
