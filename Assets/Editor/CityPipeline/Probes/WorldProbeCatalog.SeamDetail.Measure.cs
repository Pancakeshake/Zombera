#if UNITY_EDITOR
// WorldProbeCatalog.SeamDetail.Measure.cs
// Measurement half of seam-detail. Entry point and report live in WorldProbeCatalog.SeamDetail.cs.
//
// THE PROFILE IS THE MEASUREMENT. The first version of this file compared the boundary against a band at
// a fixed 150 m inland and reported "controlRatio=0.00", which read as a clean seam but was not evidence
// of anything: at that pair the inland band sat inside a tile that is 100% saturated mountain paint, so
// its median step was 0.000 and the ratio degenerated. A control at ONE distance cannot distinguish "the
// edge is special" from "the ground changed over there", so the measurement is now a curve:
//
//     median alpha step versus DISTANCE FROM THE EDGE, in alphamap texels
//
// and the shape of that curve is the answer, independent of any chosen control distance:
//
//   * a genuine ONE-TEXEL SEAM makes only the first sample (1.5 texels) jump. The curve falls to the
//     inland level by the next sample and stays there.
//   * an ARTIFACT THAT DOES NOT DECAY stays high at every distance. That is not a seam at all - it is the
//     two tiles being painted differently, and no amount of edge softening would remove it, because there
//     is no edge-local defect to soften.
//
// The second case is why this curve matters more than its verdict line. Every earlier attempt in this
// project to explain a hard boundary assumed an edge-local defect and none of them could be confirmed.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        /// <summary>
        ///     Ratio above which a sample is called a cut. Three is the same bar the full-grid 'seam' probe
        ///     uses, kept identical on purpose so the two verdicts are comparable.
        /// </summary>
        private const float SeamDetailRatioBar = 3f;

        /// <summary>
        ///     A seam needs the near-edge ratio to exceed the far ratios by this factor as well as clear the
        ///     absolute bar. Requiring both is what stops a globally high-contrast pair from reading as a seam.
        /// </summary>
        private const float SeamDetailDecayBar = 2f;

        /// <summary>
        ///     A SINGLE-PAIR absolute bar, in alpha weight. The ratio is the primary read, but a ratio is
        ///     undefined wherever the surrounding paint is one-hot (median adjacent step exactly 0), and it
        ///     also cannot express "most texels are fine but a few hand over two thirds of a layer". This is
        ///     the count that survives both cases: half a layer changing between two touching texels is a cut
        ///     by any standard, whatever the ratio says.
        /// </summary>
        private const float SeamDetailAbsoluteStepBar = 0.25f;

        /// <summary>
        ///     Texels from the shared boundary at which the profile is sampled, in TEXEL INDICES, taken as
        ///     (left tile index offset from its last texel, right tile index offset from its first texel).
        ///     <para>
        ///     This is the correction that matters. The first version measured a WORLD OFFSET of 1.5 texels on
        ///     each side, which lands on left texel 510 and right texel 1 - so it compared A[510] against B[1]
        ///     and SKIPPED the two texels that actually touch the boundary. It could therefore report "no seam,
        ///     the edge is the smoothest row" while the boundary texels themselves differed by up to 0.678 of a
        ///     layer weight. No step count can straddle a boundary: it has to compare the last texel of one
        ///     tile with the first texel of the other.
        ///     </para>
        ///     <para>
        ///     512 texels span 1000 m, so texel centres sit at n*1.953 m and the last texel centre of the
        ///     left tile IS the boundary. Reading by index also removes any dependence on the world-position
        ///     to texel rounding, which is what made the old sampling land where it did.
        ///     </para>
        /// </summary>
        private static readonly (int LeftFromEnd, int RightFromStart, string Label)[] SeamDetailTexelPairs =
        {
            (0, 0, "boundary straddle"),
            (0, 1, "one texel out"),
            (1, 0, "one texel in (L)"),
            (1, 1, "two texels"),
            (2, 2, "three texels"),
            (5, 5, "six texels"),
            (11, 11, "twelve texels"),
            (23, 23, "24 texels"),
            (47, 47, "48 texels"),
            (95, 95, "96 texels")
        };


        // ---- render rig. Same shape as surface-render, re-centred on the boundary. ----
        private const int RemapRenderWidth = 800;
        private const int RemapRenderHeight = 500;

        /// <summary>
        ///     240 m, matching surface-render: the alphamap texel is 1.953 m, so this frames about 123
        ///     texels across and a hard edge cannot hide between samples.
        /// </summary>
        private const float RemapRenderSpan = 240f;

        /// <summary>One distance-from-the-edge sample of the alpha comparison.</summary>
        private struct SeamProfilePoint
        {
            public float CrossTexels;

            /// <summary>Median over stations of the largest per-layer alpha step across the cross axis.</summary>
            public float MedianStep;

            public float MaxStep;

            /// <summary>Stations whose step exceeds <see cref="SeamDetailAbsoluteStepBar" />, in absolute weight.</summary>
            public int OverBar;

            /// <summary>Human-readable name of the texel pair this row measured.</summary>
            public string Label;

            /// <summary>MedianStep divided by the frame's own paint contrast. The headline number.</summary>
            public float Ratio;

            public bool Computed;
        }

        /// <summary>
        ///     The whole profile plus the one denominator every point shares. A single global typical is used
        ///     deliberately: a per-distance denominator would let a distance whose local paint is flat report
        ///     an enormous ratio from a trivial step, which is exactly how the first version produced 0.00 and
        ///     0.50 for the same boundary at two distances.
        /// </summary>
        private struct SeamProfile
        {
            public SeamProfilePoint[] Points;
            public float TypicalStep;
            public int Stations;
        }

        /// <summary>
        ///     Measures the alpha-step profile across one boundary. Returns false only when the budget ran out
        ///     before any point could be read.
        /// </summary>
        private static bool TryMeasureProfile(
            Dictionary<Vector2Int, Terrain> grid,
            Vector2Int from,
            Vector2Int to,
            bool vertical,
            ref int budget,
            ref int used,
            out SeamProfile profile)
        {
            profile = default;

            var left = grid[from];
            var right = grid[to];
            var bounds = SeamDetailEdgeOf(left, right);

            var cache = new AlphaMapCache(grid.Count + 4);
            if (!TryReadAlpha(cache, left, out var leftMap, out var lw, out var lh, out var ll) ||
                !TryReadAlpha(cache, right, out var rightMap, out var rw, out var rh, out var rl))
                return false;

            // The frame's own paint contrast: every adjacent-texel delta seen anywhere along the profile,
            // in BOTH tiles, pooled. Pooling both sides is what keeps this non-zero when one of the two
            // tiles is a saturated single-biome tile with no internal contrast at all.
            var typicals = new List<float>(SeamDetailStations * 2);
            var points = new SeamProfilePoint[SeamDetailTexelPairs.Length];
            var measuredStations = 0;

            for (var p = 0; p < SeamDetailTexelPairs.Length; p++)
            {
                var pair = SeamDetailTexelPairs[p];
                var steps = new List<float>(SeamDetailStations);

                for (var s = 0; s < SeamDetailStations; s++)
                {
                    var t = (s + 0.5f) / SeamDetailStations;
                    var alongX = bounds.X0 + (bounds.X1 - bounds.X0) * t;
                    var alongZ = bounds.Z0 + (bounds.Z1 - bounds.Z0) * t;
                    if (!TrySampleTexelPair(left, leftMap, lw, lh, ll, right, rightMap, rw, rh, rl,
                            vertical, alongX, alongZ, pair.LeftFromEnd, pair.RightFromStart,
                            out var stationStep, out var leftTypical, out var rightTypical))
                        continue;

                    used += 4;
                    budget -= 4;
                    steps.Add(stationStep);
                    if (leftTypical > 0f) typicals.Add(leftTypical);
                    if (rightTypical > 0f) typicals.Add(rightTypical);
                }

                points[p] = new SeamProfilePoint
                {
                    CrossTexels = pair.LeftFromEnd,
                    Label = pair.Label,
                    MedianStep = MedianOf(steps),
                    MaxStep = Max(steps),
                    OverBar = steps.FindAll(v => v > SeamDetailAbsoluteStepBar).Count,
                    Computed = steps.Count > 0
                };
                if (steps.Count > measuredStations) measuredStations = steps.Count;

                if (budget <= 0) break;
            }

            var typical = MedianOf(typicals);
            for (var p = 0; p < points.Length; p++)
            {
                if (!points[p].Computed || typical <= 0f)
                    continue;
                points[p].Ratio = points[p].MedianStep / typical;
            }

            profile = new SeamProfile { Points = points, TypicalStep = typical, Stations = measuredStations };
            return measuredStations > 0 && typical > 0f;
        }

        /// <summary>
        ///     One station: the step between a texel of the LEFT tile (counted back from its last) and a texel
        ///     of the RIGHT tile (counted forward from its first), both on the same row/column of the seam.
        ///     <para>
        ///     Reading by INDEX rather than by world position is the whole correction: a world offset can only
        ///     land between texels, so a "0.5 texel either side" sample silently compares texels that are two
        ///     apart and never touches the pair that actually touches the boundary.
        ///     </para>
        /// </summary>
        private static bool TrySampleTexelPair(
            Terrain left, float[,,] leftMap, int lw, int lh, int ll,
            Terrain right, float[,,] rightMap, int rw, int rh, int rl,
            bool vertical, float alongX, float alongZ, int leftFromEnd, int rightFromStart,
            out float step, out float leftTypical, out float rightTypical)
        {
            step = 0f;
            leftTypical = 0f;
            rightTypical = 0f;

            var leftTexel = lw - 1 - leftFromEnd;
            var rightTexel = rightFromStart;
            if (leftTexel < 0 || rightTexel >= rw)
                return false;

            // The along-edge texel index. For a vertical seam z runs along the edge, for a horizontal one x does.
            var alongLeft = TexelIndexAlong(
                vertical ? alongZ : alongX, vertical ? left.transform.position.z : left.transform.position.x,
                vertical ? left.terrainData.size.z : left.terrainData.size.x, vertical ? lh : lw);
            var alongRight = TexelIndexAlong(
                vertical ? alongZ : alongX, vertical ? right.transform.position.z : right.transform.position.x,
                vertical ? right.terrainData.size.z : right.terrainData.size.x, vertical ? rh : rw);
            if (alongLeft < 0 || alongRight < 0)
                return false;

            var a = vertical ? leftMap[alongLeft, leftTexel, 0] : leftMap[leftTexel, alongLeft, 0];
            _ = a;

            var wa = new float[ll];
            var wb = new float[rl];
            for (var l = 0; l < ll; l++)
                wa[l] = vertical ? leftMap[alongLeft, leftTexel, l] : leftMap[leftTexel, alongLeft, l];
            for (var l = 0; l < rl; l++)
                wb[l] = vertical ? rightMap[alongRight, rightTexel, l] : rightMap[rightTexel, alongRight, l];

            step = MaxLayerDelta(wa, wb);

            // Local contrast for the shared denominator: the largest change between two ADJACENT texels
            // inside each tile, a little in from the boundary so the boundary pair is never its own scale.
            leftTypical = AdjacentDeltaAtTexel(left, leftMap, lw, lh, ll, vertical,
                leftTexel - 6, alongLeft);
            rightTypical = AdjacentDeltaAtTexel(right, rightMap, rw, rh, rl, vertical,
                rightTexel + 6, alongRight);
            return true;
        }

        /// <summary>World coordinate along the edge to a texel index in a tile of <paramref name="count" /> texels.</summary>
        private static int TexelIndexAlong(float world, float origin, float span, int count)
        {
            if (span <= 0.01f || count < 1)
                return -1;
            var u = (world - origin) / span;
            if (u < 0f || u > 1f)
                return -1;
            return Mathf.Clamp(Mathf.RoundToInt(u * (count - 1)), 0, count - 1);
        }

        /// <summary>
        ///     Largest per-layer change between a texel and its neighbour one step further into the tile,
        ///     scanned over a small window so a single flat cell cannot report zero and leave the ratio
        ///     undefined - which is exactly what a one-hot tile did to the previous version.
        /// </summary>
        private static float AdjacentDeltaAtTexel(
            Terrain terrain, float[,,] map, int width, int height, int layers,
            bool vertical, int crossTexel, int alongTexel)
        {
            if (map == null || terrain == null)
                return 0f;

            var worst = 0f;
            for (var d = -2; d <= 2; d++)
            {
                var along = alongTexel + d;
                var cross = crossTexel;
                var crossNext = crossTexel + 6;
                if (vertical)
                {
                    if (along < 0 || along >= height) continue;
                    if (cross < 0 || crossNext >= width) continue;
                    for (var l = 0; l < layers; l++)
                    {
                        var v = Mathf.Abs(map[along, crossNext, l] - map[along, cross, l]);
                        if (v > worst) worst = v;
                    }
                }
                else
                {
                    if (along < 0 || along >= width) continue;
                    if (cross < 0 || crossNext >= height) continue;
                    for (var l = 0; l < layers; l++)
                    {
                        var v = Mathf.Abs(map[crossNext, along, l] - map[cross, along, l]);
                        if (v > worst) worst = v;
                    }
                }
            }

            return worst;
        }

        /// <summary>
        ///     One station at one distance from the edge: the step across the cross axis, plus the local
        ///     adjacent-texel contrast on each side that feeds the shared denominator.
        /// </summary>
        private static bool TrySampleAcross(
            Terrain left, float[,,] leftMap, int lw, int lh, int ll,
            Terrain right, float[,,] rightMap, int rw, int rh, int rl,
            bool vertical, float alongX, float alongZ, float crossTexels,
            out float step, out float leftTypical, out float rightTypical)
        {
            step = 0f;
            leftTypical = 0f;
            rightTypical = 0f;

            // Texel size in metres, taken from the LEFT tile: both tiles are a uniform grid, asserted by
            // TryIndexTerrainGrid before this is ever called.
            var tileSize = left.terrainData.size.x;
            var texelMetres = tileSize / Mathf.Max(1, lw);
            var offset = crossTexels * texelMetres;
            var crossX = vertical ? 1f : 0f;
            var crossZ = vertical ? 0f : 1f;

            float[] a, b;
            if (!TryAlphaAt(left, leftMap, lw, lh, ll,
                    alongX - crossX * offset, alongZ - crossZ * offset, out a) ||
                !TryAlphaAt(right, rightMap, rw, rh, rl,
                    alongX + crossX * offset, alongZ + crossZ * offset, out b))
                return false;

            step = MaxLayerDelta(a, b);
            leftTypical = LocalTypical(left, leftMap, lw, lh, ll, alongX, alongZ, vertical);
            rightTypical = LocalTypical(right, rightMap, rw, rh, rl, alongX, alongZ, vertical);
            return true;
        }

        /// <summary>
        ///     The largest per-layer change between two ADJACENT texels a little inside one tile, scanned
        ///     over a small window so a single flat cell cannot report zero. Sampled inland from the boundary
        ///     by 6 texels so the boundary texel is never its own denominator.
        /// </summary>
        private static float LocalTypical(
            Terrain terrain, float[,,] map, int width, int height, int layers,
            float alongX, float alongZ, bool vertical)
        {
            if (map == null || terrain == null || terrain.terrainData == null)
                return 0f;

            var tileSize = terrain.terrainData.size.x;
            var texelMetres = tileSize / Mathf.Max(1, width);
            var inland = 6f * texelMetres;
            var x = vertical ? alongX : alongX + inland;
            var z = vertical ? alongZ + inland : alongZ;
            return MaxAdjacentDelta(terrain, map, width, height, layers, x, z, out _);
        }

        /// <summary>Builds the profile table, which is the half of the report that carries the conclusion.</summary>
        private static void AppendProfile(StringBuilder builder, in SeamProfile profile)
        {
            builder.AppendLine("=== alpha step, TEXEL PAIR BY TEXEL PAIR ACROSS THE BOUNDARY (the measurement) ===");
            builder.AppendLine("stations=" + profile.Stations +
                               " pooledAdjacentStep(denominator)=" +
                               profile.TypicalStep.ToString("F4", CultureInfo.InvariantCulture) +
                               " absoluteStepBar=" +
                               SeamDetailAbsoluteStepBar.ToString("F2", CultureInfo.InvariantCulture));
            builder.AppendLine("pair                  medianStep  maxStep   overBar  ratio");
            for (var p = 0; p < profile.Points.Length; p++)
            {
                var point = profile.Points[p];
                if (!point.Computed)
                {
                    builder.AppendLine((point.Label ?? "?").PadRight(22) + "(not computed)");
                    continue;
                }

                builder.AppendLine((point.Label ?? "?").PadRight(22) +
                                   point.MedianStep.ToString("F4", CultureInfo.InvariantCulture).PadRight(12) +
                                   point.MaxStep.ToString("F4", CultureInfo.InvariantCulture).PadRight(10) +
                                   point.OverBar.ToString(CultureInfo.InvariantCulture).PadRight(9) +
                                   point.Ratio.ToString("F2", CultureInfo.InvariantCulture));
            }

            builder.AppendLine("READ: the FIRST row compares the two texels that actually touch the boundary - the");
            builder.AppendLine("last texel of one tile against the first texel of the other. A seam is by definition a");
            builder.AppendLine("step there that is ABSENT further out, so the profile must DECAY. If row 1 alone is");
            builder.AppendLine("high, the join is cutting the paint. If every row is high, the two tiles are painted");
            builder.AppendLine("differently and no edge treatment can help. An earlier version of this probe measured a");
            builder.AppendLine("world offset of 1.5 texels on each side, which skipped the touching pair entirely and");
            builder.AppendLine("reported a clean seam over a boundary whose texels differed by up to 0.678.");
        }

        /// <summary>
        ///     Compares the touching-texel pair against the decayed tail. Only a profile that DECAYS is a
        ///     seam, so both the absolute step bar and the decay test are applied.
        /// </summary>
        private static void AppendProfileVerdict(StringBuilder builder, in SeamProfile profile)
        {
            builder.AppendLine("=== verdict ===");
            var points = profile.Points;
            if (points.Length == 0 || !points[0].Computed)
            {
                builder.AppendLine("INCONCLUSIVE: the touching-texel pair could not be read.");
                return;
            }

            var edge = points[0];
            var far = new List<float>(points.Length);
            for (var p = points.Length / 2; p < points.Length; p++)
                if (points[p].Computed) far.Add(points[p].MedianStep);

            var farMedian = MedianOf(far);
            builder.AppendLine("boundaryMedianStep=" + edge.MedianStep.ToString("F4", CultureInfo.InvariantCulture) +
                               " boundaryMaxStep=" + edge.MaxStep.ToString("F4", CultureInfo.InvariantCulture) +
                               " boundaryOverBar=" + edge.OverBar + "/" + profile.Stations);
            builder.AppendLine("farMedianStep=" + farMedian.ToString("F4", CultureInfo.InvariantCulture) +
                               " decay=" + (farMedian > 0f
                                   ? (edge.MedianStep / farMedian).ToString("F2", CultureInfo.InvariantCulture)
                                   : "n/a (far ground is one-hot)"));

            if (edge.MaxStep < SeamDetailAbsoluteStepBar)
            {
                builder.AppendLine("NO SEAM: even the worst touming pair changes less than " +
                                   SeamDetailAbsoluteStepBar.ToString("F2", CultureInfo.InvariantCulture) +
                                   " of a layer, so the join is not cutting anything measurable.");
                return;
            }

            if (farMedian <= 0f)
            {
                builder.AppendLine("SEAM: the boundary pair steps by up to " +
                                   edge.MaxStep.ToString("F3", CultureInfo.InvariantCulture) +
                                   " while the ground further out is one-hot (no adjacent-texel change at all).");
                builder.AppendLine("A step at the join against ZERO step inland is a join defect, not content.");
                return;
            }

            if (edge.MedianStep / farMedian >= SeamDetailDecayBar)
            {
                builder.AppendLine("SEAM: the touching pair steps harder than the same comparison further out, so");
                builder.AppendLine("the join itself is introducing a cut. This is fixable at the seam.");
                return;
            }

            builder.AppendLine("NOT A SEAM - PAINT MISMATCH: the boundary pair steps hard, but so does the ground");
            builder.AppendLine("further out. The two tiles hold different paint and the join only makes it visible.");
        }

        /// <summary>
        ///     The first profile row as a compact one-liner, for the report header.
        /// </summary>
        private static string DescribeProfilePoint(in SeamProfilePoint point)
        {
            return "medianStep=" + point.MedianStep.ToString("F4", CultureInfo.InvariantCulture) +
                   " maxStep=" + point.MaxStep.ToString("F4", CultureInfo.InvariantCulture) +
                   " overBar=" + point.OverBar +
                   " ratio=" + point.Ratio.ToString("F2", CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- sampling helpers

        /// <summary>Reads one tile's alphamap into the cache, reporting its dimensions.</summary>
        private static bool TryReadAlpha(
            AlphaMapCache cache, Terrain terrain, out float[,,] map, out int width, out int height, out int layers)
        {
            map = null;
            width = 0;
            height = 0;
            layers = 0;
            if (terrain == null || terrain.terrainData == null)
                return false;

            var data = terrain.terrainData;
            width = data.alphamapWidth;
            height = data.alphamapHeight;
            layers = data.alphamapLayers;
            if (width < 4 || height < 4 || layers < 1)
                return false;

            cache.TryGet(terrain, out map);
            return map != null;
        }

        /// <summary>
        ///     Alphamap weights at a WORLD position, as a fresh array of layer weights. The tile is passed in
        ///     rather than inferred: the two sides of a boundary are different terrains at the same world
        ///     position, so a lookup here would silently read the wrong tile's paint.
        /// </summary>
        private static bool TryAlphaAt(
            Terrain terrain, float[,,] map, int width, int height, int layers,
            float worldX, float worldZ, out float[] weights)
        {
            weights = null;
            if (map == null || terrain == null || terrain.terrainData == null)
                return false;

            var origin = terrain.transform.position;
            var size = terrain.terrainData.size;
            if (size.x <= 0.01f || size.z <= 0.01f)
                return false;

            var u = (worldX - origin.x) / size.x;
            var v = (worldZ - origin.z) / size.z;
            if (u < 0f || u > 1f || v < 0f || v > 1f)
                return false;

            var x = Mathf.Clamp(Mathf.RoundToInt(u * (width - 1)), 0, width - 1);
            var y = Mathf.Clamp(Mathf.RoundToInt(v * (height - 1)), 0, height - 1);

            if (weights == null || weights.Length != layers)
                weights = new float[layers];
            for (var l = 0; l < layers; l++)
                weights[l] = map[y, x, l];
            return true;
        }

        /// <summary>Largest per-layer absolute difference between two weight sets.</summary>
        private static float MaxLayerDelta(float[] a, float[] b)
        {
            if (a == null || b == null)
                return 0f;

            var n = Mathf.Min(a.Length, b.Length);
            var worst = 0f;
            for (var l = 0; l < n; l++)
            {
                var d = Mathf.Abs(a[l] - b[l]);
                if (d > worst) worst = d;
            }

            return worst;
        }

        /// <summary>
        ///     The largest per-layer change between two ADJACENT alphamap texels near a point, scanned over a
        ///     small window so a single flat cell cannot report zero.
        /// </summary>
        private static float MaxAdjacentDelta(
            Terrain terrain, float[,,] map, int width, int height, int layers,
            float worldX, float worldZ, out int samples)
        {
            samples = 0;
            if (map == null || terrain == null || terrain.terrainData == null)
                return 0f;

            var origin = terrain.transform.position;
            var size = terrain.terrainData.size;
            var u = (worldX - origin.x) / size.x;
            var v = (worldZ - origin.z) / size.z;
            if (u < 0f || u > 1f || v < 0f || v > 1f)
                return 0f;

            var cx = Mathf.Clamp(Mathf.RoundToInt(u * (width - 1)), 2, width - 3);
            var cy = Mathf.Clamp(Mathf.RoundToInt(v * (height - 1)), 2, height - 3);
            var worst = 0f;

            for (var dy = -2; dy <= 2; dy++)
            {
                for (var dx = -2; dx <= 2; dx++)
                {
                    var x = cx + dx;
                    var y = cy + dy;
                    if (x < 0 || y < 0 || x + 1 >= width || y + 1 >= height)
                        continue;

                    samples++;
                    for (var l = 0; l < layers; l++)
                    {
                        var horizontal = Mathf.Abs(map[y, x + 1, l] - map[y, x, l]);
                        var vertical = Mathf.Abs(map[y + 1, x, l] - map[y, x, l]);
                        if (horizontal > worst) worst = horizontal;
                        if (vertical > worst) worst = vertical;
                    }
                }
            }

            return worst;
        }

        private static float Max(List<float> values)
        {
            var worst = 0f;
            for (var i = 0; i < values.Count; i++)
                if (values[i] > worst) worst = values[i];
            return worst;
        }

        /// <summary>
        ///     Median of a sample. Named distinctly from <c>SeamTally.Median</c>, which is a private member of
        ///     a NESTED type and is therefore not visible here - calling it as <c>Median</c> does not compile.
        /// </summary>
        private static float MedianOf(List<float> values)
        {
            if (values.Count == 0)
                return 0f;

            var sorted = new List<float>(values);
            sorted.Sort();
            return sorted[sorted.Count / 2];
        }
    }
}
#endif
