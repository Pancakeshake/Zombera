// BiomeCoverageAnalyzer.cs
// Computes per-biome coverage of a classified BiomeField: dominant cell counts, largest contiguous
// patch, world-space location, and the climate/elevation/slope range where each biome actually wins.
// Pure computation (no file IO) so edit-mode tests can exercise it directly.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static class BiomeCoverageAnalyzer
    {
        /// <summary>Default "visible in game" floor: about a 250 m radius patch.</summary>
        public const float DefaultMinVisiblePatchKm2 = 0.2f;

        private const float ElevationSpan = 720f;
        private const float ElevationSeaOffset = 20f;
        private const int AsciiMaxWidth = 60;

        /// <summary>Single-character display glyph per biome index, used by the coverage map.</summary>
        public static readonly string[] Glyphs =
        {
            "~", "s", "p", "h", "M", "d", "N", "F", "w", "B", "u", "A", "v", "T", "W", "c", "X"
        };

        public static BiomeCoverageData Analyze(
            BiomeField biomes,
            LandformField landforms,
            float seaLevel,
            string label,
            string scenePath,
            float minVisiblePatchKm2 = DefaultMinVisiblePatchKm2)
        {
            if (biomes == null)
                throw new ArgumentNullException(nameof(biomes));

            var cellSize = landforms != null ? landforms.CellSize : 16f;
            var cellKm2 = cellSize * cellSize / 1_000_000f;
            var totalCells = biomes.Width * biomes.Height;

            var data = new BiomeCoverageData
            {
                label = label,
                generatedUtc = DateTime.UtcNow.ToString("o"),
                scenePath = scenePath,
                unityVersion = Application.unityVersion,
                gridWidth = biomes.Width,
                gridHeight = biomes.Height,
                cellSizeMeters = cellSize,
                seaLevel = seaLevel,
                totalCells = totalCells,
                mapAreaKm2 = totalCells * cellKm2,
                biomeCount = biomes.BiomeCount,
                minVisiblePatchKm2 = minVisiblePatchKm2,
            };

            var state = new CoverageState(biomes.BiomeCount);
            LabelComponents(biomes, state);
            AccumulateSamples(biomes, landforms, seaLevel, state);
            BuildEntries(biomes, state, data, cellKm2,
                landforms != null ? landforms.OriginXZ : Vector2.zero, cellSize);
            ClassifyPresence(biomes, data, minVisiblePatchKm2);
            data.asciiMap = BuildAsciiMap(biomes);
            return data;
        }

        // ---------------------------------------------------------------- component labelling

        private static void LabelComponents(BiomeField biomes, CoverageState state)
        {
            var width = biomes.Width;
            var height = biomes.Height;
            var labels = new int[width * height];
            for (var i = 0; i < labels.Length; i++)
                labels[i] = -1;

            var queue = new int[width * height];
            var label = 0;

            for (var cell = 0; cell < labels.Length; cell++)
            {
                if (labels[cell] >= 0)
                    continue;
                var biome = biomes.DominantBiomeIndex[cell];
                var patch = FloodFill(cell, biome, biomes, labels, queue, label++);
                if (biome >= 0 && biome < state.PatchCells.Length && patch.Size > state.PatchCells[biome])
                    state.RecordPatch(biome, patch);
            }
        }

        private static Patch FloodFill(int startCell, int biome, BiomeField biomes, int[] labels, int[] queue, int label)
        {
            var width = biomes.Width;
            var patch = Patch.Create(width, biomes.Height);

            var head = 0;
            var tail = 0;
            queue[tail++] = startCell;
            labels[startCell] = label;

            while (head < tail)
            {
                var cell = queue[head++];
                var x = cell % width;
                var z = cell / width;
                patch.Visit(x, z);
                TryEnqueue(cell - 1, x - 1, z, biome, biomes, labels, queue, ref tail, label);
                TryEnqueue(cell + 1, x + 1, z, biome, biomes, labels, queue, ref tail, label);
                TryEnqueue(cell - width, x, z - 1, biome, biomes, labels, queue, ref tail, label);
                TryEnqueue(cell + width, x, z + 1, biome, biomes, labels, queue, ref tail, label);
            }

            return patch;
        }

        private static void TryEnqueue(
            int neighbor,
            int nx,
            int nz,
            int biome,
            BiomeField biomes,
            int[] labels,
            int[] queue,
            ref int tail,
            int label)
        {
            if (nx < 0 || nz < 0 || nx >= biomes.Width || nz >= biomes.Height)
                return;
            if (labels[neighbor] >= 0)
                return;
            if (biomes.DominantBiomeIndex[neighbor] != biome)
                return;

            labels[neighbor] = label;
            queue[tail++] = neighbor;
        }

        // ---------------------------------------------------------------- habitat sampling

        private static void AccumulateSamples(BiomeField biomes, LandformField landforms, float seaLevel, CoverageState state)
        {
            var cellCount = biomes.Width * biomes.Height;
            var heightAligned = landforms != null &&
                                landforms.Width == biomes.Width &&
                                landforms.Height == biomes.Height;

            for (var cell = 0; cell < cellCount; cell++)
            {
                var biome = biomes.DominantBiomeIndex[cell];
                if (biome < 0 || biome >= state.Count)
                    continue;

                state.DominantCells[biome]++;
                state.Temp[biome].Add(biomes.Temperature[cell]);
                state.Moist[biome].Add(biomes.Moisture[cell]);
                state.Slope[biome].Add(biomes.Slope[cell]);
                if (heightAligned)
                    state.Elev[biome].Add(NormaliseElevation(landforms.WorldHeights[cell], seaLevel));
            }
        }

        private static float NormaliseElevation(float worldY, float seaLevel) =>
            Mathf.Clamp01((worldY - (seaLevel - ElevationSeaOffset)) / ElevationSpan);

        // ---------------------------------------------------------------- output assembly

        private static void BuildEntries(
            BiomeField biomes,
            CoverageState state,
            BiomeCoverageData data,
            float cellKm2,
            Vector2 origin,
            float cellSize)
        {
            for (var i = 0; i < biomes.BiomeCount; i++)
            {
                var entry = new BiomeCoverageEntry
                {
                    index = i,
                    stableId = biomes.BiomeStableIds != null && i < biomes.BiomeStableIds.Length
                        ? biomes.BiomeStableIds[i]
                        : "biome_" + i,
                    dominantCells = state.DominantCells[i],
                    largestPatchCells = state.PatchCells[i],
                    patchMinCellX = state.PatchMinX[i],
                    patchMinCellZ = state.PatchMinZ[i],
                    patchMaxCellX = state.PatchMaxX[i],
                    patchMaxCellZ = state.PatchMaxZ[i],
                    tempMin = state.Temp[i].MinOrZero(),
                    tempMax = state.Temp[i].MaxOrZero(),
                    tempMean = state.Temp[i].Mean(state.DominantCells[i]),
                    moistureMin = state.Moist[i].MinOrZero(),
                    moistureMax = state.Moist[i].MaxOrZero(),
                    moistureMean = state.Moist[i].Mean(state.DominantCells[i]),
                    elevNormMin = state.Elev[i].MinOrZero(),
                    elevNormMax = state.Elev[i].MaxOrZero(),
                    elevNormMean = state.Elev[i].Mean(state.DominantCells[i]),
                    slopeMin = state.Slope[i].MinOrZero(),
                    slopeMax = state.Slope[i].MaxOrZero(),
                    slopeMean = state.Slope[i].Mean(state.DominantCells[i]),
                };

                entry.dominantKm2 = entry.dominantCells * cellKm2;
                entry.largestPatchKm2 = entry.largestPatchCells * cellKm2;
                entry.mapShare = data.totalCells > 0 ? entry.dominantCells / (float)data.totalCells : 0f;
                entry.missing = entry.dominantCells == 0;
                ApplyPatchWorldBounds(entry, origin, cellSize);
                data.entries.Add(entry);
            }
        }

        /// <summary>Converts the largest patch's cell bounds into world-space XZ corners.</summary>
        private static void ApplyPatchWorldBounds(BiomeCoverageEntry entry, Vector2 origin, float cellSize)
        {
            if (entry.patchMaxCellX < entry.patchMinCellX || entry.patchMaxCellZ < entry.patchMinCellZ)
                return;

            entry.patchMinWorldX = origin.x + (entry.patchMinCellX + 0.5f) * cellSize;
            entry.patchMaxWorldX = origin.x + (entry.patchMaxCellX + 0.5f) * cellSize;
            entry.patchMinWorldZ = origin.y + (entry.patchMinCellZ + 0.5f) * cellSize;
            entry.patchMaxWorldZ = origin.y + (entry.patchMaxCellZ + 0.5f) * cellSize;
        }

        private static void ClassifyPresence(BiomeField biomes, BiomeCoverageData data, float minVisiblePatchKm2)
        {
            var ocean = IndexOf(biomes, "Ocean");
            var shore = IndexOf(biomes, "Shore");

            foreach (var entry in data.entries)
            {
                if (entry.index == ocean)
                    data.oceanCells = entry.dominantCells;
                else if (entry.index == shore)
                    data.shoreCells = entry.dominantCells;
                else
                    data.landCells += entry.dominantCells;

                // Ocean and Shore are still reported as missing/fragmented when absent — their
                // presence is geometry-driven, so an absence is a real defect worth surfacing.
                if (entry.missing)
                {
                    entry.fragmented = false;
                    data.missingBiomes.Add(entry.stableId);
                }
                else if (entry.largestPatchKm2 < minVisiblePatchKm2)
                {
                    entry.fragmented = true;
                    data.fragmentedBiomes.Add(entry.stableId);
                }
            }

            data.landAreaKm2 = data.landCells * (data.totalCells > 0 ? data.mapAreaKm2 / data.totalCells : 0f);

            if (ocean < 0)
                data.warnings.Add("Biome palette has no 'Ocean' record — land/water split is unreliable.");
            if (shore < 0)
                data.warnings.Add("Biome palette has no 'Shore' record — land/water split is unreliable.");
        }

        private static int IndexOf(BiomeField biomes, string stableId)
        {
            if (biomes.BiomeStableIds == null)
                return -1;
            for (var i = 0; i < biomes.BiomeStableIds.Length; i++)
            {
                if (string.Equals(biomes.BiomeStableIds[i], stableId, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        // ---------------------------------------------------------------- ascii overview

        private static string BuildAsciiMap(BiomeField biomes)
        {
            var step = Mathf.Max(1, Mathf.CeilToInt(biomes.Width / (float)AsciiMaxWidth));
            var counts = new int[biomes.BiomeCount];
            var touched = new List<int>(biomes.BiomeCount);
            var rows = new List<string>();

            // Characters are roughly twice as tall as wide, so sample rows at twice the column step
            // to keep the overview looking proportional instead of vertically stretched.
            for (var z = 0; z < biomes.Height; z += step * 2)
            {
                var line = new StringBuilder();
                for (var x = 0; x < biomes.Width; x += step)
                    line.Append(GlyphFor(MajorityBiome(biomes, x, z, step, counts, touched)));
                rows.Add(line.ToString());
            }

            rows.Reverse();
            return string.Join("\n", rows);
        }

        private static int MajorityBiome(BiomeField biomes, int originX, int originZ, int step, int[] counts, List<int> touched)
        {
            touched.Clear();
            var xEnd = Mathf.Min(originX + step, biomes.Width);
            var zEnd = Mathf.Min(originZ + step * 2, biomes.Height);

            for (var z = originZ; z < zEnd; z++)
            {
                for (var x = originX; x < xEnd; x++)
                {
                    var biome = biomes.DominantBiomeIndex[z * biomes.Width + x];
                    if (biome < 0 || biome >= counts.Length)
                        continue;
                    if (counts[biome] == 0)
                        touched.Add(biome);
                    counts[biome]++;
                }
            }

            var best = -1;
            var bestCount = 0;
            foreach (var biome in touched)
            {
                if (counts[biome] <= bestCount)
                    continue;
                bestCount = counts[biome];
                best = biome;
            }

            foreach (var biome in touched)
                counts[biome] = 0;
            return best;
        }

        private static string GlyphFor(int biomeIndex) =>
            biomeIndex >= 0 && biomeIndex < Glyphs.Length ? Glyphs[biomeIndex] : ".";

        // ---------------------------------------------------------------- helpers

        private struct Patch
        {
            internal int Size;
            internal int MinX;
            internal int MinZ;
            internal int MaxX;
            internal int MaxZ;

            internal static Patch Create(int width, int height) => new()
            {
                Size = 0,
                MinX = width,
                MinZ = height,
                MaxX = -1,
                MaxZ = -1,
            };

            internal void Visit(int x, int z)
            {
                Size++;
                if (x < MinX) MinX = x;
                if (x > MaxX) MaxX = x;
                if (z < MinZ) MinZ = z;
                if (z > MaxZ) MaxZ = z;
            }
        }

        private struct Sample
        {
            internal float Min;
            internal float Max;
            internal double Sum;

            internal static Sample Create() => new() { Min = float.MaxValue, Max = float.MinValue, Sum = 0d };

            internal void Add(float value)
            {
                if (value < Min) Min = value;
                if (value > Max) Max = value;
                Sum += value;
            }

            internal float MinOrZero() => Min == float.MaxValue ? 0f : Min;

            internal float MaxOrZero() => Max == float.MinValue ? 0f : Max;

            internal float Mean(int count) => count > 0 ? (float)(Sum / count) : 0f;
        }

        private sealed class CoverageState
        {
            internal readonly int Count;
            internal readonly int[] DominantCells;
            internal readonly int[] PatchCells;
            internal readonly int[] PatchMinX;
            internal readonly int[] PatchMinZ;
            internal readonly int[] PatchMaxX;
            internal readonly int[] PatchMaxZ;
            internal readonly Sample[] Temp;
            internal readonly Sample[] Moist;
            internal readonly Sample[] Elev;
            internal readonly Sample[] Slope;

            internal CoverageState(int count)
            {
                Count = count;
                DominantCells = new int[count];
                PatchCells = new int[count];
                PatchMinX = new int[count];
                PatchMinZ = new int[count];
                PatchMaxX = new int[count];
                PatchMaxZ = new int[count];
                Temp = Fill(count);
                Moist = Fill(count);
                Elev = Fill(count);
                Slope = Fill(count);
            }

            internal void RecordPatch(int biome, Patch patch)
            {
                PatchCells[biome] = patch.Size;
                PatchMinX[biome] = patch.MinX;
                PatchMinZ[biome] = patch.MinZ;
                PatchMaxX[biome] = patch.MaxX;
                PatchMaxZ[biome] = patch.MaxZ;
            }

            private static Sample[] Fill(int count)
            {
                var samples = new Sample[count];
                for (var i = 0; i < count; i++)
                    samples[i] = Sample.Create();
                return samples;
            }
        }
    }
}
