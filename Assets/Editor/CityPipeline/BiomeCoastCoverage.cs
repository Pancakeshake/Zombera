#if UNITY_EDITOR
// BiomeCoastCoverage.cs
// Coastline surface segmentation for the production verification run.
//
// A whole-map warm ring along the shore is a single number away from being explained, so this report
// samples a denser alphamap grid than the global histogram, keeps only samples inside a narrow band
// around the shoreline, and breaks the dominant-layer histogram down by the biome BACKING that
// stretch of coast (BiomeField.ShoreHostBiomeIndex, which ResolveShoreHosts propagates outward from
// every land region). That answers directly whether the ring is LavaRock, LavaGround, CliffRed, or
// the authored sand — and whether the sand matches the backing biome.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static class BiomeCoastCoverage
    {
        private const int SamplesPerAxis = 64;

        /// <summary>Planning cells of band on each side of a shoreline cell.</summary>
        private const int CoastBandCells = 2;

        private static readonly string[] SandFamily =
        {
            "Sand", "Sand01", "WetSand", "RiverSand", "DesertSand", "BlackSand"
        };

        private static readonly string[] LavaFamily = { "LavaRock", "LavaGround" };

        /// <summary>
        /// Biomes whose authored coast may legitimately carry a warm accent instead of the sand
        /// family. Scrubland is the only dry biome left, so red canyon rock on its coast is by
        /// design — every other biome's coast should be sand, and lava is now unexpected anywhere
        /// because no biome authors it after the volcanic biome was retired.
        /// </summary>
        private static readonly string[] WarmAccentBiomes = { WorldBiomeIds.Scrubland };

        /// <summary>Writes <c>coast-layers.md</c>. Returns a one-line status.</summary>
        internal static string Write(string dir, string surfacePalettePath)
        {
            var field = BiomeCoverageReport.TryGetLiveBiomes(out var landforms, out _, out var reason);
            if (field == null)
                return "unavailable (" + reason + ")";
            if (landforms == null)
                return "unavailable (no planning grid)";

            var palette = UnityEditor.AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(surfacePalettePath);
            var names = BiomeCoverageProductionRun.BuildSemanticNames(palette);
            var band = BuildCoastBand(field, CoastBandCells, out var bandCells);
            var backing = BuildBackingBiome(field);
            var layerCount = WorldSurfacePalette.MaxLayerIndex + 1;
            var counts = new int[field.BiomeCount * layerCount];

            var samples = SampleCoastTerrains(landforms, band, backing, counts, layerCount);
            var markdown = Render(names, field, counts, layerCount, bandCells, samples);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "coast-layers.md");
            File.WriteAllText(path, markdown, new UTF8Encoding(false));
            return $"bandCells={bandCells} samples={samples} report={path}";
        }

        // ---------------------------------------------------------------- field masks

        /// <summary>Shoreline cells (Shore or Ocean dominant) dilated by <paramref name="radius"/> cells.</summary>
        private static bool[] BuildCoastBand(BiomeField field, int radius, out int bandCells)
        {
            var cellCount = field.Width * field.Height;
            var shore = IndexOfStableId(field, WorldBiomeIds.Shore);
            var ocean = IndexOfStableId(field, WorldBiomeIds.Ocean);
            var band = new bool[cellCount];
            var frontier = new int[cellCount];
            var tail = 0;
            for (var cell = 0; cell < cellCount; cell++)
            {
                var dominant = field.DominantBiomeIndex[cell];
                if (dominant != shore && dominant != ocean)
                    continue;
                band[cell] = true;
                frontier[tail++] = cell;
            }

            var width = field.Width;
            var height = field.Height;
            for (var step = 0; step < radius; step++)
                tail = DilateOnce(band, frontier, tail, width, height, cellCount);

            bandCells = 0;
            for (var cell = 0; cell < cellCount; cell++)
            {
                if (band[cell])
                    bandCells++;
            }

            return band;
        }

        private static int DilateOnce(
            bool[] band,
            int[] frontier,
            int tail,
            int width,
            int height,
            int cellCount)
        {
            var next = new int[cellCount];
            var nextTail = 0;
            for (var i = 0; i < tail; i++)
            {
                var cell = frontier[i];
                var x = cell % width;
                var z = cell / width;
                if (x > 0)
                    TryDilate(band, next, ref nextTail, cell - 1);
                if (x < width - 1)
                    TryDilate(band, next, ref nextTail, cell + 1);
                if (z > 0)
                    TryDilate(band, next, ref nextTail, cell - width);
                if (z < height - 1)
                    TryDilate(band, next, ref nextTail, cell + width);
            }

            Array.Copy(next, frontier, nextTail);
            return nextTail;
        }

        private static void TryDilate(bool[] band, int[] next, ref int nextTail, int cell)
        {
            if (band[cell])
                return;
            band[cell] = true;
            next[nextTail++] = cell;
        }

        /// <summary>
        /// Backing biome per cell: the region behind the coast for Shore/Ocean, otherwise the cell's own
        /// dominant. -1 only where the field has nothing to say.
        /// </summary>
        private static int[] BuildBackingBiome(BiomeField field)
        {
            var backing = new int[field.Width * field.Height];
            for (var cell = 0; cell < backing.Length; cell++)
            {
                var host = field.ShoreHostBiomeIndex[cell];
                backing[cell] = host >= 0 ? host : field.DominantBiomeIndex[cell];
            }

            return backing;
        }

        private static int IndexOfStableId(BiomeField field, string stableId)
        {
            for (var i = 0; i < field.BiomeStableIds.Length; i++)
            {
                if (string.Equals(field.BiomeStableIds[i], stableId, StringComparison.Ordinal))
                    return i;
            }

            return -1;
        }

        // ---------------------------------------------------------------- sampling

        private static int SampleCoastTerrains(
            LandformField landforms,
            bool[] band,
            int[] backing,
            int[] counts,
            int layerCount)
        {
            var terrains = Terrain.activeTerrains;
            var samples = 0;
            for (var i = 0; i < terrains.Length; i++)
                samples += SampleCoastTerrain(terrains[i], landforms, band, backing, counts, layerCount);
            return samples;
        }

        private static int SampleCoastTerrain(
            Terrain terrain,
            LandformField landforms,
            bool[] band,
            int[] backing,
            int[] counts,
            int layerCount)
        {
            var data = terrain != null ? terrain.terrainData : null;
            if (data == null)
                return 0;

            var width = data.alphamapWidth;
            var height = data.alphamapHeight;
            var layers = Mathf.Min(data.alphamapLayers, layerCount);
            if (width <= 0 || height <= 0 || layers <= 0)
                return 0;

            var position = terrain.transform.position;
            var size = data.size;
            var samples = 0;
            for (var sy = 0; sy < SamplesPerAxis; sy++)
            {
                var y = Mathf.Clamp(sy * height / SamplesPerAxis, 0, height - 1);
                var row = data.GetAlphamaps(0, y, width, 1);
                for (var sx = 0; sx < SamplesPerAxis; sx++)
                {
                    var x = Mathf.Clamp(sx * width / SamplesPerAxis, 0, width - 1);
                    var cell = WorldToCell(landforms, position, size, width, height, x, y);
                    if (cell < 0 || cell >= band.Length || !band[cell])
                        continue;
                    var biome = backing[cell];
                    if (biome < 0 || biome >= counts.Length / layerCount)
                        continue;
                    var best = DominantLayer(row, x, layers);
                    counts[biome * layerCount + best]++;
                    samples++;
                }
            }

            return samples;
        }

        private static int WorldToCell(
            LandformField landforms,
            Vector3 position,
            Vector3 size,
            int width,
            int height,
            int x,
            int y)
        {
            var worldX = position.x + (x + 0.5f) / width * size.x;
            var worldZ = position.z + (y + 0.5f) / height * size.z;
            var cx = Mathf.FloorToInt((worldX - landforms.OriginXZ.x) / landforms.CellSize);
            var cz = Mathf.FloorToInt((worldZ - landforms.OriginXZ.y) / landforms.CellSize);
            if (cx < 0 || cz < 0 || cx >= landforms.Width || cz >= landforms.Height)
                return -1;
            return landforms.Index(cx, cz);
        }

        private static int DominantLayer(float[,,] row, int x, int layers)
        {
            var best = 0;
            var bestWeight = -1f;
            for (var layer = 0; layer < layers; layer++)
            {
                var weight = row[0, x, layer];
                if (weight <= bestWeight)
                    continue;
                bestWeight = weight;
                best = layer;
            }

            return best;
        }

        // ---------------------------------------------------------------- markdown

        private static string Render(
            string[] names,
            BiomeField field,
            int[] counts,
            int layerCount,
            int bandCells,
            int samples)
        {
            var builder = new StringBuilder();
            builder.AppendLine("# Coastline surface segmentation — production Large");
            builder.AppendLine();
            builder.AppendLine($"- Band: shoreline cells dilated by {CoastBandCells} planning cells ({bandCells:N0} cells)");
            builder.AppendLine($"- Alphamap samples inside the band: {samples:N0} ({SamplesPerAxis}x{SamplesPerAxis} per terrain)");
            builder.AppendLine("- Backing biome: `ShoreHostBiomeIndex` where set, else the cell's own dominant");
            builder.AppendLine();
            AppendBandHistogram(builder, names, counts, layerCount, samples);
            AppendBiomeBreakdown(builder, names, field, counts, layerCount);
            return builder.ToString();
        }

        private static void AppendBandHistogram(
            StringBuilder builder,
            string[] names,
            int[] counts,
            int layerCount,
            int samples)
        {
            var totals = new int[layerCount];
            for (var biome = 0; biome < counts.Length / layerCount; biome++)
            {
                for (var layer = 0; layer < layerCount; layer++)
                    totals[layer] += counts[biome * layerCount + layer];
            }

            builder.AppendLine("## Dominant layer inside the coast band");
            builder.AppendLine();
            builder.AppendLine("| Layer | Semantic | Samples | Share |");
            builder.AppendLine("|---|---|---|---|");
            for (var layer = 0; layer < layerCount; layer++)
            {
                if (totals[layer] == 0)
                    continue;
                var share = samples > 0 ? totals[layer] / (float)samples : 0f;
                builder.AppendLine($"| {layer} | {names[layer]} | {totals[layer]:N0} | {share * 100f:0.0}% |");
            }

            builder.AppendLine();
        }

        private static void AppendBiomeBreakdown(
            StringBuilder builder,
            string[] names,
            BiomeField field,
            int[] counts,
            int layerCount)
        {
            builder.AppendLine("## Coast band by backing biome");
            builder.AppendLine();
            builder.AppendLine(
                "| Backing biome | Samples | Top layer | Top share | Sand family | Lava | CliffRed | Non-authored warm layers |");
            builder.AppendLine("|---|---|---|---|---|---|---|---|");
            for (var biome = 0; biome < field.BiomeCount; biome++)
            {
                var total = SumBiome(counts, layerCount, biome);
                if (total == 0)
                    continue;
                var top = TopLayer(counts, layerCount, biome, total, out var topShare);
                var sand = FamilyShare(counts, names, layerCount, biome, total, SandFamily);
                var lava = FamilyShare(counts, names, layerCount, biome, total, LavaFamily);
                var red = LayerShare(counts, names, layerCount, biome, total, "CliffRed");
                builder.AppendLine(
                    $"| {field.BiomeStableIds[biome]} | {total:N0} | {names[top]} | {topShare * 100f:0.0}% " +
                    $"| {sand * 100f:0.0}% | {lava * 100f:0.0}% | {red * 100f:0.0}% | {WarmVerdict(field.BiomeStableIds[biome], sand, lava, red)} |");
            }

            builder.AppendLine();
        }

        private static string WarmVerdict(string stableId, float sand, float lava, float red)
        {
            if (sand >= 0.5f)
                return "ok (sand dominant)";
            if (Array.IndexOf(WarmAccentBiomes, stableId) >= 0)
                return "ok (dry rock accent)";
            if (lava > 0f)
                return "**lava on the coast (no volcanic biome remains)**";
            if (red > 0.25f)
                return "**red canyon rock on the coast**";
            return "no sand family on the coast";
        }

        private static int SumBiome(int[] counts, int layerCount, int biome)
        {
            var total = 0;
            for (var layer = 0; layer < layerCount; layer++)
                total += counts[biome * layerCount + layer];
            return total;
        }

        private static int TopLayer(int[] counts, int layerCount, int biome, int total, out float share)
        {
            var best = 0;
            var bestCount = -1;
            for (var layer = 0; layer < layerCount; layer++)
            {
                var value = counts[biome * layerCount + layer];
                if (value <= bestCount)
                    continue;
                bestCount = value;
                best = layer;
            }

            share = total > 0 ? bestCount / (float)total : 0f;
            return best;
        }

        private static float FamilyShare(
            int[] counts,
            string[] names,
            int layerCount,
            int biome,
            int total,
            string[] family)
        {
            var sum = 0;
            for (var i = 0; i < family.Length; i++)
                sum += LayerCount(counts, names, layerCount, biome, family[i]);
            return total > 0 ? sum / (float)total : 0f;
        }

        private static float LayerShare(
            int[] counts,
            string[] names,
            int layerCount,
            int biome,
            int total,
            string semantic)
        {
            var value = LayerCount(counts, names, layerCount, biome, semantic);
            return total > 0 ? value / (float)total : 0f;
        }

        private static int LayerCount(int[] counts, string[] names, int layerCount, int biome, string semantic)
        {
            var sum = 0;
            for (var layer = 0; layer < layerCount; layer++)
            {
                if (!string.Equals(names[layer], semantic, StringComparison.Ordinal))
                    continue;
                sum += counts[biome * layerCount + layer];
            }

            return sum;
        }
    }
}
#endif
