// TerrainSnapshotInventory.cs
// Aggregates a snapshot manifest into a per-layer "what is actually painted" report across the whole terrain grid.

using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Zombera.Editor.TerrainSnapshot
{
    public static class TerrainSnapshotInventory
    {
        public static string Run(string label)
        {
            var dir = TerrainSnapshotIO.SnapshotDir(label);
            var manifest = TerrainSnapshotCapture.ReadManifest(dir);
            if (manifest == null)
                return "inventory failed: no manifest at " + dir;

            var path = Path.Combine(dir, "inventory.md");
            TerrainSnapshotIO.WriteText(path, Render(manifest));
            return $"inventory label={label} report={path}";
        }

        private static string Render(TerrainSnapshotManifest manifest)
        {
            var totals = new LayerTotals(manifest.layers.Count);
            var tilesPerLayer = new Dictionary<int, int>();
            var heightRange = new HeightRange();

            foreach (var entry in manifest.terrains)
                Accumulate(entry, totals, tilesPerLayer, heightRange);

            var builder = new StringBuilder();
            builder.AppendLine($"# Terrain paint inventory — `{manifest.label}`");
            builder.AppendLine();
            builder.AppendLine($"- Scene: `{manifest.scenePath}`");
            builder.AppendLine($"- Captured (UTC): `{manifest.createdUtc}`");
            builder.AppendLine($"- Terrains: **{manifest.terrains.Count}** / {manifest.terrainCount} (complete: {manifest.complete})");
            builder.AppendLine($"- Alphamap: {FirstAlpha(manifest)}², layers: {manifest.layers.Count}");
            builder.AppendLine($"- Terrain height range: {heightRange.Min:F1} m .. {heightRange.Max:F1} m");
            builder.AppendLine();
            builder.AppendLine("## Layer usage");
            builder.AppendLine();
            builder.AppendLine("| Layer | Name | Terrains using it | Total painted cells | Grid coverage | Max weight |");
            builder.AppendLine("|---|---|---|---|---|---|");

            var totalCells = (long)manifest.terrains.Count * FirstAlpha(manifest) * FirstAlpha(manifest);
            for (var i = 0; i < manifest.layers.Count; i++)
            {
                var legend = manifest.layers[i];
                var cells = totals.Painted[i];
                var coverage = totalCells > 0 ? 100.0 * cells / totalCells : 0.0;
                builder.AppendLine(
                    $"| {legend.index} | {legend.name} | {tilesPerLayer.GetValueOrDefault(legend.index)} " +
                    $"| {cells:N0} | {coverage:F2}% | {totals.MaxWeight[i] / 255f:F2} |");
            }
            builder.AppendLine();
            builder.AppendLine("## Unused layers");
            builder.AppendLine();
            AppendUnused(builder, manifest.layers, totals);
            return builder.ToString();
        }

        private static void AppendUnused(
            StringBuilder builder,
            List<TerrainLayerLegend> layers,
            LayerTotals totals)
        {
            var unused = new List<string>();
            for (var i = 0; i < layers.Count; i++)
            {
                if (totals.Painted[i] == 0)
                    unused.Add($"`{layers[i].index}` {layers[i].name}");
            }
            builder.AppendLine(unused.Count == 0 ? "None — every layer has paint." : string.Join(", ", unused));
            builder.AppendLine();
        }

        private static void Accumulate(
            TerrainSnapshotEntry entry,
            LayerTotals totals,
            Dictionary<int, int> tilesPerLayer,
            HeightRange heightRange)
        {
            heightRange.Min = System.Math.Min(heightRange.Min, entry.posY);
            heightRange.Max = System.Math.Max(heightRange.Max, entry.posY + entry.sizeY);
            if (entry.layerStats == null)
                return;

            var localSeen = new HashSet<int>();
            foreach (var stat in entry.layerStats)
            {
                if (stat.index < 0 || stat.index >= totals.Painted.Length)
                    continue;
                totals.Painted[stat.index] += stat.paintedCells;
                totals.MaxWeight[stat.index] = System.Math.Max(totals.MaxWeight[stat.index], stat.maxWeightByte);
                if (stat.paintedCells > 0)
                    localSeen.Add(stat.index);
            }

            foreach (var index in localSeen)
                tilesPerLayer[index] = tilesPerLayer.GetValueOrDefault(index) + 1;
        }

        private static int FirstAlpha(TerrainSnapshotManifest manifest)
        {
            foreach (var entry in manifest.terrains)
                return entry.alphamapResolution;
            return 0;
        }

        private sealed class LayerTotals
        {
            internal LayerTotals(int count)
            {
                Painted = new long[count];
                MaxWeight = new int[count];
            }

            internal long[] Painted { get; }
            internal int[] MaxWeight { get; }
        }

        private sealed class HeightRange
        {
            internal float Min = float.MaxValue;
            internal float Max = float.MinValue;
        }
    }
}
