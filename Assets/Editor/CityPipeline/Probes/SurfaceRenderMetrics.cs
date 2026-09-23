#if UNITY_EDITOR
// SurfaceRenderMetrics.cs
// Pixel math for the surface-render probe: luma statistics, and a REGION-BOUNDARY measure.
//
// WHY A SEPARATE MEASURE. The probe's whole-frame statistics (meanAbsLumaDelta, hard adjacent pairs)
// turned out to be a poor proxy for the thing under investigation. They count per-pixel variance, so a
// hard region boundary - a large-scale edge along a contour - is indistinguishable from scattered specks,
// terrain normals or lighting detail. That is measurable: the same-family cap (P4) moved the hard-pair
// count by 258% while the picture looked unchanged, which means the number and the question had come
// apart.
//
// So this measures the transition itself. Scan lines are walked and a MULTI-SCALE STEP is taken at each
// point: d(w) = smoothed[i+w] - smoothed[i-w]. A hard edge reaches its full step within a couple of
// pixels; a soft blend needs tens. The width is the smallest w at which |d| reaches 80% of the step, so
// the output is a WIDTH IN METRES rather than a variance - the same unit the alphamap transition probe
// reports, which makes the two directly comparable.

using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Whole-frame luma statistics for one render.</summary>
    internal readonly struct LumaStats
    {
        public readonly double Mean;
        public readonly double StdDev;
        public readonly double MeanAdjacentDelta;
        public readonly double HardPercent;
        public readonly double SeverePercent;
        public readonly int Pale140;
        public readonly int Pale170;

        public LumaStats(
            double mean, double stdDev, double meanAdjacentDelta,
            double hardPercent, double severePercent, int pale140, int pale170)
        {
            Mean = mean;
            StdDev = stdDev;
            MeanAdjacentDelta = meanAdjacentDelta;
            HardPercent = hardPercent;
            SeverePercent = severePercent;
            Pale140 = pale140;
            Pale170 = pale170;
        }
    }

    /// <summary>Region-boundary measurements across a frame's scan lines.</summary>
    internal readonly struct BoundaryStats
    {
        public readonly int Count;
        public readonly double MeanStepLuma;
        public readonly double MeanWidthPixels;
        public readonly double NarrowPercent;

        /// <summary>Buckets: &lt;=1, 2-3, 4-7, 8-15, 16-31, &gt;=32 pixels.</summary>
        public readonly int[] WidthBuckets;

        public BoundaryStats(
            int count, double meanStepLuma, double meanWidthPixels, double narrowPercent, int[] widthBuckets)
        {
            Count = count;
            MeanStepLuma = meanStepLuma;
            MeanWidthPixels = meanWidthPixels;
            NarrowPercent = narrowPercent;
            WidthBuckets = widthBuckets;
        }

        public bool HasBoundaries => Count > 0;
    }

    internal static class SurfaceRenderMetrics
    {
        private const int HardEdgeDelta = 25;
        private const int PaleThreshold = 140;
        private const int VeryPaleThreshold = 170;

        /// <summary>Smallest local step that counts as a region boundary rather than texture detail.</summary>
        private const double MinStepLuma = 6d;

        /// <summary>Suppression window: one accepted boundary per crossing, not one per pixel along it.</summary>
        private const int SuppressRadius = 3;

        private static readonly int[] Wand = { 1, 2, 4, 8, 16, 32 };

        public static double[] LumaField(Color32[] pixels)
        {
            var field = new double[pixels.Length];
            for (var i = 0; i < pixels.Length; i++)
                field[i] = pixels[i].r * 0.299d + pixels[i].g * 0.587d + pixels[i].b * 0.114d;
            return field;
        }

        public static LumaStats Analyse(double[] luma)
        {
            var count = Mathf.Max(1, luma.Length);
            double sum = 0d, sumSquares = 0d;
            var pale140 = 0;
            var pale170 = 0;
            for (var i = 0; i < luma.Length; i++)
            {
                var v = luma[i];
                sum += v;
                sumSquares += v * v;
                if (v > PaleThreshold) pale140++;
                if (v > VeryPaleThreshold) pale170++;
            }

            var mean = sum / count;
            var variance = System.Math.Max(0d, sumSquares / count - mean * mean);

            // deltas are accumulated by the caller's width so a non-square frame stays correct
            return new LumaStats(mean, System.Math.Sqrt(variance), 0d, 0d, 0d, pale140, pale170);
        }

        /// <summary>Adjacent-pixel deltas along each row; separates the frame statistics from the geometry.</summary>
        public static void AccumulateDeltas(
            double[] luma, int width, int height,
            out double meanDelta, out double hardPercent, out double severePercent)
        {
            double sum = 0d;
            var hard = 0;
            var severe = 0;
            var pairs = 0;
            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var x = 1; x < width; x++)
                {
                    var delta = luma[row + x] - luma[row + x - 1];
                    if (delta < 0d) delta = -delta;
                    sum += delta;
                    pairs++;
                    if (delta >= HardEdgeDelta) hard++;
                    if (delta >= 40d) severe++;
                }
            }

            meanDelta = pairs > 0 ? sum / pairs : 0d;
            hardPercent = pairs > 0 ? 100d * hard / pairs : 0d;
            severePercent = pairs > 0 ? 100d * severe / pairs : 0d;
        }

        /// <summary>
        ///     Region-boundary widths in pixels, measured on a lightly smoothed field so single-pixel texture
        ///     noise cannot register as a boundary. Every accepted crossing is one sample.
        /// </summary>
        public static BoundaryStats AnalyseBoundaries(double[] luma, int width, int height, int scanStride)
        {
            var smoothed = BoxBlur(luma, width, height, radius: 2);
            var buckets = new int[Wand.Length + 1];
            double stepSum = 0d;
            double widthSum = 0d;
            var count = 0;
            var narrow = 0;

            var stride = Mathf.Max(1, scanStride);
            for (var y = 1; y < height - 1; y += stride)
            {
                var row = y * width;
                for (var x = 1 + Wand[Wand.Length - 1]; x < width - 1 - Wand[Wand.Length - 1]; x++)
                {
                    // one sample per crossing: the point must be a local gradient maximum
                    var here = System.Math.Abs(smoothed[row + x + 1] - smoothed[row + x - 1]);
                    if (here < MinStepLuma) continue;
                    if (!IsLocalMaximum(smoothed, width, row, x, here)) continue;

                    var step = smoothed[row + x + Wand[Wand.Length - 1]] - smoothed[row + x - Wand[Wand.Length - 1]];
                    var magnitude = System.Math.Abs(step);
                    if (magnitude < MinStepLuma) continue;

                    var widthPixels = MeasureWidth(smoothed, row, x, step, magnitude);
                    if (widthPixels <= 0) continue;

                    count++;
                    stepSum += magnitude;
                    widthSum += widthPixels;
                    if (widthPixels <= 3) narrow++;
                    buckets[BucketOf(widthPixels)]++;
                }
            }

            return new BoundaryStats(
                count,
                count > 0 ? stepSum / count : 0d,
                count > 0 ? widthSum / count : 0d,
                count > 0 ? 100d * narrow / count : 0d,
                buckets);
        }

        /// <summary>Width = the smallest window at which the step reaches 80% of its full value, x2 for a full span.</summary>
        private static int MeasureWidth(double[] smoothed, int row, int x, double step, double magnitude)
        {
            var sign = step > 0d ? 1d : -1d;
            for (var w = 0; w < Wand.Length; w++)
            {
                var half = Wand[w];
                var value = (smoothed[row + x + half] - smoothed[row + x - half]) * sign;
                if (value >= magnitude * 0.8d)
                    return half * 2;
            }

            return 0;
        }

        private static int BucketOf(int widthPixels)
        {
            for (var i = 0; i < Wand.Length; i++)
            {
                if (widthPixels <= Wand[i] * 2)
                    return i;
            }

            return Wand.Length;
        }

        private static bool IsLocalMaximum(double[] smoothed, int width, int row, int x, double here)
        {
            for (var d = 1; d <= SuppressRadius; d++)
            {
                if (x - 1 - d < 0 || x + 1 + d >= width) break;
                var left = System.Math.Abs(smoothed[row + x - 1 - d] - smoothed[row + x - 1 - d - 1]);
                var right = System.Math.Abs(smoothed[row + x + 1 + d] - smoothed[row + x + 1 + d - 1]);
                if (left > here || right > here) return false;
            }

            return true;
        }

        private static double[] BoxBlur(double[] source, int width, int height, int radius)
        {
            var horizontal = new double[source.Length];
            for (var y = 0; y < height; y++)
            {
                var row = y * width;
                for (var x = 0; x < width; x++)
                {
                    double sum = 0d;
                    var n = 0;
                    for (var k = -radius; k <= radius; k++)
                    {
                        var sx = x + k;
                        if (sx < 0 || sx >= width) continue;
                        sum += source[row + sx];
                        n++;
                    }

                    horizontal[row + x] = sum / n;
                }
            }

            var vertical = new double[source.Length];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    double sum = 0d;
                    var n = 0;
                    for (var k = -radius; k <= radius; k++)
                    {
                        var sy = y + k;
                        if (sy < 0 || sy >= height) continue;
                        sum += horizontal[sy * width + x];
                        n++;
                    }

                    vertical[y * width + x] = sum / n;
                }
            }

            return vertical;
        }

        public static string DescribeWidthBuckets(BoundaryStats stats, float metresPerPixel)
        {
            var labels = new[] { "<=2px", "3-4px", "5-8px", "9-16px", "17-32px", "33-64px", ">64px" };
            var builder = new System.Text.StringBuilder();
            for (var i = 0; i < stats.WidthBuckets.Length; i++)
            {
                if (stats.WidthBuckets[i] == 0) continue;
                var mid = i < Wand.Length ? Wand[i] * 2 : Wand[Wand.Length - 1] * 4;
                builder.Append("  " + labels[Mathf.Min(i, labels.Length - 1)] + " (" +
                               (mid * metresPerPixel).ToString("F1") + "m) = " + stats.WidthBuckets[i] + "\n");
            }

            return builder.Length == 0 ? "  (none)\n" : builder.ToString();
        }

        /// <summary>Sorted percentile-free summary line for a per-tile sweep row.</summary>
        public static string Row(
            string tile, LumaStats luma, BoundaryStats boundaries, float metresPerPixel,
            double meanPartialLayers, double meanSameFamilyPartial, double shareTwoPlus)
        {
            var meanWidthMetres = boundaries.MeanWidthPixels * metresPerPixel;
            return tile.PadRight(14) +
                   " meanLuma=" + luma.Mean.ToString("F1").PadLeft(6) +
                   " hard%=" + luma.HardPercent.ToString("F3").PadLeft(7) +
                   " boundaries=" + boundaries.Count.ToString().PadLeft(5) +
                   " meanWid=" + meanWidthMetres.ToString("F2").PadLeft(6) + "m" +
                   " narrow%=" + boundaries.NarrowPercent.ToString("F1").PadLeft(5) +
                   " stepLuma=" + boundaries.MeanStepLuma.ToString("F1").PadLeft(5) +
                   " | partial=" + meanPartialLayers.ToString("F2").PadLeft(5) +
                   " sameFam=" + meanSameFamilyPartial.ToString("F2").PadLeft(5) +
                   " 2+fam%=" + shareTwoPlus.ToString("F1").PadLeft(5);
        }
    }
}
#endif
