// BiomeAllocationTestFixtures.cs
// Shared EditMode fixtures for the biome region allocator and classifier regression suites.

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.BiomeCoverage
{
    internal static class BiomeAllocationTestFixtures
    {
        public const float CellSize = 16f;

        /// <summary>Default palette with the authored land-share ranges seeded.</summary>
        public static WorldBiomePalette CreatePalette()
        {
            var palette = ScriptableObject.CreateInstance<WorldBiomePalette>();
            palette.ApplyProgrammaticDefaults();
            return palette;
        }

        /// <summary>
        /// Landform profile for classifier tests. Coastal behaviour is off by default (zero edge
        /// depth and zero coast erosion) so allocation tests own every cell.
        /// </summary>
        public static LandformProfile CreateProfile(bool regionAllocation = true, bool coastal = false)
        {
            var profile = ScriptableObject.CreateInstance<LandformProfile>();
            var so = new SerializedObject(profile);
            so.FindProperty("useBiomeRegionAllocation").boolValue = regionAllocation;
            so.FindProperty("edgeBarrierDepthMeters").floatValue = coastal ? 600f : 0f;
            so.FindProperty("edgeBarrierPeakMeters").floatValue = coastal ? 260f : 0f;
            so.FindProperty("oceanCoastErosionAmplitudeMeters").floatValue = coastal ? 1200f : 0f;
            so.FindProperty("oceanBeachWidthMeters").floatValue = 120f;
            so.FindProperty("oceanOffshoreWidthMeters").floatValue = 110f;
            so.FindProperty("oceanShoreShelfWidthMeters").floatValue = 70f;
            so.FindProperty("forceOceanOnAllEdges").boolValue = true;
            // useLegacyCoastalBlend was removed from LandformProfile along with the legacy beach blend path.
            // The fixture wrote false, which was the field's default, so dropping the line preserves intent.
            // Writing a removed name here made FindProperty return null and NRE'd every test using it.
            so.ApplyModifiedPropertiesWithoutUndo();
            return profile;
        }

        public static WorldMapSession CreateSession(int tilesPerSide, float tileSizeMeters, int seed = 42) =>
            WorldMapSession.Create(
                WorldMapSizeTier.Medium,
                seed,
                profileVersion: 1,
                originXZ: Vector2.zero,
                tilesPerSide,
                tileSizeMeters);

        public static LandformField CreateFlatLandforms(int width, int height, float heightMeters)
        {
            var field = new LandformField(width, height, CellSize, Vector2.zero);
            for (var i = 0; i < field.WorldHeights.Length; i++)
                field.WorldHeights[i] = heightMeters;
            return field;
        }

        public static LandformField CreateRidgeLandforms(
            int width,
            int height,
            float baseHeight,
            float ridgeHeight)
        {
            var field = new LandformField(width, height, CellSize, Vector2.zero);
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                    field.WorldHeights[z * width + x] = (x + z) % 3 == 0 ? ridgeHeight : baseHeight;
            }

            return field;
        }

        public static HydrologyPlan CreateDryPlan(int width, int height)
        {
            var plan = new HydrologyPlan(width, height, CellSize, Vector2.zero);
            FillDry(plan);
            return plan;
        }

        /// <summary>
        ///     A plan with a ONE-CELL ocean ring at the border and no inland water.
        ///     <para>
        ///     A coastal test needs an actual ocean: the Shore band is measured from the nearest ocean CELL
        ///     (BiomeOceanDistance), so a plan whose every cell is <see cref="WorldWaterClass.None"/> has an
        ///     infinite distance everywhere and classifies no shore at all, however coastal the profile claims
        ///     to be. The ring is one cell because the Shore band starts at the FIRST LAND RING - a thicker ocean
        ///     band pushes the nearest land past the band and classifies nothing again.
        ///     </para>
        /// </summary>
        public static HydrologyPlan CreateCoastalPlan(int width, int height, int oceanBandCells = 1)
        {
            var plan = CreateDryPlan(width, height);
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var edge = Mathf.Min(Mathf.Min(x, z), Mathf.Min(width - 1 - x, height - 1 - z));
                    if (edge >= oceanBandCells)
                        continue;

                    var index = z * width + x;
                    plan.WaterClass[index] = WorldWaterClass.Ocean;
                    plan.DistanceToWaterMeters[index] = 0f;
                }
            }

            return plan;
        }

        public static void FillDry(HydrologyPlan plan)
        {
            for (var i = 0; i < plan.WaterClass.Length; i++)
            {
                plan.WaterClass[i] = WorldWaterClass.None;
                plan.DistanceToWaterMeters[i] = 9999f;
                plan.FlowAccumulation[i] = 1f;
            }
        }

        public static BiomeField Classify(
            WorldBiomePalette palette,
            LandformProfile profile,
            LandformField landforms,
            HydrologyPlan hydrology,
            int seed,
            int tilesPerSide = 8)
        {
            var hydrologyProfile = ScriptableObject.CreateInstance<HydrologyProfile>();
            var session = CreateSession(tilesPerSide, 1000f, seed);
            return BiomeClassifier.Classify(new BiomeClassifier.ClassifyArgs(
                landforms,
                hydrology,
                new BiomeClassifier.ClassifyProfiles(palette, hydrologyProfile, profile, null),
                session,
                seed));
        }

        // ---------------------------------------------------------------- field helpers

        public static int IndexOf(BiomeField field, string stableId)
        {
            for (var i = 0; i < field.BiomeStableIds.Length; i++)
            {
                if (field.BiomeStableIds[i] == stableId)
                    return i;
            }

            return -1;
        }

        public static int IndexOf(IReadOnlyList<WorldBiomeRecord> records, string stableId)
        {
            for (var i = 0; i < records.Count; i++)
            {
                if (records[i] != null && records[i].StableId == stableId)
                    return i;
            }

            return -1;
        }

        public static int CountDominant(BiomeField field, int biomeIndex)
        {
            var count = 0;
            for (var cell = 0; cell < field.DominantBiomeIndex.Length; cell++)
            {
                if (field.DominantBiomeIndex[cell] == biomeIndex)
                    count++;
            }

            return count;
        }

        /// <summary>Largest 4-connected run of cells owned by one biome.</summary>
        public static int LargestPatch(BiomeField field, int biomeIndex)
        {
            var width = field.Width;
            var height = field.Height;
            var visited = new bool[width * height];
            var queue = new Queue<int>();
            var best = 0;

            for (var cell = 0; cell < visited.Length; cell++)
            {
                if (visited[cell] || field.DominantBiomeIndex[cell] != biomeIndex)
                    continue;

                var size = 0;
                visited[cell] = true;
                queue.Enqueue(cell);
                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    size++;
                    var x = current % width;
                    var z = current / width;
                    TryVisit(field, visited, queue, biomeIndex, current - 1, x > 0);
                    TryVisit(field, visited, queue, biomeIndex, current + 1, x < width - 1);
                    TryVisit(field, visited, queue, biomeIndex, current - width, z > 0);
                    TryVisit(field, visited, queue, biomeIndex, current + width, z < height - 1);
                }

                if (size > best)
                    best = size;
            }

            return best;
        }

        private static void TryVisit(
            BiomeField field,
            bool[] visited,
            Queue<int> queue,
            int biomeIndex,
            int neighbour,
            bool inBounds)
        {
            if (!inBounds || visited[neighbour] || field.DominantBiomeIndex[neighbour] != biomeIndex)
                return;
            visited[neighbour] = true;
            queue.Enqueue(neighbour);
        }

        public static WorldBiomeRecord Record(WorldBiomePalette palette, string stableId)
        {
            palette.TryGetBiome(stableId, out var record);
            return record;
        }
    }
}
