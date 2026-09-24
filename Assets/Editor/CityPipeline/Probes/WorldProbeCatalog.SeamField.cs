#if UNITY_EDITOR
// WorldProbeCatalog.SeamField.cs
// seam-detail, part 3: the boundary texels THEMSELVES, with the source field read in the SAME run.
//
// WHY THIS EXISTS. seam-detail reports a PROFILE (median step versus distance from the edge) and that
// median came back ~0.0000 at the boundary while a hand-read transect found a 0.67 step in one texel. A
// median cannot express "most texels are identical and a few hand over two thirds of a layer", so the
// profile said "no seam" and the transect said "seam" and both were true. The profile is deliberately kept
// because its SHAPE answers a different question (does the defect decay with distance, or are the two tiles
// painted differently everywhere), but it must not be the only read.
//
// The second reason is a process failure worth not repeating. A previous conclusion in this lane compared an
// attribution capture against a decision capture that had been written by a DIFFERENT run, ~24 s apart, and
// produced a "contradiction" that was purely an artifact. So everything this file needs - the alphamap on
// both sides AND the classification field underneath it - is read inside one job invocation and stamped with
// one timestamp in the report header.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        /// <summary>Rows along the edge at which the boundary texels are dumped in full.</summary>
        private const int SeamFieldRows = 8;

        /// <summary>How many layers with the largest weight are named per side. The full stack is 32 wide.</summary>
        private const int SeamFieldTopLayers = 6;

        /// <summary>How many of the worst rows get a full per-layer stack dump.</summary>
        private const int SeamStackRows = 4;

        /// <summary>
        ///     The contiguous runs of rows the boundary walk found over the step bar, in ALPHAMAP rows. Kept
        ///     because the boundary ledger has to be read over exactly those rows, and because the two indices
        ///     are in different grids: the walk reads the alphamap, the ledger is keyed on COARSE paint rows.
        /// </summary>
        private static readonly List<Vector2Int> BoundaryLedgerDetailRuns = new();

        /// <summary>True once the boundary walk has run in this probe turn, so a stale run list cannot be reused.</summary>
        private static bool BoundaryLedgerRunsReady;

        /// <summary>How many rows either side of a defect run get the ledger's full per-texel detail.</summary>
        private const int BoundaryLedgerDetailPad = 3;

        /// <summary>
        ///     Dumps, for a handful of rows, the last texel of the left tile and the first texel of the right
        ///     tile, each layer's weight, and the biome weights the classification field actually holds at that
        ///     world position. If the FIELD already flips across the boundary, the seam is a classification
        ///     result and no amount of blend softening in the painter can remove it.
        /// </summary>
        private static void AppendSeamFieldDetail(
            StringBuilder builder,
            Dictionary<Vector2Int, Terrain> grid,
            Vector2Int from,
            Vector2Int to,
            bool vertical)
        {
            var left = grid[from];
            var right = grid[to];
            var bounds = SeamDetailEdgeOf(left, right);

            var cache = new AlphaMapCache(grid.Count + 4);
            if (!TryReadAlpha(cache, left, out var leftMap, out var lw, out var lh, out var ll) ||
                !TryReadAlpha(cache, right, out var rightMap, out var rw, out var rh, out var rl))
            {
                builder.AppendLine("boundary texel dump: alphamap could not be read.");
                return;
            }

            builder.AppendLine("=== boundary texels in full (last of " + left.name + " vs first of " +
                               right.name + ") ===");
            builder.AppendLine("NOTE layer weights are the SPLATMAP. The seam is one texel wide or it is not: " +
                               "there is no distance axis here, by design - see the profile above for the " +
                               "distance curve, which is a median and cannot show a minority of large steps.");

            var service = UnityEngine.Object.FindFirstObjectByType<WorldBuilderService>(
                UnityEngine.FindObjectsInactive.Include);
            var biomeSvc = service != null && service.Artifacts != null ? service.Artifacts.Biomes : null;
            var landformSvc = service != null && service.Artifacts != null ? service.Artifacts.Landforms : null;
            builder.AppendLine("service=" + (service != null) +
                               " artifacts=" + (service != null && service.Artifacts != null) +
                               " biomes=" + (biomeSvc != null) + " landforms=" + (landformSvc != null));
            if (biomeSvc != null && landformSvc != null)
            {
                var cw = landformSvc.CellSize;
                var ow = landformSvc.OriginXZ;
                builder.AppendLine("field: " + biomeSvc.Width + "x" + biomeSvc.Height +
                                   " biomes=" + biomeSvc.BiomeCount +
                                   " cellSize=" + cw.ToString("F6", CultureInfo.InvariantCulture) +
                                   " origin=(" + ow.x.ToString("F3", CultureInfo.InvariantCulture) + "," +
                                   ow.y.ToString("F3", CultureInfo.InvariantCulture) + ")");
                // The question this answers: does the SHARED seam land on a field cell boundary? If the tile
                // size is an exact multiple of the cell size, it does - and then the two tiles sample two
                // different discrete cells at a seam, which no amount of paint-side blending can reconcile.
                var tileSizeHint = left.terrainData.size.x;
                var cellsPerTile = tileSizeHint / Mathf.Max(0.0001f, cw);
                var seamWorldX = left.transform.position.x + tileSizeHint;
                var boundaryIndex = (seamWorldX - ow.x) / Mathf.Max(0.0001f, cw);
                builder.AppendLine("cellsPerTile=" + cellsPerTile.ToString("F6", CultureInfo.InvariantCulture) +
                                   " seamWorldX=" + seamWorldX.ToString("F3", CultureInfo.InvariantCulture) +
                                   " fieldBoundaryIndex=" +
                                   boundaryIndex.ToString("F6", CultureInfo.InvariantCulture) +
                                   " distanceToNearestCellEdge=" +
                                   Mathf.Abs(boundaryIndex - Mathf.Round(boundaryIndex))
                                       .ToString("F6", CultureInfo.InvariantCulture));
            }

            var biomes = biomeSvc;
            var landforms = landformSvc;
            if (biomes != null && landforms != null && biomes.Width != landforms.Width)
            {
                builder.AppendLine("biome field: size mismatch vs landforms - field columns omitted.");
                biomes = null;
            }

            for (var r = 0; r < SeamFieldRows; r++)
            {
                var t = (r + 0.5f) / SeamFieldRows;
                AppendOneSeamRow(builder, left, right, leftMap, lw, lh, ll, rightMap, rw, rh, rl,
                    bounds, vertical, t, biomes, landforms);
            }

            // The seam is SEGMENTED: eight evenly spaced rows do not find it (they read L25=0.482 vs 0.494 and
            // L0=1.000 vs 1.000 at the boundary), yet a hand transect at one z found a 0.67 step. So the
            // question is not "is there a seam" but "WHICH rows". This walks every row of the boundary and
            // names the worst ones instead of sampling and hoping.
            AppendWorstBoundaryRows(builder, left, right, leftMap, lw, lh, ll, rightMap, rw, rh, rl,
                bounds, vertical);
        }

        private static void AppendOneSeamRow(
            StringBuilder builder,
            Terrain left, Terrain right,
            float[,,] leftMap, int lw, int lh, int ll,
            float[,,] rightMap, int rw, int rh, int rl,
            in SeamDetailEdge bounds, bool vertical, float t,
            BiomeField biomes, LandformField landforms)
        {
            var alongX = bounds.X0 + (bounds.X1 - bounds.X0) * t;
            var alongZ = bounds.Z0 + (bounds.Z1 - bounds.Z0) * t;

            var leftAlong = TexelIndexAlong(
                vertical ? alongZ : alongX,
                vertical ? left.transform.position.z : left.transform.position.x,
                vertical ? left.terrainData.size.z : left.terrainData.size.x,
                vertical ? lh : lw);
            var rightAlong = TexelIndexAlong(
                vertical ? alongZ : alongX,
                vertical ? right.transform.position.z : right.transform.position.x,
                vertical ? right.terrainData.size.z : right.terrainData.size.x,
                vertical ? rh : rw);
            if (leftAlong < 0 || rightAlong < 0)
                return;

            var wa = Slice(leftMap, lw, lh, ll, vertical, leftAlong, lw - 1);
            var wb = Slice(rightMap, rw, rh, rl, vertical, rightAlong, 0);

            builder.Append("row t=").Append(t.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" world=(").Append(alongX.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
                .Append(alongZ.ToString("F1", CultureInfo.InvariantCulture)).Append(')')
                .AppendLine();
            AppendTopLayers(builder, "  L(left) ", wa);
            AppendTopLayers(builder, "  R(right)", wb);
            AppendFieldColumns(builder, biomes, landforms, alongX, alongZ);
        }

        /// <summary>
        ///     Walks EVERY row of the boundary and reports the largest per-layer change between the last texel
        ///     of one tile and the first texel of the other. This is the measurement the earlier profile could
        ///     not make: a median over 64 stations is 0.0000 when 61 of them are flat, however large the other
        ///     three are.
        /// </summary>
        private static void AppendWorstBoundaryRows(
            StringBuilder builder,
            Terrain left, Terrain right,
            float[,,] leftMap, int lw, int lh, int ll,
            float[,,] rightMap, int rw, int rh, int rl,
            in SeamDetailEdge bounds, bool vertical)
        {
            var rows = vertical ? lh : lw;
            var over = 0;
            var worstStep = 0f;
            var worstRow = -1;
            var worstLayer = -1;
            var worstPair = string.Empty;

            // Top offenders, kept small: this is a pointer to where to look, not a census.
            var top = new List<(float Step, int Row, int Layer)>();

            for (var row = 0; row < rows; row++)
            {
                var a = Slice(leftMap, lw, lh, ll, vertical, row, lw - 1);
                var b = Slice(rightMap, rw, rh, rl, vertical, row, 0);
                var step = 0f;
                var layer = -1;
                for (var l = 0; l < ll && l < rl; l++)
                {
                    var delta = Mathf.Abs(b[l] - a[l]);
                    if (delta <= step)
                        continue;
                    step = delta;
                    layer = l;
                }

                if (step > SeamDetailAbsoluteStepBar)
                {
                    over++;
                    top.Add((step, row, layer));
                }

                if (step <= worstStep)
                    continue;
                worstStep = step;
                worstRow = row;
                worstLayer = layer;
                worstPair = "L" + layer + " left=" + a[layer].ToString("F3", CultureInfo.InvariantCulture) +
                           " right=" + b[layer].ToString("F3", CultureInfo.InvariantCulture);
            }

            builder.AppendLine();
            builder.AppendLine("=== every row of the boundary (last texel vs first texel) ===");
            builder.AppendLine("rows=" + rows + " rowsOverBar(" +
                               SeamDetailAbsoluteStepBar.ToString("F2", CultureInfo.InvariantCulture) + ")=" +
                               over + " worstStep=" + worstStep.ToString("F3", CultureInfo.InvariantCulture) +
                               " at row=" + worstRow + " (" + worstPair + ")");
            if (worstRow < 0 || worstLayer < 0)
            {
                builder.AppendLine("VERDICT: no row exceeds the bar. The two tiles AGREE at every boundary texel,");
                builder.AppendLine("so this edge is not the source of the reported hard cut - look elsewhere.");
                return;
            }

            // The row index runs along the edge. For a vertical seam that is the tile's Z texel, so the span and
            // origin are the Z ones; for a horizontal seam it is the X texel. Declared before first use: the
            // run report below needs it too.
            var alongOrigin = vertical ? left.transform.position.z : left.transform.position.x;
            var alongSpan = vertical ? left.terrainData.size.z : left.terrainData.size.x;
            var worldAlong = alongOrigin + alongSpan * (worstRow / (float)Mathf.Max(1, rows - 1));
            builder.AppendLine("worst row maps to world along-edge coordinate ~" +
                               worldAlong.ToString("F1", CultureInfo.InvariantCulture));

            top.Sort((p, q) => q.Step.CompareTo(p.Step));
            builder.AppendLine("worst rows (step, row, layer):");
            for (var i = 0; i < top.Count && i < 12; i++)
            {
                builder.Append("  step=").Append(top[i].Step.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(" row=").Append(top[i].Row)
                    .Append(" L").Append(top[i].Layer)
                    .AppendLine();
            }

            // WHERE the offending rows are matters more than how bad the worst one is. A cluster is a patch of
            // ground; rows spread over the whole edge mean the two tiles are painted differently everywhere and
            // the seam is the whole boundary. The earlier attempt to read this from a 64-station median could
            // not tell those apart.
            top.Sort((p, q) => p.Row.CompareTo(q.Row));
            builder.AppendLine("runs of offending rows (contiguous, gaps <= 2 rows merged):");
            // The runs are also kept, because they are the ONLY rows where the seam exists and the boundary
            // ledger below has to be read over exactly those rows. Re-deriving them there from a row count
            // would be a second measurement of the same thing, free to disagree with this one.
            BoundaryLedgerDetailRuns.Clear();
            BoundaryLedgerRunsReady = false;
            var runStart = -1;
            var runLast = -1;
            for (var i = 0; i <= top.Count; i++)
            {
                var isRow = i < top.Count;
                if (isRow && runStart < 0)
                {
                    runStart = top[i].Row;
                    runLast = top[i].Row;
                    continue;
                }

                if (isRow && top[i].Row - runLast <= 2)
                {
                    runLast = top[i].Row;
                    continue;
                }

                if (runStart >= 0)
                {
                    var from = alongOrigin + alongSpan * (runStart / (float)Mathf.Max(1, rows - 1));
                    var to = alongOrigin + alongSpan * (runLast / (float)Mathf.Max(1, rows - 1));
                    builder.Append("  rows ").Append(runStart).Append("..").Append(runLast)
                        .Append("  (").Append(runLast - runStart + 1).Append(" rows, world ")
                        .Append(from.ToString("F0", CultureInfo.InvariantCulture)).Append("..")
                        .Append(to.ToString("F0", CultureInfo.InvariantCulture)).Append('m')
                        .AppendLine(")");
                    BoundaryLedgerDetailRuns.Add(new Vector2Int(runStart, runLast));
                    runStart = -1;
                    runLast = -1;
                }

                if (isRow)
                {
                    runStart = top[i].Row;
                    runLast = top[i].Row;
                }
            }

            BoundaryLedgerRunsReady = top.Count > 0;

            // Which LAYER carries the bad steps. If one layer dominates, the seam is that layer's path.
            var byLayer = new int[Mathf.Max(ll, rl)];
            for (var i = 0; i < top.Count; i++)
            {
                if (top[i].Layer >= 0 && top[i].Layer < byLayer.Length)
                    byLayer[top[i].Layer]++;
            }

            builder.Append("offending rows by layer:");
            for (var l = 0; l < byLayer.Length; l++)
            {
                if (byLayer[l] > 0)
                    builder.Append(" L").Append(l).Append('=').Append(byLayer[l]);
            }

            builder.AppendLine();

            AppendWorstRowStacks(builder, left, right, leftMap, lw, lh, ll, rightMap, rw, rh, rl,
                vertical, top);
        }

        /// <summary>
        ///     For the worst rows, prints the FULL per-layer stack at several depths inside each tile. The
        ///     top-6 summary above can only say "grass is missing"; it cannot say what took its place, and
        ///     "sand on one side, grass on the other" and "bare rock on one side" are different bugs with
        ///     different owners.
        /// </summary>
        private static void AppendWorstRowStacks(
            StringBuilder builder,
            Terrain left, Terrain right,
            float[,,] leftMap, int lw, int lh, int ll,
            float[,,] rightMap, int rw, int rh, int rl,
            bool vertical, List<(float Step, int Row, int Layer)> top)
        {
            if (top.Count == 0)
                return;

            // Spread the picks over the ROW list so one long run cannot fill every slot, then take the deepest
            // rows first - they are the ones in the camera's frame.
            var picks = new List<int>();
            var stride = Mathf.Max(1, top.Count / SeamStackRows);
            for (var i = 0; i < top.Count && picks.Count < SeamStackRows; i += stride)
                picks.Add(top[i].Row);

            // Column offsets into each tile, taken from the same table the profile uses so a "0 texels" sample
            // here and a "boundary straddle" there mean the same thing.
            var offsets = new[] { 0, 4, 16, 64 };

            for (var p = 0; p < picks.Count; p++)
            {
                var row = picks[p];
                builder.AppendLine();
                builder.AppendLine("--- row " + row + ": full stack, texels inward from the boundary ---");

                for (var o = 0; o < offsets.Length; o++)
                {
                    var leftTexel = lw - 1 - offsets[o];
                    var rightTexel = offsets[o];
                    if (leftTexel < 0 || rightTexel >= rw)
                        continue;

                    var a = Slice(leftMap, lw, lh, ll, vertical, row, leftTexel);
                    var b = Slice(rightMap, rw, rh, rl, vertical, row, rightTexel);

                    builder.Append("  +").Append(offsets[o]).Append("  L(").Append(left.name).Append("):");
                    AppendLayerList(builder, a);
                    builder.AppendLine();
                    builder.Append("  +").Append(offsets[o]).Append("  R(").Append(right.name).Append("):");
                    AppendLayerList(builder, b);
                    builder.AppendLine();

                    var sumA = 0f;
                    var sumB = 0f;
                    for (var l = 0; l < ll; l++) sumA += a[l];
                    for (var l = 0; l < rl; l++) sumB += b[l];
                    builder.Append("      weightSum L=").Append(sumA.ToString("F3", CultureInfo.InvariantCulture))
                        .Append(" R=").Append(sumB.ToString("F3", CultureInfo.InvariantCulture))
                        .AppendLine();
                }
            }
        }

        /// <summary>Every layer with a non-trivial weight, as L&lt;index&gt;=&lt;weight&gt;.</summary>
        private static void AppendLayerList(StringBuilder builder, float[] weights)
        {
            var any = false;
            for (var l = 0; l < weights.Length; l++)
            {
                if (weights[l] <= 0.005f)
                    continue;
                builder.Append(" L").Append(l).Append('=').Append(weights[l].ToString("F3", CultureInfo.InvariantCulture));
                any = true;
            }

            if (!any)
                builder.Append(" (all layers zero)");
        }

        private static float[] Slice(
            float[,,] map, int w, int h, int layers, bool vertical, int along, int texel)
        {
            var slice = new float[layers];
            for (var l = 0; l < layers; l++)
                slice[l] = vertical ? map[along, texel, l] : map[texel, along, l];
            return slice;
        }

        /// <summary>Names the heaviest layers on one side, so the owner of the boundary texel is readable.</summary>
        private static void AppendTopLayers(StringBuilder builder, string prefix, float[] weights)
        {
            builder.Append(prefix).Append(':');
            var taken = new List<int>(SeamFieldTopLayers);
            for (var pick = 0; pick < SeamFieldTopLayers; pick++)
            {
                var best = -1;
                var bestWeight = 0.02f;
                for (var l = 0; l < weights.Length; l++)
                {
                    if (taken.Contains(l) || weights[l] <= bestWeight)
                        continue;
                    best = l;
                    bestWeight = weights[l];
                }

                if (best < 0)
                    break;
                taken.Add(best);
                builder.Append(" L").Append(best).Append('=')
                    .Append(weights[best].ToString("F3", CultureInfo.InvariantCulture));
            }

            builder.AppendLine();
        }

        /// <summary>
        ///     The classification field's own state across the boundary: it samples the cell either side of the
        ///     seam and reports whether the dominant biome and the dominant weight actually change. If they do
        ///     not, the two tiles are being PAINTED differently from the same classification, and the defect is
        ///     in the painter. If they do, the seam is a classification result and no blend softening in the
        ///     painter can remove it.
        /// </summary>
        private static void AppendFieldColumns(
            StringBuilder builder, BiomeField biomes, LandformField landforms, float worldX, float worldZ)
        {
            if (biomes == null || landforms == null)
                return;

            var cellSize = Mathf.Max(0.01f, landforms.CellSize);
            var cx = Mathf.Clamp(Mathf.FloorToInt(worldX / cellSize), 0, biomes.Width - 1);
            var cz = Mathf.Clamp(Mathf.FloorToInt(worldZ / cellSize), 0, biomes.Height - 1);

            builder.Append("  field");
            // Either side of the seam, so a flip is visible rather than inferred.
            for (var d = -1; d <= 1; d++)
            {
                var x = Mathf.Clamp(cx + d, 0, biomes.Width - 1);
                var cell = cz * biomes.Width + x;
                biomes.TryGetDominantStableId(cell, out var dominant);
                var best = -1;
                var bestWeight = 0f;
                for (var b = 0; b < biomes.BiomeCount; b++)
                {
                    var weight = biomes.Weights[cell * biomes.BiomeCount + b];
                    if (weight <= bestWeight)
                        continue;
                    best = b;
                    bestWeight = weight;
                }

                builder.Append("  c").Append(x).Append(": ").Append(dominant ?? "(none)");
                if (best >= 0)
                    builder.Append('=').Append(bestWeight.ToString("F3", CultureInfo.InvariantCulture));
                builder.Append(" bd=").Append(biomes.BiomeBorderDistance[cell])
                    .Append(" bn=").Append(biomes.BiomeBorderNeighbor[cell]);
            }

            builder.AppendLine();
        }
    }
}
#endif
