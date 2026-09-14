// TerrainSnapshotDiffMarkdown.cs
// Renders a TerrainSnapshotDiffReport as a human-readable markdown report with world-space bounds.

using System.Globalization;
using System.Text;

namespace Zombera.Editor.TerrainSnapshot
{
    internal static class TerrainSnapshotDiffMarkdown
    {
        internal static string Render(TerrainSnapshotDiffReport report)
        {
            var builder = new StringBuilder();
            builder.AppendLine($"# Terrain paint diff — `{report.baselineLabel}` → `{report.compareLabel}`");
            builder.AppendLine();
            builder.AppendLine($"Generated (UTC): `{report.generatedUtc}`");
            builder.AppendLine();
            builder.AppendLine($"- Terrains compared: **{report.terrainsCompared}**");
            builder.AppendLine($"- Terrains changed: **{report.terrainsChanged}**");
            AppendOneSided(builder, "Only in baseline", report.terrainsOnlyInBaseline);
            AppendOneSided(builder, "Only in compare", report.terrainsOnlyInCompare);
            builder.AppendLine();

            if (report.changes.Count == 0)
            {
                builder.AppendLine("No terrain paint or height changes detected.");
                return builder.ToString();
            }

            AppendOverview(builder, report);
            foreach (var change in report.changes)
                AppendTerrain(builder, change);
            return builder.ToString();
        }

        private static void AppendOneSided(StringBuilder builder, string title, System.Collections.Generic.List<string> names)
        {
            if (names == null || names.Count == 0)
                return;
            builder.AppendLine($"- {title}: {string.Join(", ", names)}");
        }

        private static void AppendOverview(StringBuilder builder, TerrainSnapshotDiffReport report)
        {
            builder.AppendLine("## Changed terrains");
            builder.AppendLine();
            builder.AppendLine("| Terrain | World origin (X,Z) | Alphamap cells | Alphamap % | Top gain | Top loss | Height cells | Rise / Drop (m) |");
            builder.AppendLine("|---|---|---|---|---|---|---|---|");

            foreach (var change in report.changes)
            {
                var percent = change.alphaCellsTotal > 0
                    ? 100f * change.alphaCellsChanged / change.alphaCellsTotal
                    : 0f;
                builder.AppendLine(
                    $"| `{change.name}` | {N(change.posX)}, {N(change.posZ)} | {change.alphaCellsChanged:N0} | {percent:F2}% " +
                    $"| {TopLayer(change, gained: true)} | {TopLayer(change, gained: false)} " +
                    $"| {change.heightCellsChanged:N0} | +{N(change.heightMaxRise)} / {N(change.heightMaxDrop)} |");
            }
            builder.AppendLine();
        }

        private static string TopLayer(TerrainChange change, bool gained)
        {
            TerrainLayerChange best = null;
            foreach (var layer in change.layers)
            {
                var amount = gained ? layer.weightGained : layer.weightLost;
                var bestAmount = best == null ? 0f : (gained ? best.weightGained : best.weightLost);
                if (amount <= bestAmount)
                    continue;
                best = layer;
            }
            if (best == null)
                return "—";
            var value = gained ? best.weightGained : best.weightLost;
            return $"#{best.index} {best.name} ({(gained ? "+" : "-")}{value:F1})";
        }

        private static void AppendTerrain(StringBuilder builder, TerrainChange change)
        {
            builder.AppendLine($"## `{change.name}`");
            builder.AppendLine();
            builder.AppendLine($"Tile origin `({N(change.posX)}, {N(change.posZ)})`, size `({N(change.sizeX)} x {N(change.sizeZ)})`.");
            builder.AppendLine();

            if (change.alphamapChanged)
                AppendAlphamapSection(builder, change);
            if (change.heightChanged)
                AppendHeightSection(builder, change);
            if (!string.IsNullOrEmpty(change.deltaImage))
                builder.AppendLine($"Change visual: `{change.deltaImage}` (R = weight gained, G = weight lost, B = height moved).");
            builder.AppendLine();
        }

