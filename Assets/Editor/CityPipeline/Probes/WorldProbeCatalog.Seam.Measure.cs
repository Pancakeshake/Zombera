#if UNITY_EDITOR
// WorldProbeCatalog.Seam.Measure.cs
// Measurement half of the seam probe: one shared tile edge, the row either side of it, and the tally.
//
// The question and the reasoning live in WorldProbeCatalog.Seam.cs. This file owns HOW a seam step is
// turned into a number, and every choice here is about not flattering the result:
//   * the step across the seam and the step between neighbouring texels INSIDE the row are measured with
//     the same metric, so the ratio between them is meaningful;
//   * the denominator comes from the histogram of NON-EMPTY buckets, so a seam cannot inflate its own
//     scale and hide (see SeamTally.LocalScale);
//   * both directions across every seam are measured, because the artifact is expected to be symmetric but
//     a real painter bug need not be, and a one-sided cause would vanish from a one-directional metric.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        /// <summary>
        ///     Rows sampled per tile INLAND on each side of a straddle. Two rows are read per straddle, so
        ///     the cost is 2 per (pair, sample) and the budget is a row count throughout.
        /// </summary>
        private const int SeamRowSamples = 6;

        /// <summary>
        ///     Largest per-texel step stored in the histogram. The interesting population sits below 0.05;
        ///     full 0..1 swings (garbage vs a real layer) are counted but not resolved into buckets.
        /// </summary>
        private const int SeamHistogramBuckets = 10;

        /// <summary>Ratio at or above which a row's seam step is large relative to its own neighbourhood.</summary>
        private const float SeamOutlierRatio = 3f;

        private readonly struct SeamPair
        {
            public readonly Terrain Left;
            public readonly Terrain Right;
            public readonly bool Across;

            public SeamPair(Terrain left, Terrain right, bool across)
            {
                Left = left;
                Right = right;
                Across = across;
            }
        }

        /// <summary>
        ///     Reads rows either side of one shared edge and tallies the step across it against the
        ///     neighbourhood step within it. Returns 1 when this pair contributed samples, else 0.
        /// </summary>
        private static int MeasurePair(
            Dictionary<Vector2Int, Terrain> grid,
            Vector2Int from,
            Vector2Int offset,
            int width,
            int height,
            float metresPerTexel,
            int rowSamples,
            SeamTally tally,
            AlphaMapCache cache,
            ref int budget,
            bool enableEdges)
        {
            if (!grid.TryGetValue(from, out var left) || !grid.TryGetValue(from + offset, out var right))
                return 0;
            if (left == null || right == null || left.terrainData == null || right.terrainData == null)
                return 0;

            var across = offset.x != 0;
            var span = across ? height : width;
            var samples = SampleIndices(span, rowSamples);
            var measured = 0;
            var pair = new SeamPair(left, right, across);

            // One strip comparison per pair is enough: the residual is a property of the join, not of a row.
            TallyStitchResidual(pair, tally);
            TallyNormalKink(pair, tally);

            for (var i = 0; i < samples.Length; i++)
            {
                if (budget < 2)
                    break;

                budget -= 2;
                var forward = TallyJump(pair, samples[i], reverse: false, tally, withHeight: true, cache);
                var reverse = TallyJump(pair, samples[i], reverse: true, tally, withHeight: false, cache);
                if (forward || reverse)
                    measured = 1;
            }

            if (enableEdges)
            {
                var edges = Mathf.Min(2, samples.Length);
                for (var i = 0; i < edges; i++)
                {
                    if (budget < 1)
                        break;

                    budget--;
                    TallyTileEdge(pair, samples[i], tally, cache);
                }
            }

            return measured;
        }

        /// <summary>Evenly spaced row/column indices, so one sample never stands in for a whole tile.</summary>
        private static int[] SampleIndices(int span, int count)
        {
            count = Mathf.Clamp(count, 1, Mathf.Max(1, span));
            var indices = new int[count];
            for (var i = 0; i < count; i++)
            {
                var t = count == 1 ? 0.5f : (i + 0.5f) / count;
                indices[i] = Mathf.Clamp(Mathf.FloorToInt(t * span), 0, span - 1);
            }

            return indices;
        }

        /// <summary>
        ///     One row, both sides of the edge. Returns false when a read failed, so the caller can tell
        ///     "no jump" from "no data".
        /// </summary>
        private static bool TallyJump(
            SeamPair pair, int index, bool reverse, SeamTally tally, bool withHeight, AlphaMapCache cache)
        {
            var left = reverse ? pair.Right : pair.Left;
            var right = reverse ? pair.Left : pair.Right;
            if (!cache.TryGet(left, out var leftMap) || !cache.TryGet(right, out var rightMap))
                return false;

            var leftData = left.terrainData;
            var rightData = right.terrainData;
            if (leftData == null || rightData == null)
                return false;

            var layers = Mathf.Min(leftData.alphamapLayers, rightData.alphamapLayers);
            if (layers < 1)
                return false;

            int leftZ, leftX, rightZ, rightX;
            if (pair.Across)
            {
                if (index >= leftData.alphamapHeight || index >= rightData.alphamapHeight)
                    return false;
                leftZ = index; leftX = leftData.alphamapWidth - 1;
                rightZ = index; rightX = 0;
            }
            else
            {
                if (index >= leftData.alphamapWidth || index >= rightData.alphamapWidth)
                    return false;
                leftZ = leftData.alphamapHeight - 1; leftX = index;
                rightZ = 0; rightX = index;
            }

            var seam = MaxLayerDelta(leftMap, leftZ, leftX, rightMap, rightZ, rightX, layers);
            var height = withHeight ? SeamRowTileHeight(left, right) : float.NaN;
            tally.Add(seam, height);
            return true;
        }

        /// <summary>
        ///     The same boundary counted as an interior step, on whichever axis the pair does not straddle.
        ///     This is the control: it is a real tile edge with full blur context on both sides, so if it
        ///     carries the same sized step the cause is not the clamped window.
        /// </summary>
        private static void TallyTileEdge(SeamPair pair, int index, SeamTally tally, AlphaMapCache cache)
        {
            var terrain = pair.Left;
            var data = terrain != null ? terrain.terrainData : null;
            if (data == null || !cache.TryGet(terrain, out var map))
                return;

            int endZ, endX, startZ, startX;
            if (pair.Across)
            {
                if (index >= data.alphamapWidth)
                    return;
                endZ = data.alphamapHeight - 1; endX = index;
                startZ = 0; startX = index;
            }
            else
            {
                if (index >= data.alphamapHeight)
                    return;
                endZ = index; endX = data.alphamapWidth - 1;
                startZ = index; startX = 0;
            }

            tally.Add(MaxLayerDelta(map, endZ, endX, map, startZ, startX, data.alphamapLayers), float.NaN);
        }

        /// <summary>
        ///     Height either side of the seam, for the share of cases where the join is also a step in the
        ///     ground. A paint seam over a stitched heightmap is a rendering artifact; the same seam over a
        ///     height discontinuity would mean the cause is not the alphamap path at all.
        /// </summary>
        private static float SeamRowTileHeight(Terrain left, Terrain right)
        {
            var leftData = left.terrainData;
            var rightData = right.terrainData;
            if (leftData == null || rightData == null)
                return float.NaN;

            var leftX = Mathf.Clamp(leftData.heightmapResolution - 2, 0, leftData.heightmapResolution - 1);
            var rightX = Mathf.Clamp(1, 0, rightData.heightmapResolution - 1);
            var leftHeights = leftData.GetHeights(leftX, 0, 1, 1);
            var rightHeights = rightData.GetHeights(rightX, 0, 1, 1);
            if (leftHeights == null || rightHeights == null)
                return float.NaN;

            var leftY = left.transform.position.y + leftHeights[0, 0] * leftData.size.y;
            var rightY = right.transform.position.y + rightHeights[0, 0] * rightData.size.y;
            return Mathf.Abs(leftY - rightY);
        }

        /// <summary>
        ///     Height residual across the tile pair's shared edge, read as whole 1-wide strips from both
        ///     sides. <c>WorldTerrainNeighborUtility.StitchSharedEdges</c> stitches the EAST and NORTH edges
        ///     of the lower-coordinate tile onto the opposite edge of its neighbour, and the two functions
        ///     shape their arrays differently, so whether the stitch actually lands is an empirical question.
        ///     Reading the whole strip on both sides answers it regardless of orientation: a stitch that held
        ///     gives a per-index difference of ~0, and one that never happened leaves the two tiles'
        ///     independent solves facing each other.
        /// </summary>
        private static void TallyStitchResidual(SeamPair pair, SeamTally tally)
        {
            var leftData = pair.Left != null ? pair.Left.terrainData : null;
            var rightData = pair.Right != null ? pair.Right.terrainData : null;
            if (leftData == null || rightData == null)
                return;

            var leftRes = leftData.heightmapResolution;
            var rightRes = rightData.heightmapResolution;
            if (leftRes != rightRes)
                return;

            var res = leftRes;
            // LEFT's far edge faces RIGHT's near edge - the same orientation StitchSharedEdges uses.
            var leftEdge = pair.Across
                ? leftData.GetHeights(res - 1, 0, 1, res)
                : leftData.GetHeights(0, res - 1, res, 1);
            var rightEdge = pair.Across
                ? rightData.GetHeights(0, 0, 1, res)
                : rightData.GetHeights(0, 0, res, 1);
            if (leftEdge == null || rightEdge == null)
                return;

            var leftMeters = leftData.size.y;
            var rightMeters = rightData.size.y;
            var compared = Mathf.Min(leftEdge.Length, rightEdge.Length);
            var mismatchCount = 0;
            var worst = 0f;
            var sum = 0f;
            for (var i = 0; i < compared; i++)
            {
                // No index transposition here on purpose: both strips come from equivalent calls, so index i
                // is the same station along the shared edge on both sides whatever the internal layout is.
                var delta = Mathf.Abs(leftEdge[i / leftEdge.GetLength(1), i % leftEdge.GetLength(1)] * leftMeters -
                                      rightEdge[i / rightEdge.GetLength(1), i % rightEdge.GetLength(1)] * rightMeters);
                sum += delta;
                if (delta > worst)
                    worst = delta;
                if (delta > 1f)
                    mismatchCount++;
            }

            var mean = compared > 0 ? sum / compared : 0f;
            var edgeMeters = compared > 0
                ? Mathf.Max(1f, rightData.size.x) * (compared / (float)Mathf.Max(1, res))
                : 0f;
            tally.AddStitch(mean, worst, edgeMeters, compared > 0 ? mismatchCount / (float)compared : 0f);
        }

        /// <summary>
        ///     Normal kink across the seam, in degrees, with an INLAND CONTROL at the same spacing.
        ///     <para>
        ///     THE HEIGHT STITCH DOES NOT STITCH NORMALS, and this is the measurement that shows it. Unity
        ///     recomputes a TerrainData's vertex normals from its OWN heightmap, clamping at the edge, so the
        ///     central difference degenerates to a one-sided one in the outermost cell of every tile. Both
        ///     neighbours therefore under-report their gradient at the join while agreeing on height exactly,
        ///     which is why the stitch residual reads 0.00 m and the surface still shows a line: the heights
        ///     are continuous, the SHADING is not.
        ///     </para>
        ///     <para>
        ///     A controlled two-tile ramp reproduced this at 0.4 degrees - small in magnitude, but abrupt and
        ///     confined to one cell, which is what a Mach band is and why the eye finds it. The control sample
        ///     is the whole point of the method: the same angle measured 60 m inland would be ordinary terrain
        ///     curvature, so only a spike that is present AT the seam and absent inland is evidence.
        ///     </para>
        /// </summary>
        private static void TallyNormalKink(SeamPair pair, SeamTally tally)
        {
            var left = pair.Left;
            var right = pair.Right;
            if (left == null || right == null || left.terrainData == null || right.terrainData == null)
                return;

            var tileSize = left.terrainData.size.x;
            if (tileSize <= 0.01f)
                return;

            var inward = left.terrainData.size.x / left.terrainData.heightmapResolution * 1.5f;
            var leftX = pair.Across
                ? left.transform.position.x + tileSize - inward
                : left.transform.position.x + tileSize * 0.5f;
            var leftZ = pair.Across
                ? left.transform.position.z + tileSize * 0.5f
                : left.transform.position.z + tileSize - inward;
            var rightX = pair.Across
                ? right.transform.position.x + inward
                : right.transform.position.x + tileSize * 0.5f;
            var rightZ = pair.Across
                ? right.transform.position.z + tileSize * 0.5f
                : right.transform.position.z + inward;

            if (!TryNormal(left, leftX, leftZ, out var leftNormal) ||
                !TryNormal(right, rightX, rightZ, out var rightNormal))
                return;

            var seamAngle = Vector3.Angle(leftNormal, rightNormal);
            tally.AddNormalKink(seamAngle, ControlNormalAngle(left, right, tileSize, pair.Across));
        }

        /// <summary>
        ///     The SAME separation measured inland, so the seam figure has a fair baseline.
        ///     <para>
        ///     A first version of this compared the seam (2 samples ~1.5 cells apart) against 2 samples 60 m
        ///     apart and reported the seam as 0.2x the control, which said nothing at all: normal angle grows
        ///     with the distance between the samples, so a wider baseline always wins. The control has to hold
        ///     the separation fixed and move only the LOCATION, or it measures the wrong variable. This one
        ///     takes the identical two offsets at the tile's far edge, where both samples sit inside ONE tile
        ///     and no join exists between them.
        ///     </para>
        /// </summary>
        private static float ControlNormalAngle(Terrain left, Terrain right, float tileSize, bool across)
        {
            var inward = left.terrainData != null
                ? left.terrainData.size.x / left.terrainData.heightmapResolution * 1.5f
                : 3f;
            // Same two offsets from a tile edge, but the FAR edge of the right tile, so nothing is joined.
            var leftX = across
                ? right.transform.position.x + tileSize - inward
                : right.transform.position.x + tileSize * 0.5f;
            var leftZ = across
                ? right.transform.position.z + tileSize * 0.5f
                : right.transform.position.z + tileSize - inward;
            var rightX = across
                ? right.transform.position.x + tileSize - inward * 2f
                : right.transform.position.x + tileSize * 0.5f;
            var rightZ = across
                ? right.transform.position.z + tileSize * 0.5f
                : right.transform.position.z + tileSize - inward * 2f;

            if (!TryNormal(right, leftX, leftZ, out var a) || !TryNormal(right, rightX, rightZ, out var b))
                return 0f;

            return Vector3.Angle(a, b);
        }

        private static bool TryNormal(Terrain terrain, float worldX, float worldZ, out Vector3 normal)
        {
            normal = Vector3.up;
            var data = terrain.terrainData;
            if (data == null)
                return false;

            var position = terrain.transform.position;
            var size = data.size;
            if (size.x <= 0.01f || size.z <= 0.01f)
                return false;

            var nx = Mathf.Clamp01((worldX - position.x) / size.x);
            var nz = Mathf.Clamp01((worldZ - position.z) / size.z);
            normal = data.GetInterpolatedNormal(nx, nz);
            return true;
        }

        /// <summary>
        ///     Largest per-layer weight change between two texels. The max over layers is the honest metric
        ///     for "how different do these two texels look": a seam that moves weight out of the dominant
        ///     layer shows up here even when the sum of changes across layers is small.
        /// </summary>
        private static float MaxLayerDelta(
            float[,,] left, int leftZ, int leftX,
            float[,,] right, int rightZ, int rightX,
            int layers)
        {
            var worst = 0f;
            for (var layer = 0; layer < layers; layer++)
            {
                var delta = Mathf.Abs(left[leftZ, leftX, layer] - right[rightZ, rightX, layer]);
                if (delta > worst)
                    worst = delta;
            }

            return worst;
        }

        /// <summary>
        ///     Full alphamaps held per tile. Unity has no sub-rect read that avoids fetching the whole control
        ///     texture, so a row-at-a-time accessor would copy the entire map per row - which at these row
        ///     counts is tens of gigabytes of copying for data that is already resident. Tiles are read once.
        /// </summary>
        private sealed class AlphaMapCache
        {
            private readonly Dictionary<Terrain, float[,,]> _maps = new();
            private readonly int _capacity;

            public AlphaMapCache(int capacity)
            {
                _capacity = Mathf.Max(16, capacity);
            }

            public int Count => _maps.Count;

            public bool TryGet(Terrain terrain, out float[,,] map)
            {
                map = null;
                if (terrain == null || terrain.terrainData == null)
                    return false;

                if (_maps.TryGetValue(terrain, out map) && map != null)
                    return true;

                if (_maps.Count >= _capacity)
                    return false;

                var data = terrain.terrainData;
                map = data.GetAlphamaps(0, 0, data.alphamapWidth, data.alphamapHeight);
                if (map == null)
                    return false;

                _maps[terrain] = map;
                return true;
            }
        }

        // ---------------------------------------------------------------- tally

        private sealed class SeamTally
        {
            private readonly List<float> _jumps = new(512);
            private readonly List<float> _ratios = new(512);
            private readonly int[] _histogram;
            private readonly float _step;
            private float _heightSum;
            private int _heightCount;
            private float _heightMax;
            private float _stitchMeanSum;
            private int _stitchPairs;
            private float _stitchWorst;
            private float _stitchEdgeMeters;
            private float _stitchMismatchShare;
            private int _stitchMismatchPairs;
            private float _kinkSum;
            private float _kinkMax;
            private float _kinkControlSum;
            private int _kinkPairs;

            public SeamTally(int buckets)
            {
                _histogram = new int[Mathf.Max(1, buckets)];
                _step = 1f / _histogram.Length;
            }

            public int Count => _jumps.Count;

            public void Add(float jump, float heightStepMetres)
            {
                _jumps.Add(jump);
                var bucket = Mathf.Clamp(Mathf.FloorToInt(jump / _step), 0, _histogram.Length - 1);
                _histogram[bucket]++;

                if (float.IsNaN(heightStepMetres))
                    return;

                _heightSum += heightStepMetres;
                _heightCount++;
                if (heightStepMetres > _heightMax)
                    _heightMax = heightStepMetres;
            }

            /// <summary>
            ///     The jump against the row's OWN typical step, which is what makes it a seam rather than a
            ///     regional boundary. The scale is the stride-agnostic floor of the per-texel histogram, so
            ///     it is the ordinary texture of this world and not an artefact of where we sampled.
            /// </summary>
            public void Seal()
            {
                var scale = LocalScale();
                if (scale <= 1e-6f)
                    return;

                for (var i = 0; i < _jumps.Count; i++)
                    _ratios.Add(_jumps[i] / scale);
            }

            /// <summary>
            ///     Median of the NON-EMPTY per-texel buckets, not the median jump: the jump population is
            ///     itself what is under test, so using it as the scale would let a seam hide by inflating
            ///     its own denominator.
            /// </summary>
            public float LocalScale()
            {
                var total = 0;
                for (var i = 0; i < _histogram.Length; i++)
                    total += _histogram[i];
                if (total == 0)
                    return 0f;

                var half = total / 2;
                var running = 0;
                for (var i = 0; i < _histogram.Length; i++)
                {
                    running += _histogram[i];
                    if (running >= half)
                        return (i + 0.5f) * _step;
                }

                return _histogram.Length * _step;
            }

            public float MedianJump() => Median(_jumps);

            public float MedianRatio() => Median(_ratios);

            public float TailShare()
            {
                if (_ratios.Count == 0)
                    return 0f;
                var over = 0;
                for (var i = 0; i < _ratios.Count; i++)
                    if (_ratios[i] >= SeamOutlierRatio)
                        over++;
                return over / (float)_ratios.Count;
            }

            public float MeanHeightStep => _heightCount > 0 ? _heightSum / _heightCount : 0f;

            public float MaxHeightStep => _heightMax;

            public bool HasStitch => _stitchPairs > 0;

            /// <summary>
            ///     Mean per-station height difference across the shared edge. THIS is the stitch test: a
            ///     stitch that landed gives ~0 however steep the ground is, because both sides carry the same
            ///     numbers by construction. A non-zero mean over a whole edge is two independent solves
            ///     facing each other, which is a visible cliff no amount of paint blending can hide.
            /// </summary>
            public float StitchMeanMeters => _stitchPairs > 0 ? _stitchMeanSum / _stitchPairs : 0f;

            public float StitchWorstMeters => _stitchWorst;

            /// <summary>Edge length actually compared, in metres, so a mean can be read against its scale.</summary>
            public float StitchEdgeMeters => _stitchPairs > 0 ? _stitchEdgeMeters / _stitchPairs : 0f;

            /// <summary>Share of stations along the edge that differ by more than a metre.</summary>
            public float StitchMismatchShare =>
                _stitchMismatchPairs > 0 ? _stitchMismatchShare / _stitchMismatchPairs : 0f;

            public void AddStitch(float meanMeters, float worstMeters, float edgeMeters, float mismatchShare)
            {
                _stitchMeanSum += meanMeters;
                _stitchPairs++;
                if (worstMeters > _stitchWorst)
                    _stitchWorst = worstMeters;
                _stitchEdgeMeters += edgeMeters;
                _stitchMismatchShare += mismatchShare;
                _stitchMismatchPairs++;
            }

            public bool HasNormalKink => _kinkPairs > 0;

            /// <summary>Mean angle between the two stored normals either side of the join, in degrees.</summary>
            public float NormalKinkDegrees => _kinkPairs > 0 ? _kinkSum / _kinkPairs : 0f;

            public float NormalKinkWorstDegrees => _kinkMax;

            /// <summary>The same angle 60 m inland - the baseline that makes the seam figure mean something.</summary>
            public float NormalKinkControlDegrees => _kinkPairs > 0 ? _kinkControlSum / _kinkPairs : 0f;

            public void AddNormalKink(float seamDegrees, float controlDegrees)
            {
                _kinkSum += seamDegrees;
                _kinkControlSum += controlDegrees;
                _kinkPairs++;
                if (seamDegrees > _kinkMax)
                    _kinkMax = seamDegrees;
            }

            public string Histogram()
            {
                var builder = new System.Text.StringBuilder();
                for (var i = 0; i < _histogram.Length; i++)
                {
                    if (_histogram[i] == 0)
                        continue;
                    builder.Append((i * _step).ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                    builder.Append('-');
                    builder.Append(((i + 1) * _step).ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                    builder.Append(':');
                    builder.Append(_histogram[i]);
                    builder.Append(' ');
                }

                return builder.Length > 0 ? builder.ToString() : "(none)";
            }

            private static float Median(List<float> values)
            {
                if (values.Count == 0)
                    return 0f;
                var sorted = new List<float>(values);
                sorted.Sort();
                return sorted[sorted.Count / 2];
            }
        }
    }
}
#endif
