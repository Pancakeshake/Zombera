#if UNITY_EDITOR
// WorldProbeCatalog.LakeSite.cs
// Recommends where an authored lake can go on the LIVE terrain.
//
// WHY THIS IS A PROBE rather than a loop in an MCP call: it samples the whole terrain grid, so it has to run
// under TerrainGridSampler's enforced budget or a slow sample could hold the editor past the MCP client
// timeout and be re-executed. It also answers a question the shoreline probes cannot: those describe the
// COAST, and a lake needs inland ground that a river can still drain to that coast.

using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string LakeSiteProbe = "lake-site";

        /// <summary>
        ///     Sea level assumed when judging the terrain, in metres. Fixed because the probe has no profile
        ///     reference, and it matches the shipped <c>HydrologyProfile.seaLevelWorldY</c> of 0. A profile that
        ///     moved sea level would make this probe's "land" test wrong, so it is stated rather than buried.
        /// </summary>
        private const float LakeSeaLevelMeters = 0f;

        /// <summary>
        ///     Side of the square scan grid. 140 x 140 is 19,600 samples - comfortably inside the declared budget,
        ///     and fine enough that one cell is well under a terrain tile.
        /// </summary>
        private const int LakeSiteAxis = 140;

        /// <summary>
        ///     Half-extent of the basin footprint a site is judged on, in metres. This is the number that made the
        ///     difference: judging a site by the ground under its CENTRE alone recommended a spot whose local slope
        ///     read 0.0 degrees while its 600 m ring rose 249 m - and a lake is held at ONE level, so such a site
        ///     cannot hold water.
        /// </summary>
        private const float LakeRingHalfExtentMeters = 300f;

        /// <summary>
        ///     Largest height range the basin footprint may span for the site to be recommended. A lake is a LEVEL
        ///     body, so this is the criterion that decides whether the surrounding ground can hold it.
        /// </summary>
        private const float LakeSiteMaxRingRangeMeters = 25f;

        /// <summary>
        ///     Smallest height range the basin footprint may span for the site to be considered.
        /// </summary>
        /// <remarks>
        ///     A run of 0.0 m over eighty-one samples is not a natural basin - it is a FROZEN CITY PAD, and a lake
        ///     whose footprint sits mostly inside a pad core is rejected by <c>HydrologyPadProtection</c> before it is
        ///     ever carved. Real ground always varies a little, so requiring a small non-zero range is what tells the
        ///     two apart without needing the pad list, which this probe has no access to.
        /// </remarks>
        private const float LakeSiteMinRingRangeMeters = 3f;

        /// <summary>Ground at or below this above sea level is coast, not somewhere to put a lake.</summary>
        private const float LakeSiteMinLandMeters = 40f;

        /// <summary>
        ///     Ground above this is refused by the carve, so a lake authored there is classified and then never
        ///     excavated. Matches the shipped ceiling of 950 m with room to spare.
        /// </summary>
        private const float LakeSiteMaxLandMeters = 500f;

        /// <summary>Fraction of each map edge kept clear, so a reported site is genuinely inland.</summary>
        private const float LakeSiteEdgeMarginFraction = 0.12f;

        private static EditorJobResult RunLakeSite(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var bounds = sampler.Bounds;
            var stepX = bounds.size.x / LakeSiteAxis;
            var stepZ = bounds.size.z / LakeSiteAxis;
            var heights = new float[LakeSiteAxis * LakeSiteAxis];
            var valid = new bool[heights.Length];
            SampleGrid(sampler, bounds, stepX, stepZ, heights, valid, builder);
            if (sampler.Exhausted)
                builder.AppendLine("WARNING: sampling budget exhausted; the scan below is partial.");

            var sea = LakeSeaLevelMeters;
            var radius = Mathf.Max(1, Mathf.RoundToInt(LakeRingHalfExtentMeters / Mathf.Max(stepX, stepZ)));
            var minX = bounds.min.x + bounds.size.x * LakeSiteEdgeMarginFraction;
            var maxX = bounds.max.x - bounds.size.x * LakeSiteEdgeMarginFraction;
            var minZ = bounds.min.z + bounds.size.z * LakeSiteEdgeMarginFraction;
            var maxZ = bounds.max.z - bounds.size.z * LakeSiteEdgeMarginFraction;

            var bestIndex = -1;
            var bestScore = float.MinValue;
            var considered = 0;
            for (var r = radius; r < LakeSiteAxis - radius; r++)
            {
                for (var c = radius; c < LakeSiteAxis - radius; c++)
                {
                    if (!IsCandidate(heights, valid, bounds, stepX, stepZ, r, c, minX, maxX, minZ, maxZ, sea,
                            out var above))
                        continue;

                    var range = RingRange(heights, valid, r, c, radius);
                    if (range < LakeSiteMinRingRangeMeters || range > LakeSiteMaxRingRangeMeters)
                        continue;

                    considered++;
                    // FLAT wins, because that is what a level body needs; low ground breaks ties, because the river
                    // draining the lake then has the shortest and gentlest run to the coast.
                    var score = -range * 10f - above;
                    if (score <= bestScore)
                        continue;
                    bestScore = score;
                    bestIndex = r * LakeSiteAxis + c;
                }
            }

            builder.AppendLine("seaLevel=" + F(sea) + "m scanGrid=" + LakeSiteAxis + "x" + LakeSiteAxis +
                               " step=" + F(stepX) + "x" + F(stepZ) + "m ringRadius=" + radius + " cells (" +
                               F(LakeRingHalfExtentMeters) + "m) considered=" + considered);
            if (bestIndex < 0)
            {
                builder.AppendLine("NO DRAINABLE LAKE SITE: no sampled cell is land between " +
                                   F(LakeSiteMinLandMeters) + "m and " + F(LakeSiteMaxLandMeters) +
                                   "m above sea level, clear of the map edges, with a basin footprint spanning " +
                                   F(LakeSiteMinRingRangeMeters) + ".." + F(LakeSiteMaxRingRangeMeters) + "m.");
                return EditorJobResult.Success(builder.ToString());
            }

            AppendRecommendation(builder, heights, valid, bounds, stepX, stepZ, bestIndex, radius, sea);
            AppendCandidates(builder, heights, valid, bounds, stepX, stepZ, minX, maxX, minZ, maxZ, sea, radius);
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>Cheap per-cell filters, run before the basin scan so the expensive test sees few cells.</summary>
        private static bool IsCandidate(
            float[] heights,
            bool[] valid,
            Bounds bounds,
            float stepX,
            float stepZ,
            int row,
            int column,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            float sea,
            out float above)
        {
            above = 0f;
            var i = row * LakeSiteAxis + column;
            if (!valid[i])
                return false;

            var x = bounds.min.x + (column + 0.5f) * stepX;
            var z = bounds.min.z + (row + 0.5f) * stepZ;
            if (x < minX || x > maxX || z < minZ || z > maxZ)
                return false;

            above = heights[i] - sea;
            return above >= LakeSiteMinLandMeters && above <= LakeSiteMaxLandMeters;
        }

        /// <summary>One sampling pass over the scan grid; all later analysis runs on the array, not the sampler.</summary>
        private static void SampleGrid(
            TerrainGridSampler sampler,
            Bounds bounds,
            float stepX,
            float stepZ,
            float[] heights,
            bool[] valid,
            StringBuilder builder)
        {
            float min = float.MaxValue;
            float max = float.MinValue;
            var below = 0;
            var counted = 0;
            for (var r = 0; r < LakeSiteAxis; r++)
            {
                for (var c = 0; c < LakeSiteAxis; c++)
                {
                    if (sampler.Exhausted)
                        break;
                    var x = bounds.min.x + (c + 0.5f) * stepX;
                    var z = bounds.min.z + (r + 0.5f) * stepZ;
                    if (!sampler.TrySampleHeight(x, z, out var metres))
                        continue;
                    var i = r * LakeSiteAxis + c;
                    heights[i] = metres;
                    valid[i] = true;
                    counted++;
                    if (metres < min) min = metres;
                    if (metres > max) max = metres;
                    if (metres < LakeSeaLevelMeters) below++;
                }
            }

            builder.AppendLine("terrain sampled=" + counted + " minY=" + F(min) + " maxY=" + F(max) +
                               " belowSea=" +
                               (counted > 0
                                   ? (100f * below / counted).ToString("F1", CultureInfo.InvariantCulture)
                                   : "n/a") + "%");
        }

        /// <summary>Height range across a square basin footprint, or -1 when any sample in it is invalid.</summary>
        private static float RingRange(float[] heights, bool[] valid, int row, int column, int radius)
        {
            var min = float.MaxValue;
            var max = float.MinValue;
            for (var r = row - radius; r <= row + radius; r++)
            {
                for (var c = column - radius; c <= column + radius; c++)
                {
                    var i = r * LakeSiteAxis + c;
                    if (!valid[i])
                        return -1f;
                    if (heights[i] < min) min = heights[i];
                    if (heights[i] > max) max = heights[i];
                }
            }

            return max - min;
        }

        /// <summary>Slope of the central sample against its four neighbours, in degrees. Informational only.</summary>
        private static float LocalSlopeDegrees(
            float[] heights, bool[] valid, int row, int column, float stepX, float stepZ)
        {
            var centre = heights[row * LakeSiteAxis + column];
            var steepest = 0f;
            steepest = Mathf.Max(steepest, SlopeTo(heights, valid, row, column + 1, centre, stepX));
            steepest = Mathf.Max(steepest, SlopeTo(heights, valid, row, column - 1, centre, stepX));
            steepest = Mathf.Max(steepest, SlopeTo(heights, valid, row + 1, column, centre, stepZ));
            steepest = Mathf.Max(steepest, SlopeTo(heights, valid, row - 1, column, centre, stepZ));
            return steepest;
        }

        private static float SlopeTo(
            float[] heights, bool[] valid, int row, int column, float centre, float distance)
        {
            if (row < 0 || column < 0 || row >= LakeSiteAxis || column >= LakeSiteAxis)
                return 0f;
            var i = row * LakeSiteAxis + column;
            if (!valid[i] || distance <= 0.001f)
                return 0f;
            return Mathf.Atan(Mathf.Abs(heights[i] - centre) / distance) * Mathf.Rad2Deg;
        }

        /// <summary>
        ///     The recommended basin: centre, the ring's own ground band, the surface level it implies, and the straight
        ///     bearing to the nearest sampled sea cell - the direction an authored river has to run.
        /// </summary>
        private static void AppendRecommendation(
            StringBuilder builder,
            float[] heights,
            bool[] valid,
            Bounds bounds,
            float stepX,
            float stepZ,
            int bestIndex,
            int radius,
            float sea)
        {
            var row = bestIndex / LakeSiteAxis;
            var column = bestIndex % LakeSiteAxis;
            var siteX = bounds.min.x + (column + 0.5f) * stepX;
            var siteZ = bounds.min.z + (row + 0.5f) * stepZ;
            RingBand(heights, valid, row, column, radius, out var ringMin, out var ringMax, out var ringSamples);

            var slope = LocalSlopeDegrees(heights, valid, row, column, stepX, stepZ);
            FindNearestSea(heights, valid, bounds, stepX, stepZ, sea, row, column,
                out var seaX, out var seaZ, out var seaDistance);
            var bearing = Mathf.Atan2(seaZ - siteZ, seaX - siteX) * Mathf.Rad2Deg;

            builder.AppendLine();
            builder.AppendLine("RECOMMENDED LAKE SITE");
            builder.AppendLine("  centreXZ = " + F(siteX) + ", " + F(siteZ));
            builder.AppendLine("  groundY = " + F(heights[bestIndex]) + "m  localSlope = " + F(slope) + "deg");
            builder.AppendLine("  ringHalfExtent = " + F(LakeRingHalfExtentMeters) + "m  ringGround=" + F(ringMin) +
                               ".." + F(ringMax) + "m (range " + F(ringMax - ringMin) + "m over " +
                               ringSamples + " samples)");
            builder.AppendLine("  suggestedSurfaceY = " + F(ringMin) + "m (the lowest shore, so the basin holds it)");
            builder.AppendLine("  suggestedRingHalfExtent = " + F(Mathf.Min(400f, LakeRingHalfExtentMeters)) + "m");
            builder.AppendLine("  nearestSea = " + F(seaX) + ", " + F(seaZ) + " at " + F(seaDistance) +
                               "m, bearing " + F(bearing) + "deg");
        }

        /// <summary>Min, max and count of samples across a basin footprint.</summary>
        private static void RingBand(
            float[] heights, bool[] valid, int row, int column, int radius,
            out float min, out float max, out int samples)
        {
            min = float.MaxValue;
            max = float.MinValue;
            samples = 0;
            for (var r = row - radius; r <= row + radius; r++)
            {
                for (var c = column - radius; c <= column + radius; c++)
                {
                    if (r < 0 || c < 0 || r >= LakeSiteAxis || c >= LakeSiteAxis)
                        continue;
                    var i = r * LakeSiteAxis + c;
                    if (!valid[i])
                        continue;
                    samples++;
                    if (heights[i] < min) min = heights[i];
                    if (heights[i] > max) max = heights[i];
                }
            }

            if (samples > 0)
                return;
            min = 0f;
            max = 0f;
        }

        /// <summary>Nearest sampled cell at or below sea level, as a straight-line stand-in for the coast.</summary>
        private static void FindNearestSea(
            float[] heights,
            bool[] valid,
            Bounds bounds,
            float stepX,
            float stepZ,
            float sea,
            int fromRow,
            int fromColumn,
            out float seaX,
            out float seaZ,
            out float distance)
        {
            seaX = 0f;
            seaZ = 0f;
            distance = -1f;
            var bestSq = float.MaxValue;
            for (var r = 0; r < LakeSiteAxis; r++)
            {
                for (var c = 0; c < LakeSiteAxis; c++)
                {
                    var i = r * LakeSiteAxis + c;
                    if (!valid[i] || heights[i] > sea)
                        continue;
                    var dr = r - fromRow;
                    var dc = c - fromColumn;
                    var sq = (float)(dr * dr + dc * dc);
                    if (sq >= bestSq)
                        continue;
                    bestSq = sq;
                    seaX = bounds.min.x + (c + 0.5f) * stepX;
                    seaZ = bounds.min.z + (r + 0.5f) * stepZ;
                }
            }

            if (bestSq < float.MaxValue)
                distance = Mathf.Sqrt(bestSq) * Mathf.Max(stepX, stepZ);
        }

        /// <summary>The flattest few alternatives, so a site can be judged against the real spread.</summary>
        private static void AppendCandidates(
            StringBuilder builder,
            float[] heights,
            bool[] valid,
            Bounds bounds,
            float stepX,
            float stepZ,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            float sea,
            int radius)
        {
            builder.AppendLine();
            builder.AppendLine("flattest candidate basins (land " + F(LakeSiteMinLandMeters) + ".." +
                               F(LakeSiteMaxLandMeters) + "m, ring range " + F(LakeSiteMinRingRangeMeters) + ".." +
                               F(LakeSiteMaxRingRangeMeters) + "m):");
            // Copy, because exclusion below rewrites heights and the caller's array is the analysis source.
            var scratch = (float[])heights.Clone();
            var reported = 0;
            for (var pass = 0; pass < 8; pass++)
            {
                var bestIndex = -1;
                var bestRange = float.MaxValue;
                var bestAbove = float.MaxValue;
                for (var r = radius; r < LakeSiteAxis - radius; r++)
                {
                    for (var c = radius; c < LakeSiteAxis - radius; c++)
                    {
                        if (!IsCandidate(scratch, valid, bounds, stepX, stepZ, r, c, minX, maxX, minZ, maxZ, sea,
                                out var above))
                            continue;
                        var range = RingRange(scratch, valid, r, c, radius);
                        if (range < LakeSiteMinRingRangeMeters || range > LakeSiteMaxRingRangeMeters)
                            continue;
                        if (range > bestRange || (Mathf.Approximately(range, bestRange) && above >= bestAbove))
                            continue;
                        bestRange = range;
                        bestAbove = above;
                        bestIndex = r * LakeSiteAxis + c;
                    }
                }

                if (bestIndex < 0)
                    break;
                var row = bestIndex / LakeSiteAxis;
                var column = bestIndex % LakeSiteAxis;
                FindNearestSea(scratch, valid, bounds, stepX, stepZ, sea, row, column,
                    out _, out _, out var candidateSeaDistance);
                builder.AppendLine("  " + F(bounds.min.x + (column + 0.5f) * stepX) + ", " +
                                   F(bounds.min.z + (row + 0.5f) * stepZ) +
                                   "  groundY=" + F(scratch[bestIndex]) + "m  ringRange=" + F(bestRange) +
                                   "m  sea=" + F(candidateSeaDistance) + "m");
                scratch[bestIndex] = float.MaxValue;
                reported++;
            }

            if (reported == 0)
                builder.AppendLine("  (none)");
        }

        private static string F(float value) => value.ToString("F1", CultureInfo.InvariantCulture);
    }
}
#endif
