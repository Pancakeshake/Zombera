#if UNITY_EDITOR
// WorldProbeCatalog.SeamDetail.cs
// seam-detail: what a single render CANNOT separate, measured across one named tile edge.
//
// WHY THIS EXISTS. The 'seam' probe already answered two whole-grid questions, and answered them
// oppositely: heights are STITCHED (worst residual 0.00 m over a 1000 m edge) while NORMALS ARE NOT
// (4.5-5.6 degrees of kink at the join against a 1.9-2.3 degree inland control). That is a SHADING
// discontinuity, so it cannot produce a hard COLOUR edge, and the live question is therefore whether the
// PAINT has a seam of its own.
//
// The answer is a curve, not a number: median alpha step against distance from the edge, in texels. A
// seam is edge-local, so only the first sample can be high. A comparison that is equally high at every
// distance is not a seam - it is the two tiles holding different paint - and the two cases call for
// completely different fixes. See WorldProbeCatalog.SeamDetail.Measure.cs for the measurement.
//
// The render is the other half. It uses surface-render's fixed rig, re-centred on the boundary, because a
// number that says "no seam" and a picture that shows a hard line are both true at once when the paint
// genuinely differs, and only the picture shows which one the player is looking at.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string SeamDetailProbe = "seam-detail";

        /// <summary>Positions sampled ALONG the shared edge.</summary>
        private const int SeamDetailStations = 64;

        /// <summary>
        ///     The biome-field cell window the banded snapshot census prints. The seam at X=1000 lands exactly on
        ///     a 16 m cell edge, so the decision there reads the two or three cells either side of it and the rest
        ///     of the 640,000-cell grid cannot change the answer.
        /// </summary>
        private const int SnapshotBandCellXFrom = 70;
        private const int SnapshotBandCellXTo = 80;
        private const int SnapshotBandCellZFrom = 390;
        private const int SnapshotBandCellZTo = 450;

        /// <summary>Z stride for the banded census: every row would be 570 cells of one repeated value.</summary>
        private const int SnapshotBandRowStride = 5;

        /// <summary>
        ///     The tile pair the reported camera frame actually straddles, measured left-to-right. The scene
        ///     camera at world (956.6, 6993.1) stands on Terrain_0_6, and the frame crosses its eastern
        ///     boundary into Terrain_1_6.
        /// </summary>
        private static readonly string[] SeamDetailPreferredPair = { "Terrain_0_6", "Terrain_1_6" };

        private static EditorJobResult RunSeamDetail(int sampleBudget)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains == null || terrains.Length == 0)
                return EditorJobResult.Failure("no active terrain; build the world first");

            if (!TryIndexTerrainGrid(terrains, out var grid, out var tileSize, out var reason))
                return EditorJobResult.Failure(reason);

            if (!TryPickSeamPair(grid, out var from, out var to))
                return EditorJobResult.Failure("no adjacent tile pair in the loaded grid");

            var left = grid[from];
            var right = grid[to];
            var bounds = SeamDetailEdgeOf(left, right);

            var budget = Mathf.Max(SeamDetailStations * 4, sampleBudget);
            var declared = budget;
            var used = 0;

            if (!TryMeasureProfile(grid, from, to, bounds.Vertical, ref budget, ref used, out var profile))
                return EditorJobResult.Failure(
                    "the alpha profile could not be measured (budget used " + used + "/" + declared + ")");

            var censusLeft = MeasureFrameCensus(left, out _);
            var censusRight = MeasureFrameCensus(right, out _);

            if (!TryRenderAt(left, bounds.CentreX, bounds.CentreZ, RemapRenderSpan, RemapRenderWidth,
                    RemapRenderHeight, "seam", out var frame, out var renderError))
                return EditorJobResult.Failure("render at the seam failed: " + renderError);

            // The four-tile corner needs all four tiles loaded, so it is optional: a partial grid is a
            // normal state during a build and must not fail the probe.
            var hasCorner = grid.ContainsKey(from + new Vector2Int(0, 1)) &&
                            grid.ContainsKey(from + new Vector2Int(1, 1));
            RenderedFrame corner = default;
            var cornerOk = false;
            if (hasCorner)
            {
                cornerOk = TryRenderAt(left, bounds.X0, bounds.Z0, RemapRenderSpan, RemapRenderWidth,
                    RemapRenderHeight, "seam-corner", out corner, out _);
            }

            try
            {
                var builder = new StringBuilder();
                builder.AppendLine("=== seam-detail: what jumps at ONE named tile edge? ===");
                builder.AppendLine("pair=" + left.name + " -> " + right.name +
                                   " boundary=" + bounds.Describe() +
                                   " tile=" + tileSize.ToString("F0", CultureInfo.InvariantCulture) + "m" +
                                   " budgetUsed=" + used + "/" + declared);
                builder.AppendLine();
                AppendProfile(builder, profile);
                builder.AppendLine();
                AppendProfileVerdict(builder, profile);
                builder.AppendLine();
                AppendSeamFieldDetail(builder, grid, from, to, bounds.Vertical);
                builder.AppendLine();
                // The per-row decision ledger for the SAME two tiles, restricted to the rows the boundary walk
                // flagged. The tile ids are the painter's own (x * 4096 + z) encoding.
                builder.AppendLine("=== per-row beach decisions, " + from.x + "," + from.y + " vs " +
                                   to.x + "," + to.y + " ===");
                builder.AppendLine(World.CityPipeline.WorldBuilder.WorldSurfacePainter.DescribeDecisionRows(
                    from.x * 4096 + from.y, to.x * 4096 + to.y, 60, 500));
                builder.AppendLine();
                builder.AppendLine("=== classification cell sampled per side, at the boundary ===");
                builder.AppendLine(World.CityPipeline.WorldBuilder.WorldSurfacePainter.DescribeFieldPhase(
                    from.x * 4096 + from.y, to.x * 4096 + to.y, 60, 500));
                builder.AppendLine(World.CityPipeline.WorldBuilder.WorldSurfacePainter
                    .DescribeBiomeRegimeCounts());
                builder.AppendLine();
                builder.AppendLine("=== snapshot coast fields, BANDED to the seam (the full 640,000-cell census is not printed: ===");
                builder.AppendLine("=== it is cell-keyed world-space data and reduces to the same answer every run, and it was ===");
                builder.AppendLine("=== 68 MB of this report. Ask for it explicitly if the whole field is what you need.) ===");
                builder.AppendLine(World.CityPipeline.WorldBuilder.WorldSurfacePainter.DescribeSnapshotBand(
                    SnapshotBandCellXFrom, SnapshotBandCellXTo, SnapshotBandCellZFrom, SnapshotBandCellZTo,
                    SnapshotBandRowStride));
                builder.AppendLine();
                builder.AppendLine("=== coarse paint buffer at the join, BEFORE soften/upscale ===");
                // Rows are the COARSE row index. The captures key on it directly and store the literal alpha row
                // they came from; passing a probe-row range here compared a different span from the post-soften
                // section below, which is the same class of mistake this lane has already paid for twice.
                builder.AppendLine(World.CityPipeline.WorldBuilder.WorldSurfacePainter.DescribeCoarseBoundary(
                    from.x * 4096 + from.y, to.x * 4096 + to.y, 30, 250));
                builder.AppendLine(World.CityPipeline.WorldBuilder.WorldSurfacePainter.SummarizeCoarseBoundary(
                    from.x * 4096 + from.y, to.x * 4096 + to.y, 30, 250));
                builder.AppendLine();
                builder.AppendLine("=== did the SOFTEN amplify that difference? ===");
                builder.AppendLine("(same coarse rows 30..250 as above, so the two numbers ARE comparable)");
                builder.AppendLine(World.CityPipeline.WorldBuilder.WorldSurfacePainter.SummarizeCoarseSoftenEffect(
                    from.x * 4096 + from.y, to.x * 4096 + to.y, 30, 250));
                builder.AppendLine();
                AppendBoundaryLedgerSection(builder, left.name, right.name, from, to);
                builder.AppendLine();
                // Recorded during the BAKE at the exact moment the coastal blend was called, so it must be read
                // in the same session as the build that produced the alphamap. It is deliberately dumped whole
                // rather than filtered: reading a filtered subset of a previous run's capture is what produced
                // the wrong hypothesis about this seam.
                builder.AppendLine("=== coastal-blend calls inside the east seam band (from the last bake) ===");
                builder.AppendLine(World.CityPipeline.WorldBuilder.WorldSurfacePainter.DescribeSeamCapture());
                builder.AppendLine();
                builder.AppendLine("=== painted surface either side, at each tile's own CENTRE ===");
                builder.AppendLine("NOTE this is the fixed " + RemapRenderSpan.ToString("F0",
                    CultureInfo.InvariantCulture) +
                    "m centre window, NOT the whole tile: " +
                    "MeasureFrameCensus always reads the middle. A tile whose centre is one uniform biome " +
                    "reports meanPartialLayers=0.000 however varied its edges are, which is exactly what " +
                    "Terrain_0_6 does here while its shoreline corner holds eleven layers.");
                AppendTileCensus(builder, left, censusLeft);
                AppendTileCensus(builder, right, censusRight);
                builder.AppendLine();
                AppendRenderSection(builder, frame, "edge-centred");
                if (cornerOk)
                    AppendRenderSection(builder, corner, "four-tile corner");
                else
                    builder.AppendLine("four-tile corner render: skipped (neighbouring tiles not both loaded)");
                return EditorJobResult.Success(builder.ToString());
            }
            finally
            {
                frame.Dispose();
                if (cornerOk) corner.Dispose();
            }
        }

        /// <summary>
        ///     The boundary-texel ledger: what the paint DECISION read and produced at the two texels that
        ///     straddle this edge. Read the `PAIR` line first - it states whether those two texels are actually
        ///     adjacent, so a table that could only ever show a difference cannot be mistaken for a finding.
        /// </summary>
        /// <remarks>
        ///     ROW INDICES ARE IN TWO DIFFERENT GRIDS and the report says so rather than leaving it to be
        ///     inferred. The walk above reads the ALPHAMAP (512 rows per tile here) one adjacent texel at a time;
        ///     the ledger is keyed on COARSE paint rows (256), because that is the grid the paint loop iterates and
        ///     therefore the grid the decisions are made on. The conversion is the upscale factor and it is
        ///     printed, so neither number has to be taken on trust.
        /// </remarks>
        private static void AppendBoundaryLedgerSection(
            StringBuilder builder, string nameA, string nameB, Vector2Int from, Vector2Int to)
        {
            var tileA = from.x * 4096 + from.y;
            var tileB = to.x * 4096 + to.y;

            const int alphaRows = 512;
            const int coarseRows = 256;
            var alphaToCoarse = coarseRows / (float)alphaRows;

            // The detail window: the defect runs the walk found, padded, plus a window around the worst row as a
            // control. A control that reads IDENTICAL is as important as the defect rows - it is what shows the
            // capture can report agreement at all.
            const int controlFrom = 50;
            const int controlTo = 66;
            var detailFrom = int.MaxValue;
            var detailTo = int.MinValue;
            builder.AppendLine("=== what the paint DECISION read and produced at the two boundary texels ===");
            builder.AppendLine("row index note: the walk above is in ALPHAMAP rows (" + alphaRows +
                               "), the ledger in COARSE paint rows (" + coarseRows +
                               "); alphaToCoarse=" + alphaToCoarse.ToString("F3", CultureInfo.InvariantCulture));
            if (BoundaryLedgerRunsReady && BoundaryLedgerDetailRuns.Count > 0)
            {
                builder.Append("defect runs converted: ");
                for (var i = 0; i < BoundaryLedgerDetailRuns.Count; i++)
                {
                    var run = BoundaryLedgerDetailRuns[i];
                    var lo = Mathf.Max(0, Mathf.FloorToInt(run.x * alphaToCoarse) - BoundaryLedgerDetailPad);
                    var hi = Mathf.Min(coarseRows - 1, Mathf.CeilToInt(run.y * alphaToCoarse) + BoundaryLedgerDetailPad);
                    detailFrom = Mathf.Min(detailFrom, lo);
                    detailTo = Mathf.Max(detailTo, hi);
                    builder.Append(" alphamap ").Append(run.x).Append("..").Append(run.y)
                        .Append(" -> coarse ").Append(lo).Append("..").Append(hi);
                }

                builder.AppendLine();
            }
            else
            {
                builder.AppendLine("defect runs: the boundary walk found none over the bar, so no run rows exist");
                builder.AppendLine("to read the ledger over. This is NOT an empty capture - see the PAIR line below.");
            }

            detailFrom = Mathf.Min(detailFrom == int.MaxValue ? controlFrom : detailFrom, controlFrom);
            detailTo = Mathf.Max(detailTo == int.MinValue ? controlTo : detailTo, controlTo);
            builder.AppendLine("detail rows printed: coarse " + detailFrom + ".." + detailTo +
                               " (defect runs padded, plus the coarse window around the worst alphamap row)");
            builder.AppendLine(World.CityPipeline.WorldBuilder.WorldSurfacePainter.DescribeBoundaryLedger(
                tileA, tileB, 0, coarseRows - 1, detailFrom, detailTo));
            builder.AppendLine("(tileA=" + nameA + " id=" + tileA + ", tileB=" + nameB + " id=" + tileB +
                               " - the ledger resolves each side's boundary column from the paint grid width)");
        }

        private static void AppendRenderSection(StringBuilder builder, in RenderedFrame frame, string label)        {
            builder.AppendLine("=== render (" + label + "), fixed rig ===");
            builder.AppendLine("rig=" + RemapRenderWidth + "x" + RemapRenderHeight +
                               " span=" + RemapRenderSpan.ToString("F0", CultureInfo.InvariantCulture) +
                               "m metresPerPixel=" + (RemapRenderSpan / RemapRenderWidth)
                                   .ToString("F3", CultureInfo.InvariantCulture) +
                               " coverage=" + frame.WorldCoverage());
            builder.AppendLine("png=" + frame.PngPath);
            builder.AppendLine("NOTE orthographic at " + CameraHeightAboveTerrain.ToString("F0",
                               CultureInfo.InvariantCulture) + "m, so the frame's world extent follows the");
            builder.AppendLine("terrain height under its centre - compare within a run, not across runs.");
        }

        /// <summary>
        ///     The tile pair to measure. Prefers <c>SeamDetailPreferredPair</c> - the pair the reported camera
        ///     frame actually straddles - and otherwise falls back to the lowest-indexed tile with a right
        ///     neighbour.
        ///     <para>
        ///     The preference exists because the fallback silently measured a DIFFERENT pair from the one in
        ///     the bug report: it judged Terrain_0_0/Terrain_1_0 while the reported camera sits on
        ///     Terrain_0_6/Terrain_1_6, and it reported a clean boundary. A probe that answers about one place
        ///     while the question is about another is worse than no probe, because the answer looks valid.
        ///     </para>
        /// </summary>
        private static bool TryPickSeamPair(
            Dictionary<Vector2Int, Terrain> grid, out Vector2Int from, out Vector2Int to)
        {
            if (TryFindPairByName(grid, SeamDetailPreferredPair[0], SeamDetailPreferredPair[1],
                    out from, out to))
                return true;

            return TryPickLowestPair(grid, out from, out to);
        }

        /// <summary>Finds two named tiles that are grid neighbours, in either order.</summary>
        private static bool TryFindPairByName(
            Dictionary<Vector2Int, Terrain> grid, string leftName, string rightName,
            out Vector2Int from, out Vector2Int to)
        {
            from = Vector2Int.zero;
            to = Vector2Int.zero;

            var leftKey = (Vector2Int?)null;
            var rightKey = (Vector2Int?)null;
            foreach (var entry in grid)
            {
                if (entry.Value == null)
                    continue;
                if (entry.Value.name == leftName) leftKey = entry.Key;
                else if (entry.Value.name == rightName) rightKey = entry.Key;
            }

            if (leftKey == null || rightKey == null)
                return false;

            var delta = rightKey.Value - leftKey.Value;
            if (Mathf.Abs(delta.x) + Mathf.Abs(delta.y) != 1)
                return false;

            from = leftKey.Value;
            to = rightKey.Value;
            return true;
        }

        private static bool TryPickLowestPair(
            Dictionary<Vector2Int, Terrain> grid, out Vector2Int from, out Vector2Int to)
        {
            var keys = new List<Vector2Int>(grid.Keys);
            keys.Sort(static (a, b) =>
            {
                var byZ = a.y.CompareTo(b.y);
                return byZ != 0 ? byZ : a.x.CompareTo(b.x);
            });

            for (var i = 0; i < keys.Count; i++)
            {
                if (grid.ContainsKey(keys[i] + new Vector2Int(1, 0)))
                {
                    from = keys[i];
                    to = from + new Vector2Int(1, 0);
                    return true;
                }
            }

            for (var i = 0; i < keys.Count; i++)
            {
                if (grid.ContainsKey(keys[i] + new Vector2Int(0, 1)))
                {
                    from = keys[i];
                    to = from + new Vector2Int(0, 1);
                    return true;
                }
            }

            from = Vector2Int.zero;
            to = Vector2Int.zero;
            return false;
        }

        /// <summary>Where two tiles touch, in world space, and which way the seam runs.</summary>
        private struct SeamDetailEdge
        {
            public float X0;
            public float Z0;
            public float X1;
            public float Z1;
            public float CentreX;
            public float CentreZ;

            /// <summary>True when the boundary is a line of constant X (the tiles sit side by side).</summary>
            public bool Vertical;

            public string Describe()
            {
                return (Vertical ? "x=" : "z=") + (Vertical ? X0 : Z0).ToString("F0", CultureInfo.InvariantCulture) +
                       (Vertical
                           ? " from z=" + Z0.ToString("F0", CultureInfo.InvariantCulture) +
                             " to " + Z1.ToString("F0", CultureInfo.InvariantCulture)
                           : " from x=" + X0.ToString("F0", CultureInfo.InvariantCulture) +
                             " to " + X1.ToString("F0", CultureInfo.InvariantCulture));
            }
        }

        private static SeamDetailEdge SeamDetailEdgeOf(Terrain left, Terrain right)
        {
            var a = left.transform.position;
            var b = right.transform.position;
            var size = left.terrainData.size;
            var edge = new SeamDetailEdge();

            if (Mathf.Abs(a.z - b.z) < 0.01f)
            {
                edge.Vertical = true;
                edge.X0 = Mathf.Max(a.x, b.x);
                edge.Z0 = a.z;
                edge.X1 = edge.X0;
                edge.Z1 = a.z + size.z;
            }
            else
            {
                edge.Vertical = false;
                edge.X0 = a.x;
                edge.Z0 = Mathf.Max(a.z, b.z);
                edge.X1 = a.x + size.x;
                edge.Z1 = edge.Z0;
            }

            edge.CentreX = (edge.X0 + edge.X1) * 0.5f;
            edge.CentreZ = (edge.Z0 + edge.Z1) * 0.5f;
            return edge;
        }

        private static void AppendTileCensus(StringBuilder builder, Terrain terrain, in FrameCensus census)
        {
            builder.AppendLine(terrain.name + ": texels=" + census.Texels +
                               " meanPartialLayers=" + census.MeanPartial.ToString("F3", CultureInfo.InvariantCulture) +
                               " meanSameFamilyPartial=" +
                               census.MeanSameFamily.ToString("F3", CultureInfo.InvariantCulture) +
                               " texelsWith2PlusSameFamily=" +
                               census.ShareTwoPlus.ToString("F1", CultureInfo.InvariantCulture) + "%");
            builder.AppendLine("  presence: " + census.PresenceText);
        }
    }
}
#endif