        private static void AppendAlphamapSection(StringBuilder builder, TerrainChange change)
        {
            builder.AppendLine($"**Alphamap** — {change.alphaCellsChanged:N0} / {change.alphaCellsTotal:N0} cells moved.");
            builder.AppendLine();
            if (change.alphaMaxX >= change.alphaMinX && change.alphaMaxZ >= change.alphaMinZ)
            {
                var bounds = WorldBounds(
                    change.posX, change.posZ, change.sizeX, change.sizeZ,
                    change.alphaWidth, change.alphaHeight,
                    change.alphaMinX, change.alphaMinZ, change.alphaMaxX, change.alphaMaxZ);
                builder.AppendLine(
                    $"Bounds: alphamap `({change.alphaMinX},{change.alphaMinZ})`–`({change.alphaMaxX},{change.alphaMaxZ})` → " +
                    $"world X `{bounds.minX:F1}..{bounds.maxX:F1}`, Z `{bounds.minZ:F1}..{bounds.maxZ:F1}` " +
                    $"({bounds.sizeX:F1} x {bounds.sizeZ:F1} m).");
                builder.AppendLine();
            }

            if (change.layers.Count == 0)
                return;

            builder.AppendLine("| Layer | Name | Gained cells | Lost cells | +weight cells | -weight cells | Weight gained | Weight lost | Max weight |");
            builder.AppendLine("|---|---|---|---|---|---|---|---|---|");
            foreach (var layer in change.layers)
            {
                builder.AppendLine(
                    $"| {layer.index} | {layer.name} | {layer.cellsGained:N0} | {layer.cellsLost:N0} " +
                    $"| {layer.cellsIncreased:N0} | {layer.cellsDecreased:N0} " +
                    $"| {layer.weightGained:F1} | {layer.weightLost:F1} | {layer.maxWeightByte / 255f:F2} |");
            }
            builder.AppendLine();
        }

        private static void AppendHeightSection(StringBuilder builder, TerrainChange change)
        {
            builder.AppendLine(
                $"**Heightmap** — {change.heightCellsChanged:N0} / {change.heightCellsTotal:N0} samples moved, " +
                $"max rise `+{N(change.heightMaxRise)} m`, max drop `{N(change.heightMaxDrop)} m`, " +
                $"net volume `{N(change.heightVolumeDelta)} m³`.");
            builder.AppendLine();

            if (change.heightMaxX < change.heightMinX || change.heightMaxZ < change.heightMinZ)
                return;

            var bounds = WorldBounds(
                change.posX, change.posZ, change.sizeX, change.sizeZ,
                change.heightResolution, change.heightResolution,
                change.heightMinX, change.heightMinZ, change.heightMaxX, change.heightMaxZ);
            builder.AppendLine(
                $"Bounds: sample `({change.heightMinX},{change.heightMinZ})`–`({change.heightMaxX},{change.heightMaxZ})` → " +
                $"world X `{bounds.minX:F1}..{bounds.maxX:F1}`, Z `{bounds.minZ:F1}..{bounds.maxZ:F1}`.");
            builder.AppendLine();
        }

        private struct WorldRect
        {
            internal float minX;
            internal float maxX;
            internal float minZ;
            internal float maxZ;
            internal float sizeX => maxX - minX;
            internal float sizeZ => maxZ - minZ;
        }

        private static WorldRect WorldBounds(
            float originX,
            float originZ,
            float sizeX,
            float sizeZ,
            int cellsX,
            int cellsZ,
            int minCellX,
            int minCellZ,
            int maxCellX,
            int maxCellZ)
        {
            return new WorldRect
            {
                minX = originX + minCellX / (float)cellsX * sizeX,
                maxX = originX + (maxCellX + 1) / (float)cellsX * sizeX,
                minZ = originZ + minCellZ / (float)cellsZ * sizeZ,
                maxZ = originZ + (maxCellZ + 1) / (float)cellsZ * sizeZ,
            };
        }

        private static string N(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
