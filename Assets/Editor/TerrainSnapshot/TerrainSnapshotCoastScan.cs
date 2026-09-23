// TerrainSnapshotCoastScan.cs
// Measures BEACH behaviour along a snapshot's own coastline, in C# so a full pass is seconds rather
// than the tens of minutes a scripted pass over 37.9M cells costs.
//
// WHAT IT ANSWERS
//   1. What share of the coastline actually carries a beach? A generator that sands every coast
//      reads ~100%, which is the "beaches are on everything" symptom.
//   2. How much does beach WIDTH vary? A near-constant inland run means the beach has no width
//      variation; a long tail means some coasts are wide and some are absent.
//
// A "coastal cell" is land (world Y > 0) with a cardinal water neighbour (world Y <= 0). Corner cells
// that face water on both axes are skipped so a width measurement has one unambiguous inland
// direction. Beach layers are the sand semantics the palette authors: Sand, BlackSand, WetSand.
//
// CHUNKED AND RESUMABLE, for the same reason every other snapshot pass is: 144 tiles of 512x512 is
// past what one MCP call may do, so state accumulates in the snapshot folder and a repeat continues.
//
// USAGE
//     TerrainSnapshotCoastScan.Run("beach-baseline")     // as often as needed; each call does N tiles
//     ... change the paint, rebuild, capture a new snapshot ...
//     TerrainSnapshotCoastScan.Run("beach-after")
//     then compare the two coast-beach.md reports.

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
    /// <summary>Chunked coastal beach scan over a snapshot's alphamap and heightmap payloads.</summary>
    public static class TerrainSnapshotCoastScan
    {
        /// <summary>Tiles per call, small enough that one MCP call stays inside the client timeout.</summary>
        public const int DefaultChunkSize = 24;

        /// <summary>How far inland a width measurement walks before it clips.</summary>
        public const int MaxRun = 30;

        /// <summary>
        ///     Land further than this many cells from ANY water counts as "far" - roughly 49 m at this world's
        ///     1.96 m alphamap cells. A beach needs real width, so a plain "has a water neighbour" test called
        ///     every row behind the waterline inland and could not tell a deep beach from a genuine leak: a
        ///     60 m beach has exactly ONE row touching water.
        /// </summary>
        public const int FarFromWaterCells = 25;

        private const string StateFile = "coast-scan.json";
        private const string ReportFile = "coast-beach.md";

        private static readonly bool[] BeachLayerMask = BuildBeachLayerMask();

        /// <summary>Scans up to <paramref name="chunkSize"/> not-yet-scanned tiles into the label's state.</summary>
        public static string Run(string label, int chunkSize = DefaultChunkSize)
        {
            var dir = TerrainSnapshotIO.SnapshotDir(label);
            var manifest = TerrainSnapshotCapture.ReadManifest(dir);
            if (manifest == null)
                return "coast scan failed: no manifest at " + dir + " - capture the snapshot first";

            var file = LoadOrCreate(dir, label, manifest);
            var scanned = new HashSet<string>(file.scanned, StringComparer.Ordinal);
            var processed = 0;
            foreach (var entry in manifest.terrains)
            {
                if (processed >= Mathf.Max(1, chunkSize))
                    break;
                if (entry == null || scanned.Contains(entry.name))
                    continue;
                if (!ScanTerrain(dir, entry, file))
                    continue;
                file.scanned.Add(entry.name);
                processed++;
            }

            file.terrainsScanned = file.scanned.Count;
            file.complete = file.terrainsScanned >= manifest.terrainCount;
            file.updatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            Write(dir, file);
            return $"coast scan label={label} processed={processed} scanned={file.terrainsScanned}/" +
                   $"{manifest.terrainCount} complete={file.complete} coastal={file.coastalCells} " +
                   $"beach={file.beachCells} report={Path.Combine(dir, ReportFile)}";
        }

        /// <summary>Discards a label's scan so the next Run starts from nothing.</summary>
        public static string Reset(string label)
        {
            var path = Path.Combine(TerrainSnapshotIO.SnapshotDir(label), StateFile);
            if (File.Exists(path))
                File.Delete(path);
            return "coast scan reset label=" + label;
        }

        // ------------------------------------------------------------------ scan

        private static bool ScanTerrain(string dir, TerrainSnapshotEntry entry, CoastScanFile file)
        {
            var alpha = TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.AlphaPath(dir, entry.name));
            var packedHeights = TerrainSnapshotIO.ReadGzip(TerrainSnapshotIO.HeightPath(dir, entry.name));
            if (alpha == null || packedHeights == null || entry.layerCount <= 0 || entry.alphamapResolution <= 0)
                return false;
            var width = entry.alphamapResolution;
            if (alpha.Length % (width * entry.layerCount) != 0)
                return false;
            var height = alpha.Length / (width * entry.layerCount);

            var heights = TerrainSnapshotPacking.UnpackHeightmap(packedHeights, entry.heightmapResolution);
            var water = BuildWaterMask(heights, entry, width, height);
            var farFromWater = BuildFarFromWaterMask(water, width, height);
            if (file.cellSizeMeters <= 0f)
                file.cellSizeMeters = entry.sizeX / Mathf.Max(1, width - 1);

            ScanCoast(alpha, water, farFromWater, width, height, entry.layerCount, file);
            return true;
        }

        /// <summary>
        ///     True where no water lies within <see cref="FarFromWaterCells"/> cells, by iterative dilation:
        ///     each pass grows the reached set by one cell, so a cell's pass number IS its distance to water.
        /// </summary>
        private static bool[] BuildFarFromWaterMask(bool[] water, int width, int height)
        {
            var reached = (bool[])water.Clone();
            var scratch = new bool[reached.Length];
            for (var pass = 1; pass <= FarFromWaterCells; pass++)
            {
                System.Array.Copy(reached, scratch, reached.Length);
                DilateOnce(scratch, reached, width, height);
            }

            // Anything still unreached after the walk is further from water than the threshold.
            for (var i = 0; i < reached.Length; i++)
                reached[i] = !reached[i];
            return reached;
        }

        /// <summary>Marks every cell adjacent to a reached cell, reading <paramref name="from"/>.</summary>
        private static void DilateOnce(bool[] from, bool[] into, int width, int height)
        {
            for (var z = 0; z < height; z++)
            {
                var row = z * width;
                for (var x = 0; x < width; x++)
                {
                    var cell = row + x;
                    if (into[cell])
                        continue;
                    if (x > 0 && from[cell - 1])
                        into[cell] = true;
                    else if (x < width - 1 && from[cell + 1])
                        into[cell] = true;
                    else if (z > 0 && from[cell - width])
                        into[cell] = true;
                    else if (z < height - 1 && from[cell + width])
                        into[cell] = true;
                }
            }
        }

        /// <summary>True where the ground is at or below sea level, on the alphamap grid.</summary>
        private static bool[] BuildWaterMask(float[,] heights, TerrainSnapshotEntry entry, int width, int height)
        {
            var water = new bool[width * height];
            var resolution = entry.heightmapResolution;
            for (var z = 0; z < height; z++)
            {
                var hz = Mathf.Clamp(Mathf.RoundToInt((z + 0.5f) / height * (resolution - 1)), 0, resolution - 1);
                for (var x = 0; x < width; x++)
                {
                    var hx = Mathf.Clamp(Mathf.RoundToInt((x + 0.5f) / width * (resolution - 1)), 0, resolution - 1);
                    var worldY = heights[hz, hx] * entry.sizeY + entry.posY;
                    water[z * width + x] = worldY <= 0f;
                }
            }

            return water;
        }

        private static void ScanCoast(
            byte[] alpha,
            bool[] water,
            bool[] farFromWater,
            int width,
            int height,
            int layers,
            CoastScanFile file)
        {
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var cell = z * width + x;
                    if (water[cell])
                        continue;
                    if (!TryResolveInlandStep(water, width, height, x, z, out var stepX, out var stepZ))
                    {
                        // NOT coastal. Only cells that are also FAR from any water are counted, so a beach
                        // with real width cannot inflate the figure the way it did when this was a plain
                        // neighbour test - that version reported thousands of legitimate beach rows as inland.
                        if (farFromWater[cell])
                        {
                            file.farDominant[Mathf.Max(0, DominantLayer(alpha, cell, layers))]++;
                            file.farCells++;
                        }

                        continue;
                    }

                    file.coastalCells++;
                    var layer = DominantLayer(alpha, cell, layers);
                    if (!IsBeachLayer(layer))
                        continue;

                    file.beachCells++;
                    file.beachByLayer[layer]++;
                    var run = MeasureRun(alpha, water, width, height, layers, x, z, stepX, stepZ);
                    file.runHistogram[run]++;
                }
            }
        }

        /// <summary>
        ///     The single inland direction for a coastal cell, or false when the cell is not coastal or
        ///     faces water on both axes (ambiguity would make the width measurement meaningless).
        /// </summary>
        private static bool TryResolveInlandStep(
            bool[] water,
            int width,
            int height,
            int x,
            int z,
            out int stepX,
            out int stepZ)
        {
            stepX = 0;
            stepZ = 0;
            var facing = 0;
            var axisX = false;
            var axisZ = false;
            if (x > 0 && water[(z * width) + x - 1])
            {
                stepX = 1;
                facing++;
                axisX = true;
            }

            if (x < width - 1 && water[(z * width) + x + 1])
            {
                stepX = -1;
                facing++;
                axisX = true;
            }

            if (z > 0 && water[((z - 1) * width) + x])
            {
                stepZ = 1;
                facing++;
                axisZ = true;
            }

            if (z < height - 1 && water[((z + 1) * width) + x])
            {
                stepZ = -1;
                facing++;
                axisZ = true;
            }

            if (facing == 0)
                return false;
            if (axisX && axisZ)
            {
                stepX = 0;
                stepZ = 0;
                return false;
            }

            return true;
        }

        /// <summary>Consecutive beach-dominant cells inland from the waterline, clipped at MaxRun.</summary>
        private static int MeasureRun(
            byte[] alpha,
            bool[] water,
            int width,
            int height,
            int layers,
            int x,
            int z,
            int stepX,
            int stepZ)
        {
            var run = 0;
            var cx = x;
            var cz = z;
            for (var i = 0; i < MaxRun; i++)
            {
                cx += stepX;
                cz += stepZ;
                if (cx < 0 || cz < 0 || cx >= width || cz >= height)
                    break;
                var cell = cz * width + cx;
                if (water[cell] || !IsBeachLayer(DominantLayer(alpha, cell, layers)))
                    break;
                run++;
            }

            return run;
        }

        private static int DominantLayer(byte[] alpha, int cell, int layers)
        {
            var offset = cell * layers;
            if (offset < 0 || offset + layers > alpha.Length)
                return -1;
            var best = -1;
            var bestWeight = 0;
            for (var layer = 0; layer < layers; layer++)
            {
                if (alpha[offset + layer] <= bestWeight)
                    continue;
                bestWeight = alpha[offset + layer];
                best = layer;
            }

            return best;
        }

        private static bool IsBeachLayer(int layer) =>
            layer >= 0 && layer < BeachLayerMask.Length && BeachLayerMask[layer];

        private static bool[] BuildBeachLayerMask()
        {
            var mask = new bool[WorldSurfacePalette.MaxLayerIndex + 1];
            mask[6] = true;   // Sand
            mask[21] = true;  // BlackSand
            mask[31] = true;  // WetSand
            return mask;
        }

        // ------------------------------------------------------------------ state

        private static CoastScanFile LoadOrCreate(string dir, string label, TerrainSnapshotManifest manifest)
        {
            var path = Path.Combine(dir, StateFile);
            var json = TerrainSnapshotIO.ReadTextIfExists(path);
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var loaded = JsonUtility.FromJson<CoastScanFile>(json);
                    if (loaded != null && loaded.runHistogram != null &&
                        loaded.runHistogram.Length == MaxRun + 1 && loaded.beachByLayer != null)
                        return loaded;
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"[TerrainSnapshotCoastScan] unreadable state at {path}: {exception.Message}");
                }
            }

            return new CoastScanFile
            {
                label = label,
                terrainCount = manifest.terrainCount,
                runHistogram = new long[MaxRun + 1],
                beachByLayer = new long[WorldSurfacePalette.MaxLayerIndex + 1],
                inlandDominant = new long[WorldSurfacePalette.MaxLayerIndex + 1],
                farDominant = new long[WorldSurfacePalette.MaxLayerIndex + 1],
                startedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            };
        }

        private static void Write(string dir, CoastScanFile file)
        {
            TerrainSnapshotIO.EnsureDirectory(dir);
            TerrainSnapshotIO.WriteText(Path.Combine(dir, StateFile), JsonUtility.ToJson(file, true));
            TerrainSnapshotIO.WriteText(Path.Combine(dir, ReportFile), Render(file));
        }

        // ------------------------------------------------------------------ report

        private static string Render(CoastScanFile file)
        {
            var text = new StringBuilder();
            text.Append("# coastal beaches - ").AppendLine(file.label);
            text.Append("scanned ").Append(file.terrainsScanned).Append('/').Append(file.terrainCount)
                .Append(" tiles, ").Append(file.coastalCells).AppendLine(" coastal cells (land with a water neighbour)");
            text.Append("beach cells ").Append(file.beachCells).Append("  = ")
                .Append(Share(file.beachCells, file.coastalCells)).AppendLine(" of the coastline");
            text.Append("one alphamap cell = ").Append(file.cellSizeMeters.ToString("F2", CultureInfo.InvariantCulture))
                .AppendLine(" m");
            text.AppendLine();
            AppendLayerRows(text, file);
            AppendInlandRows(text, file);
            AppendWidthRows(text, file);
            return text.ToString();
        }

        private static void AppendLayerRows(StringBuilder text, CoastScanFile file)
        {
            text.AppendLine("dominant sand layer on the coastline:");
            for (var layer = 0; layer < file.beachByLayer.Length; layer++)
            {
                if (file.beachByLayer[layer] == 0)
                    continue;
                text.Append("  layer ").Append(layer.ToString().PadLeft(2)).Append("  ")
                    .Append(file.beachByLayer[layer].ToString().PadLeft(12)).Append("  ")
                    .Append(Share(file.beachByLayer[layer], file.coastalCells)).AppendLine();
            }

            text.AppendLine();
        }

        /// <summary>
        ///     What dominates the land that is FAR from any water - further than
        ///     <see cref="FarFromWaterCells"/> cells. This is the table that says whether pale sand away from
        ///     the coast is a beach leaking inland or the dry biome's own sand, which no beach rule controls.
        /// </summary>
        private static void AppendInlandRows(StringBuilder text, CoastScanFile file)
        {
            text.Append("land further than ").Append(FarFromWaterCells)
                .Append(" cells (~").Append((FarFromWaterCells * 1.96f).ToString("F0", CultureInfo.InvariantCulture))
                .Append(" m) from any water: ").Append(file.farCells).AppendLine(" cells");
            if (file.farDominant == null)
                return;
            for (var layer = 0; layer < file.farDominant.Length; layer++)
            {
                if (file.farDominant[layer] == 0)
                    continue;
                text.Append("  layer ").Append(layer.ToString().PadLeft(2)).Append("  ")
                    .Append(file.farDominant[layer].ToString().PadLeft(12)).Append("  ")
                    .Append(Share(file.farDominant[layer], file.farCells)).AppendLine();
            }

            text.AppendLine();
        }

        private static void AppendWidthRows(StringBuilder text, CoastScanFile file)        {
            text.Append("beach width - inland run of sand from the waterline (beach cells only, ")
                .Append(file.beachCells).AppendLine(" of them):");
            for (var run = 0; run < file.runHistogram.Length; run++)
            {
                if (file.runHistogram[run] == 0)
                    continue;
                var metres = run * file.cellSizeMeters;
                var clipped = run >= MaxRun ? "+ (clipped)" : string.Empty;
                text.Append("  run ").Append(run.ToString().PadLeft(2)).Append("  ")
                    .Append(metres.ToString("F0", CultureInfo.InvariantCulture).PadLeft(5)).Append(" m ")
                    .Append(clipped.PadRight(11)).Append(file.runHistogram[run].ToString().PadLeft(10))
                    .Append("  ").Append(Share(file.runHistogram[run], file.beachCells)).AppendLine();
            }

            text.Append("  not a beach at all: ").Append((file.coastalCells - file.beachCells).ToString().PadLeft(10))
                .Append("  ").Append(Share(file.coastalCells - file.beachCells, file.coastalCells))
                .AppendLine(" of the coastline");
        }

        private static string Share(long part, long whole) =>
            whole <= 0 ? "0" : (part / (double)whole).ToString("P2", CultureInfo.InvariantCulture);
    }

    /// <summary>Accumulated coastal beach state for one snapshot label.</summary>
    [Serializable]
    public class CoastScanFile
    {
        public string label;
        public int terrainCount;
        public int terrainsScanned;
        public bool complete;
        public long coastalCells;
        public long beachCells;
        public long inlandCells;
        public long farCells;
        public float cellSizeMeters;
        public long[] beachByLayer;
        public long[] inlandDominant;
        public long[] farDominant;
        public long[] runHistogram;
        public string startedUtc;
        public string updatedUtc;
        public List<string> scanned = new();
    }
}
