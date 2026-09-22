// TerrainSnapshotContext.cs
// Scans a snapshot's OWN payloads and accumulates the joint distribution of PAINT DOMINANCE against TERRAIN
// CONTEXT - height relative to sea level, and slope - which is the form a placement rule is actually written in.
//
// WHY THIS IS SEPARATE FROM THE DIFF, AND WHY IT READS THE SNAPSHOT RATHER THAN THE SCENE.
// TerrainSnapshotDiff answers "which layer moved, and where". That is not a rule. A rule is "WetSand goes on ground
// within N metres of water at under S degrees of slope", and recovering it needs the terrain at the cells that
// changed - which neither the manifest nor the diff records. TerrainLayerStat carries paintedCells, maxWeightByte and
// a UV centroid, so today a layer's placement is known only as a count and an average position on the tile.
//
// Reading the SNAPSHOT rather than the live scene is what makes the comparison honest. Both sides of a before/after
// pair are measured from the same kind of input, on the same grid, through the same code, so a difference between
// the two context tables is a difference in PAINT and not in how the terrain happened to be sampled - and it still
// works after a domain reload, which the live hydrology plan does not survive.
//
// CHUNKED AND RESUMABLE, for the same reason TerrainSnapshotCapture is: 144 tiles at 512x512 is 37.7M cells, which
// is far past what one MCP call may do. State accumulates in the snapshot folder, and a repeat call continues.
//
// USAGE
//     TerrainSnapshotContext.Run("before-handpaint")    // as often as needed; each call does chunkSize tiles
//     <paint by hand, capture "after-handpaint">
//     TerrainSnapshotContext.Run("after-handpaint")
//     then compare the two context tables - the shift IS the rule the hand paint applied.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor.TerrainSnapshot
{
    public static class TerrainSnapshotContext
    {
        /// <summary>Tiles per call. Small enough that one MCP call stays well inside the client timeout.</summary>
        public const int DefaultChunkSize = 12;

        /// <summary>
        ///     Alphamap cells per axis are visited every this many cells. The table describes a DISTRIBUTION, so a
        ///     regular subsample estimates it as well as a census at a fraction of the cost - and the diff, which does
        ///     need every cell, is a different tool that already reads them all.
        /// </summary>
        public const int DefaultStride = 2;

        private const string SurfacePaletteAssetPath =
            "Assets/02_Shared/ScriptableObjects/World/Profiles/WorldSurfacePalette.asset";

        private const string ContextFile = "context.json";
        private const string ContextReportFile = "context.md";

        internal const int HeightBandMin = -200;
        internal const int HeightBandSize = 25;
        internal const int HeightBandCount = 52;

        internal const int SlopeBandSize = 5;
        internal const int SlopeBandCount = 10;

        private const int TopJointCells = 4;

        /// <summary>Scans up to <paramref name="chunkSize"/> not-yet-scanned tiles into the label's context table.</summary>
        public static string Run(string label, int chunkSize = DefaultChunkSize, int stride = DefaultStride)
        {
            var dir = TerrainSnapshotIO.SnapshotDir(label);
            var manifest = TerrainSnapshotCapture.ReadManifest(dir);
            if (manifest == null)
                return "context failed: no manifest at " + dir + " - capture the snapshot first";

            var names = ResolveSemanticNames();
            var file = LoadOrCreate(dir, label, Mathf.Max(1, stride), manifest);
            var scanned = new HashSet<string>(file.scanned, StringComparer.Ordinal);

            var processed = 0;
            foreach (var entry in manifest.terrains)
            {
                if (processed >= Mathf.Max(1, chunkSize))
                    break;
                if (entry == null || scanned.Contains(entry.name))
                    continue;
                if (!ScanTerrain(dir, entry, file, names))
                    continue;
                file.scanned.Add(entry.name);
                processed++;
            }

            file.terrainsScanned = file.scanned.Count;
            file.complete = file.terrainsScanned >= manifest.terrainCount;
            file.updatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            Write(dir, file);
            return $"context label={label} processed={processed} scanned={file.terrainsScanned}/{manifest.terrainCount} " +
                   $"complete={file.complete} cells={file.cells} report={Path.Combine(dir, ContextReportFile)}";
        }

        /// <summary>Discards a label's context table so the next Run starts from nothing.</summary>
        public static string Reset(string label)
        {
            var dir = TerrainSnapshotIO.SnapshotDir(label);
            var path = Path.Combine(dir, ContextFile);
            if (File.Exists(path))
                File.Delete(path);
            return "context reset label=" + label;
        }

        // ------------------------------------------------------------------ scan

        /// <summary>Folds one tile's alphamap and heightmap into the table. False when its payloads are missing.</summary>
        private static bool ScanTerrain(string dir, TerrainSnapshotEntry entry, PaintContextFile file, string[] names)
        {
            var alpha = TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.AlphaPath(dir, entry.name));
            var packedHeights = TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.HeightPath(dir, entry.name));
            if (!TryResolveLayout(entry, alpha, packedHeights, out var width, out var height, out var layers))
                return false;

            var heights = TerrainSnapshotPacking.UnpackHeightmap(packedHeights, entry.heightmapResolution);
            EnsureLayerSlots(file, layers, entry, names);

            var stride = file.stride;
            for (var z = 0; z < height; z += stride)
            {
                for (var x = 0; x < width; x += stride)
                {
                    var offset = TerrainSnapshotPacking.AlphaOffset(x, z, width, layers);
                    var layer = DominantLayer(alpha, offset, layers);
                    file.cells++;
                    if (layer < 0)
                    {
                        file.emptyCells++;
                        continue;
                    }

                    var u = (x + 0.5f) / width;
                    var v = (z + 0.5f) / height;
                    var worldY = SampleHeight(heights, entry, u, v);
                    var slope = SlopeDegrees(heights, entry, u, v);
                    if (worldY <= 0f)
                        file.belowSeaCells++;
                    Add(file.layers[layer], worldY, slope);
                }
            }

            return true;
        }

        private static bool TryResolveLayout(
            TerrainSnapshotEntry entry, byte[] alpha, byte[] heights, out int width, out int height, out int layers)
        {
            width = entry.alphamapResolution;
            layers = entry.layerCount;
            height = 0;
            if (alpha == null || heights == null || width <= 0 || layers <= 0)
                return false;
            if (alpha.Length % (width * layers) != 0)
                return false;
            height = alpha.Length / (width * layers);
            return heights.Length == entry.heightmapResolution * entry.heightmapResolution * sizeof(float);
        }

        /// <summary>Index of the heaviest layer at a cell, or -1 when no layer claims it.</summary>
        private static int DominantLayer(byte[] alpha, int offset, int layers)
        {
            var best = -1;
            var bestWeight = 0;
            for (var layer = 0; layer < layers; layer++)
            {
                var weight = alpha[offset + layer];
                if (weight <= bestWeight)
                    continue;
                bestWeight = weight;
                best = layer;
            }

            return best;
        }

        private static void Add(PaintLayerContext context, float worldY, float slope)
        {
            var heightBand = Mathf.Clamp((Mathf.FloorToInt(worldY) - HeightBandMin) / HeightBandSize,
                0, HeightBandCount - 1);
            var slopeBand = Mathf.Clamp(Mathf.FloorToInt(slope) / SlopeBandSize, 0, SlopeBandCount - 1);
            context.cells++;
            // ONLY the joint is kept. The two marginals the report prints are derived from it, so storing them too
            // would be a second copy of the same numbers that could drift out of step with the first.
            context.joint[heightBand * SlopeBandCount + slopeBand]++;
        }

        private static float SampleHeight(float[,] heights, TerrainSnapshotEntry entry, float u, float v)
        {
            var resolution = entry.heightmapResolution;
            var fx = Mathf.Clamp(u * (resolution - 1), 0f, resolution - 1f);
            var fz = Mathf.Clamp(v * (resolution - 1), 0f, resolution - 1f);
            var x0 = Mathf.FloorToInt(fx);
            var z0 = Mathf.FloorToInt(fz);
            var x1 = Mathf.Min(x0 + 1, resolution - 1);
            var z1 = Mathf.Min(z0 + 1, resolution - 1);
            var tx = fx - x0;
            var tz = fz - z0;
            var lower = Mathf.Lerp(heights[z0, x0], heights[z0, x1], tx);
            var upper = Mathf.Lerp(heights[z1, x0], heights[z1, x1], tx);
            return Mathf.Lerp(lower, upper, tz) * entry.sizeY + entry.posY;
        }

        /// <summary>
        ///     Slope in degrees from the heightmap's own cell spacing, so it is the real gradient rather than a
        ///     per-sample difference that would shrink as the resolution rises.
        /// </summary>
        private static float SlopeDegrees(float[,] heights, TerrainSnapshotEntry entry, float u, float v)
        {
            var resolution = entry.heightmapResolution;
            var x = Mathf.Clamp(Mathf.RoundToInt(u * (resolution - 1)), 0, resolution - 1);
            var z = Mathf.Clamp(Mathf.RoundToInt(v * (resolution - 1)), 0, resolution - 1);
            var xm = Mathf.Max(0, x - 1);
            var xp = Mathf.Min(resolution - 1, x + 1);
            var zm = Mathf.Max(0, z - 1);
            var zp = Mathf.Min(resolution - 1, z + 1);

            var spanX = (xp - xm) * (entry.sizeX / (resolution - 1));
            var spanZ = (zp - zm) * (entry.sizeZ / (resolution - 1));
            if (spanX <= 0f || spanZ <= 0f)
                return 0f;

            var dhdx = (heights[z, xp] - heights[z, xm]) * entry.sizeY / spanX;
            var dhdz = (heights[zp, x] - heights[zm, x]) * entry.sizeY / spanZ;
            return Mathf.Atan(Mathf.Sqrt(dhdx * dhdx + dhdz * dhdz)) * Mathf.Rad2Deg;
        }

        // ------------------------------------------------------------------ state

        private static PaintContextFile LoadOrCreate(
            string dir, string label, int stride, TerrainSnapshotManifest manifest)
        {
            var path = Path.Combine(dir, ContextFile);
            var json = TerrainSnapshotIO.ReadTextIfExists(path);
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var loaded = JsonUtility.FromJson<PaintContextFile>(json);
                    // A different stride measures a different distribution, so the two must never be mixed in one
                    // table: the shares would silently describe neither sampling.
                    if (loaded != null && loaded.stride == stride && loaded.layers != null && loaded.layers.Count > 0)
                        return loaded;
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"[TerrainSnapshotContext] unreadable context at {path}: {exception.Message}");
                }
            }

            return new PaintContextFile
            {
                label = label,
                stride = stride,
                terrainCount = manifest.terrainCount,
                startedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            };
        }

        private static void EnsureLayerSlots(
            PaintContextFile file, int layers, TerrainSnapshotEntry entry, string[] names)
        {
            while (file.layers.Count < layers)
            {
                var index = file.layers.Count;
                file.layers.Add(new PaintLayerContext
                {
                    index = index,
                    semantic = names != null && index < names.Length ? names[index] : "layer_" + index,
                    terrainLayer = ResolveTerrainLayerName(entry, index),
                    joint = new long[HeightBandCount * SlopeBandCount],
                });
            }
        }

        private static string ResolveTerrainLayerName(TerrainSnapshotEntry entry, int index)
        {
            if (entry.layerStats == null || index >= entry.layerStats.Count)
                return "layer_" + index;
            return entry.layerStats[index]?.name ?? "layer_" + index;
        }

        /// <summary>
        ///     Index to semantic name, read straight off the palette.
        /// </summary>
        /// <remarks>
        ///     Built from the palette's own public <see cref="WorldSurfacePalette.Mappings"/> rather than the City
        ///     pipeline's <c>BuildSemanticNames</c> helper, which is <c>internal</c> to the
        ///     <c>Zombera.World.City.Editor</c> assembly and so is not visible from this one. Mappings is the authored
        ///     source that helper derives from, so the two cannot disagree about a layer's name.
        /// </remarks>
        private static string[] ResolveSemanticNames()
        {
            var palette = AssetDatabase.LoadAssetAtPath<WorldSurfacePalette>(SurfacePaletteAssetPath);
            if (palette == null || palette.Mappings == null)
                return null;

            var names = new string[WorldSurfacePalette.MaxLayerIndex + 1];
            for (var i = 0; i < palette.Mappings.Count; i++)
            {
                var mapping = palette.Mappings[i];
                if (mapping == null || mapping.LayerIndex < 0 || mapping.LayerIndex >= names.Length)
                    continue;
                names[mapping.LayerIndex] = mapping.SemanticName;
            }

            return names;
        }

        private static void Write(string dir, PaintContextFile file)
        {
            TerrainSnapshotIO.EnsureDirectory(dir);
            TerrainSnapshotIO.WriteText(Path.Combine(dir, ContextFile), JsonUtility.ToJson(file, true));
            TerrainSnapshotIO.WriteText(Path.Combine(dir, ContextReportFile), Render(file));
        }

        // ------------------------------------------------------------------ report

        private static string Render(PaintContextFile file)
        {
            var text = new StringBuilder();
            text.Append("# paint x terrain context - ").AppendLine(file.label);
            text.Append("scanned ").Append(file.terrainsScanned).Append('/').Append(file.terrainCount)
                .Append(" tiles, stride ").Append(file.stride)
                .Append(", ").Append(file.cells).Append(" cells, ")
                .Append(file.emptyCells).Append(" unpainted, ")
                .Append(Share(file.belowSeaCells, file.cells)).AppendLine(" at or below sea level");
            text.Append("height bands: ").Append(HeightBandSize).Append("m from ").Append(HeightBandMin)
                .Append("; slope bands: ").Append(SlopeBandSize).AppendLine(" degrees");
            text.AppendLine();
            text.AppendLine("layer  semantic        cells     share   height p10..p90 (mode)      slope p10..p90 (mode)");
            AppendLayerRows(text, file);
            text.AppendLine();
            text.AppendLine("strongest (heightBand, slopeBand) cells per layer - the rule, read directly:");
            AppendJointRows(text, file);
            return text.ToString();
        }

        private static void AppendLayerRows(StringBuilder text, PaintContextFile file)
        {
            foreach (var layer in file.layers)
            {
                if (layer.cells == 0)
                    continue;
                var height = Marginal(layer, heightAxis: true);
                var slope = Marginal(layer, heightAxis: false);
                text.Append(layer.index.ToString().PadLeft(5)).Append("  ")
                    .Append(Trim(layer.semantic, 14).PadRight(14)).Append(' ')
                    .Append(layer.cells.ToString().PadLeft(9)).Append(' ')
                    .Append(Share(layer.cells, file.cells).PadLeft(8)).Append("   ")
                    .Append(Range(height).PadRight(24)).Append(' ')
                    .Append(Range(slope)).AppendLine();
            }
        }

        private static void AppendJointRows(StringBuilder text, PaintContextFile file)
        {
            foreach (var layer in file.layers)
            {
                if (layer.cells == 0)
                    continue;
                text.Append("  ").Append(Trim(layer.semantic, 14).PadRight(14));
                for (var i = 0; i < TopJointCells; i++)
                {
                    if (!TryTopJoint(layer, i, out var heightBand, out var slopeBand, out var share))
                        break;
                    text.Append("   h ").Append((HeightBandMin + heightBand * HeightBandSize).ToString().PadLeft(5))
                        .Append("..").Append((HeightBandMin + (heightBand + 1) * HeightBandSize).ToString().PadLeft(5))
                        .Append("m  s ").Append((slopeBand * SlopeBandSize).ToString().PadLeft(2)).Append("..")
                        .Append(((slopeBand + 1) * SlopeBandSize).ToString().PadLeft(2)).Append("deg  ")
                        .Append(share.PadLeft(6));
                }

                text.AppendLine();
            }
        }

        private static bool TryTopJoint(
            PaintLayerContext layer, int rank, out int heightBand, out int slopeBand, out string share)
        {
            heightBand = 0;
            slopeBand = 0;
            share = string.Empty;
            var used = new HashSet<int>();
            for (var i = 0; i <= rank; i++)
            {
                var best = -1L;
                var bestSlot = -1;
                for (var slot = 0; slot < layer.joint.Length; slot++)
                {
                    if (used.Contains(slot) || layer.joint[slot] <= best)
                        continue;
                    best = layer.joint[slot];
                    bestSlot = slot;
                }

                if (bestSlot < 0)
                    return false;
                used.Add(bestSlot);
                if (i < rank)
                    continue;
                heightBand = bestSlot / SlopeBandCount;
                slopeBand = bestSlot % SlopeBandCount;
                // Share of everything this layer covers, so the four rows read as "this much of the layer is here".
                share = Share(best, layer.cells);
            }

            return true;
        }

        /// <summary>Height or slope marginal for one layer, as band counts.</summary>
        private static long[] Marginal(PaintLayerContext layer, bool heightAxis)
        {
            var bands = heightAxis ? HeightBandCount : SlopeBandCount;
            var other = heightAxis ? SlopeBandCount : HeightBandCount;
            var counts = new long[bands];
            for (var band = 0; band < bands; band++)
            {
                for (var k = 0; k < other; k++)
                {
                    var slot = heightAxis ? band * SlopeBandCount + k : k * SlopeBandCount + band;
                    counts[band] += layer.joint[slot];
                }
            }

            return counts;
        }

        /// <summary>p10..p90 span and the modal band, in the axis's own units.</summary>
        private static string Range(long[] counts)
        {
            long total = 0;
            foreach (var count in counts)
                total += count;
            if (total == 0)
                return "-";

            // The two axes have different band counts, which is what identifies the axis here.
            var heightAxis = counts.Length == HeightBandCount;
            var size = heightAxis ? HeightBandSize : SlopeBandSize;
            var minimum = heightAxis ? HeightBandMin : 0;
            var p10 = BandAt(counts, total, 0.10d);
            var p90 = BandAt(counts, total, 0.90d);
            var mode = BandAt(counts, total, 0.50d);
            return $"{minimum + p10 * size}..{minimum + (p90 + 1) * size} (mode {minimum + mode * size})";
        }

        private static int BandAt(long[] counts, long total, double percentile)
        {
            var target = (long)(total * percentile);
            long running = 0;
            for (var band = 0; band < counts.Length; band++)
            {
                running += counts[band];
                if (running >= target)
                    return band;
            }

            return counts.Length - 1;
        }

        private static string Share(long part, long whole) =>
            whole <= 0 ? "0" : (part / (double)whole).ToString("P2", CultureInfo.InvariantCulture);

        private static string Trim(string value, int width)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            return value.Length <= width ? value : value.Substring(0, width);
        }
    }
}
