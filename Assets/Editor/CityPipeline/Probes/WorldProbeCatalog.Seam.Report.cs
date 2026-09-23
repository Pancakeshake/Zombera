#if UNITY_EDITOR
// WorldProbeCatalog.Seam.Report.cs
// Report half of the seam probe.
//
// The numbers are produced in WorldProbeCatalog.Seam.Measure.cs and this file only formats them, with one
// exception that matters: Seal() is called HERE, before anything is read. A ratio cannot exist until the
// world's own per-texel scale is known, and it is not known until every row has been counted - so a report
// that forgot the call would silently read zero and look like a clean world. Binding it to the reader
// instead of the producer makes that mistake unavailable.
//
// The verdict is deliberately conservative. A painted boundary with the SAME step on every tile edge is
// what a correct world-space ramp looks like when it happens to land on a boundary, so the bar sits at 3x
// the surrounding per-texel change, and the CONTROL rows - a tile's interior edge, where both sides always
// had full blur context - are printed beside the seam rows so the two can be compared directly rather than
// against an absolute number.

using System.Globalization;
using System.Text;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        /// <summary>
        ///     Median ratio above which the seam is called real. Three is deliberately past the noise: a
        ///     smooth world-space ramp landing on a tile edge gives a seam step comparable to the per-texel
        ///     change it is made of, because the ramp IS that change.
        /// </summary>
        private const float SeamVerdictRatio = 3f;

        private static string DescribeSeam(
            float tileSize,
            int width,
            int height,
            int layers,
            int tileCount,
            int adjacentPairs,
            int pairsMeasured,
            SeamTally column,
            SeamTally row,
            SeamTally edgeColumn,
            SeamTally edgeRow,
            int cachedTiles,
            int budgetLeft,
            int budgetStart)
        {
            // Before ANY read: a ratio needs the world's own per-texel scale, which is only final here.
            column.Seal();
            row.Seal();
            edgeColumn.Seal();
            edgeRow.Seal();

            var builder = new StringBuilder();
            builder.AppendLine("=== seam probe: is the hard cut on the TERRAIN TILE BOUNDARY? ===");
            builder.AppendLine("tiles=" + tileCount + " adjacentPairs=" + adjacentPairs +
                               " pairsMeasured=" + pairsMeasured +
                               " rowsPerPair=" + SeamRowSamples +
                               " cachedMaps=" + cachedTiles +
                               " rowBudgetUsed=" + (budgetStart - budgetLeft) + "/" + budgetStart +
                               (budgetLeft < 2 ? " TRUNCATED" : string.Empty));
            builder.AppendLine("tile=" + tileSize.ToString("F0", CultureInfo.InvariantCulture) +
                               "m alphamap=" + width + "x" + height +
                               " layers=" + layers +
                               " metresPerTexel=" + (tileSize / (float)System.Math.Max(1, width))
                                   .ToString("F3", CultureInfo.InvariantCulture));
            builder.AppendLine();

            AppendSeamAxis(builder, "VERTICAL seams (x edge, left->right)", column, edgeColumn);
            builder.AppendLine();
            AppendSeamAxis(builder, "HORIZONTAL seams (z edge, bottom->top)", row, edgeRow);
            builder.AppendLine();
            AppendMode(builder);
            builder.AppendLine();
            AppendSeamVerdict(builder, column, row);
            return builder.ToString();
        }

        private static void AppendSeamAxis(StringBuilder builder, string title, SeamTally seam, SeamTally edge)
        {
            builder.AppendLine("--- " + title + " ---");
            if (seam.Count == 0)
            {
                builder.AppendLine("rows=0 (budget or grid size); nothing measured on this axis");
                return;
            }

            builder.AppendLine("rows=" + seam.Count +
                               " medianJump=" + F4(seam.MedianJump()) +
                               " localScale=" + F4(seam.LocalScale()) +
                               " medianRatio=" + F2(seam.MedianRatio()) +
                               " rowsOver" + SeamOutlierRatio.ToString("F0", CultureInfo.InvariantCulture) +
                               "x=" + (100f * seam.TailShare()).ToString("F0", CultureInfo.InvariantCulture) + "%");
            builder.AppendLine("seam jump histogram: " + seam.Histogram());
            builder.AppendLine("height step across the seam: mean=" + F2(seam.MeanHeightStep) +
                               "m max=" + F2(seam.MaxHeightStep) +
                               "m (sampled ~2 heightmap cells inland of the edge, so this carries a small " +
                               "one-cell slope offset and is NOT the stitch test)");

            if (seam.HasStitch)
            {
                builder.AppendLine("STITCH RESIDUAL on the shared edge itself, whole strip, both sides:");
                builder.AppendLine("  mean=" + F2(seam.StitchMeanMeters) +
                                   "m worst=" + F2(seam.StitchWorstMeters) +
                                   "m over a " + F1(seam.StitchEdgeMeters) + "m edge" +
                                   " stationsOver1m=" + (100f * seam.StitchMismatchShare)
                                       .ToString("F0", CultureInfo.InvariantCulture) + "%");
                builder.AppendLine("  READ: this is the same-station difference, so a stitch that LANDED reads ~0 " +
                                   "no matter how steep the ground is. A large value means the two tiles' " +
                                   "independent solves are still facing each other and " +
                                   "WorldTerrainNeighborUtility.StitchSharedEdges did not take effect here.");
            }

            if (seam.HasNormalKink)
            {
                var kink = seam.NormalKinkDegrees;
                var control = seam.NormalKinkControlDegrees;
                builder.AppendLine("NORMAL KINK across the join, degrees between the two stored normals:");
                builder.AppendLine("  at the seam=" + F2(kink) +
                                   "  worst=" + F2(seam.NormalKinkWorstDegrees) +
                                   "  INLAND CONTROL=" + F2(control) +
                                   (control > 0.01f ? "  ratio=" + F1(kink / control) + "x" : string.Empty));
                builder.AppendLine("  READ: heights are stitched, NORMALS ARE NOT - Unity rebuilds a tile's " +
                                   "normals from its own heightmap with a clamped edge, so the outermost " +
                                   "central difference becomes one-sided on both sides of the join. A seam " +
                                   "figure well above its inland control is that defect. Small angles still " +
                                   "show, because the break is abrupt and one cell wide.");
            }

            if (edge.Count == 0)
                return;

            builder.AppendLine("CONTROL - the same tile's INTERIOR edge, full blur context both sides:");
            builder.AppendLine("  rows=" + edge.Count +
                               " medianJump=" + F4(edge.MedianJump()) +
                               " localScale=" + F4(edge.LocalScale()) +
                               " medianRatio=" + F2(edge.MedianRatio()) +
                               " rowsOver" + SeamOutlierRatio.ToString("F0", CultureInfo.InvariantCulture) +
                               "x=" + (100f * edge.TailShare()).ToString("F0", CultureInfo.InvariantCulture) + "%");
        }

        private static void AppendSeamVerdict(StringBuilder builder, SeamTally column, SeamTally row)
        {
            var vertical = column.MedianRatio();
            var horizontal = row.MedianRatio();
            var worst = vertical > horizontal ? vertical : horizontal;
            builder.AppendLine("=== verdict ===");
            builder.AppendLine("medianRatio vertical=" + F2(vertical) +
                               " horizontal=" + F2(horizontal) +
                               " (threshold " + SeamVerdictRatio.ToString("F1", CultureInfo.InvariantCulture) + ")");

            if (column.Count == 0 && row.Count == 0)
            {
                builder.AppendLine("INCONCLUSIVE: no seam was measured. Raise the budget and re-run.");
            }
            else if (worst >= SeamVerdictRatio)
            {
                builder.AppendLine(
                    "SEAM PRESENT: the step at the tile boundary is " + F1(worst) +
                    "x the surrounding per-texel change. Compare against the CONTROL rows above - if the " +
                    "interior edge is far lower, the cause is the clamped blur window in " +
                    "AlphamapSoftBlendUtility, and the fix is a haloed paint buffer, not a bigger radius.");
            }
            else
            {
                builder.AppendLine(
                    "NO SEAM DETECTED at this threshold: the boundary step is comparable to the per-texel " +
                    "change the ramp is made of, which is what a correct world-space ramp landing on a tile " +
                    "edge looks like. The hard cut is then somewhere ELSE - see the other probes' READ lines " +
                    "(paint-blend for same-family competition, surface-sweep for what the shader produces).");
            }

            builder.AppendLine("READ: localScale is the median NON-EMPTY per-texel step bucket, i.e. the world's");
            builder.AppendLine("own paint texture, and it is the denominator on purpose - using the jump");
            builder.AppendLine("population as its own scale would let a seam inflate its way to looking fine.");
        }

        private static string F4(float value) => value.ToString("F4", CultureInfo.InvariantCulture);

        private static string F2(float value) => value.ToString("F2", CultureInfo.InvariantCulture);

        private static string F1(float value) => value.ToString("F1", CultureInfo.InvariantCulture);
    }
}
#endif
