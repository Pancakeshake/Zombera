// TerrainPaintMarkerReport.cs
// Renders the marker audit as markdown: one summary table plus a detail block per marker.

using System.Globalization;
using System.Text;

namespace Zombera.Editor.TerrainSnapshot
{
    internal static class TerrainPaintMarkerReport
    {
        private const int TopLayerRows = 8;

        internal static string Render(MarkerAuditReport report)
        {
            var builder = new StringBuilder();
            builder.AppendLine($"# Terrain paint markers — {report.markerCount} finding(s)");
            builder.AppendLine();
            builder.AppendLine($"- Scene: `{report.scenePath}`");
            builder.AppendLine($"- Generated (UTC): `{report.generatedUtc}`");
            builder.AppendLine($"- Discovery prefix: `{report.prefix}` (or any object carrying a `TerrainPaintMarker`)");
            builder.AppendLine();

            if (report.findings.Count == 0)
            {
                builder.AppendLine(
                    $"No markers found. Name a GameObject with the `{report.prefix}` prefix, " +
                    "or add a `TerrainPaintMarker` component to it.");
                return builder.ToString();
            }

            AppendSummary(builder, report);
            for (var i = 0; i < report.findings.Count; i++)
                AppendFinding(builder, report.findings[i], i + 1);
            AppendWarnings(builder, report);
            return builder.ToString();
        }

        private static void AppendSummary(StringBuilder builder, MarkerAuditReport report)
        {
            builder.AppendLine("## Summary");
            builder.AppendLine();
            builder.AppendLine("| # | Marker | Severity | World (X, Z) | Tile | Dominant layer here | Height (m) | Max slope | Issue |");
            builder.AppendLine("|---|---|---|---|---|---|---|---|---|");

            for (var i = 0; i < report.findings.Count; i++)
            {
                var finding = report.findings[i];
                var tile = finding.tiles.Count > 0 ? finding.tiles[0] : null;
                builder.AppendLine(
                    $"| {i + 1} | `{finding.name}` | {finding.severity} | {N(finding.posX)}, {N(finding.posZ)} " +
                    $"| {tile?.terrainName ?? "—"} | {tile?.dominantLayer ?? "—"} " +
                    $"| {HeightText(tile)} | {SlopeText(tile)} | {OneLine(finding.issue)} |");
            }
            builder.AppendLine();
        }

        private static void AppendFinding(StringBuilder builder, MarkerFinding finding, int ordinal)
        {
            builder.AppendLine($"## {ordinal}. `{finding.name}` — {finding.severity}");
            builder.AppendLine();
            builder.AppendLine($"- Path: `{finding.path}`");
            builder.AppendLine($"- Position: `({N(finding.posX)}, {N(finding.posY)}, {N(finding.posZ)})`");
            builder.AppendLine(
                $"- Marker footprint: `{N(finding.markerSizeX)} x {N(finding.markerSizeZ)} m`" +
                (finding.hasBounds ? string.Empty : " **(fallback — no Renderer/Collider)**"));
            if (!string.IsNullOrWhiteSpace(finding.layerHint))
                builder.AppendLine($"- Layer hint: `{finding.layerHint}`");
            builder.AppendLine();
            AppendField(builder, "Issue", finding.issue);
            AppendField(builder, "Expected", finding.expected);
            AppendField(builder, "Notes", finding.notes);

            foreach (var tile in finding.tiles)
                AppendTile(builder, tile);
        }

        private static void AppendField(StringBuilder builder, string label, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            builder.AppendLine($"**{label}:** {value}");
            builder.AppendLine();
        }

        private static void AppendTile(StringBuilder builder, MarkerTileSample tile)
        {
            builder.AppendLine(
                $"### Tile `{tile.terrainName}` — alphamap `({tile.alphaMinX},{tile.alphaMinZ})`–`({tile.alphaMaxX},{tile.alphaMaxZ})` " +
                $"({tile.cellsX} x {tile.cellsZ} cells)");
            builder.AppendLine();
            builder.AppendLine(
                $"World `X {N(tile.worldMinX)}..{N(tile.worldMaxX)}`, `Z {N(tile.worldMinZ)}..{N(tile.worldMaxZ)}` — " +
                $"height `{N(tile.heightMin)}..{N(tile.heightMax)} m` (mean {N(tile.heightMean)}), " +
                $"max slope `{N(tile.maxSlopeDegrees)}°`.");
            builder.AppendLine();

            if (tile.layers.Count == 0)
                return;

            builder.AppendLine("| Layer | Name | Mean weight | Max weight | Coverage |");
            builder.AppendLine("|---|---|---|---|---|");
            var shown = 0;
            foreach (var layer in tile.layers)
            {
                if (shown >= TopLayerRows)
                    break;
                if (layer.meanWeight <= 0f && layer.maxWeight <= 0f)
                    continue;
                builder.AppendLine(
                    $"| {layer.index} | {layer.name} | {layer.meanWeight:F3} | {layer.maxWeight:F3} | {layer.coverage * 100f:F1}% |");
                shown++;
            }
            if (shown == 0)
                builder.AppendLine("| — | *nothing painted above threshold* | 0 | 0 | 0% |");
            builder.AppendLine();
        }

        private static void AppendWarnings(StringBuilder builder, MarkerAuditReport report)
        {
            if (report.warnings.Count == 0)
                return;
            builder.AppendLine("## Warnings");
            builder.AppendLine();
            foreach (var warning in report.warnings)
                builder.AppendLine($"- {warning}");
            builder.AppendLine();
        }

        private static string HeightText(MarkerTileSample tile)
            => tile == null ? "—" : $"{N(tile.heightMin)}..{N(tile.heightMax)}";

        private static string SlopeText(MarkerTileSample tile)
            => tile == null ? "—" : $"{N(tile.maxSlopeDegrees)}°";

        private static string OneLine(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "—";
            var flattened = value.Replace("\r", " ").Replace("\n", " ").Trim();
            return flattened.Length <= 70 ? flattened : flattened.Substring(0, 67) + "…";
        }

        private static string N(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
