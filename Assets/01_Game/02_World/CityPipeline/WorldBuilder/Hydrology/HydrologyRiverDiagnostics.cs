using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Compact snapshot of the solved river network, published for the editor diagnostics file.
    ///     <para>
    ///     WHY: rivers on this project live or die by TWO authored gates that are invisible in the built world -
    ///     the trace/impose ceiling (<c>SeaLevelWorldY + MaxRiverLandElevationAboveSeaMeters</c>, which
    ///     <c>RiverNetworkBuilder.IsValidUpstreamCandidate</c> uses to reject any uphill candidate outright) and
    ///     the visible-branch caps. Without a snapshot there is no way to tell "the network is capped" from
    ///     "the terrain has no valleys", and the built world shows only the carved result, never the plan that
    ///     was rejected. The reach and elevation numbers below are what make that distinction.
    ///     </para>
    /// </summary>
    public static class HydrologyRiverDiagnostics
    {
        /// <summary>Land elevation bands reported relative to sea level (metres); the last is open-ended.</summary>
        private static readonly float[] LandBands = { 0f, 30f, 120f, 300f, 600f, 1000f };

        private static string _report = "river diagnostics: not captured";

        /// <summary>
        ///     River/lake counts recorded at each funnel step of the hydrology solve.
        ///     <para>
        ///     The network builder's selection reads flow accumulation and trace length, none of which depends on
        ///     a river's WIDTH - so when a width change appears to delete rivers, the drop has to be attributable
        ///     to a specific step rather than assumed. This records the count after each one.
        ///     </para>
        /// </summary>
        private static readonly List<string> Stages = new List<string>(12);

        /// <summary>Clears the funnel trace. Call once at the start of a solve.</summary>
        public static void ResetStages() => Stages.Clear();

        /// <summary>Records one funnel step.</summary>
        public static void NoteStage(string stage, int rivers, int lakes) =>
            Stages.Add(stage + "=" + rivers + "r/" + lakes + "l");

        /// <summary>Elevation ceiling the trace and the carve both use: sea + authored allowance.</summary>
        private static float CeilingMeters(HydrologyProfile profile) =>
            profile == null ? 0f : profile.MaxRiverLandElevationAboveSeaMeters;

        /// <summary>Records one snapshot. Call at the end of the hydrology solve, on the main thread.</summary>
        public static void Capture(HydrologyPlan plan, LandformField field, HydrologyProfile profile)
        {
            if (plan == null || field == null)
            {
                _report = "river diagnostics: no plan";
                return;
            }

            var builder = new StringBuilder();
            var ceiling = CeilingMeters(profile);
            var seaLevel = profile?.SeaLevelWorldY ?? 0f;
            var rivers = plan.Rivers;
            var bounds = new Rect(
                field.OriginXZ.x,
                field.OriginXZ.y,
                field.Width * field.CellSize,
                field.Height * field.CellSize);

            builder.AppendLine("ceiling=" + ceiling.ToString("F0", CultureInfo.InvariantCulture) +
                               "m above sea (trace AND carve); land bands are metres above sea");
            if (Stages.Count > 0)
                builder.AppendLine("funnel: " + string.Join("  ", Stages));
            AppendRivers(builder, rivers, field, bounds, ceiling, profile);
            AppendLandBands(builder, plan, field, seaLevel, ceiling);
            _report = builder.ToString();
        }

        /// <summary>The snapshot as text, for the loop status file.</summary>
        public static string Describe() => _report;

        private static void AppendRivers(
            StringBuilder builder,
            RiverPolyline[] rivers,
            LandformField field,
            Rect bounds,
            float ceiling,
            HydrologyProfile profile)
        {
            if (rivers == null || rivers.Length == 0)
            {
                builder.AppendLine("rivers=0  (the network is EMPTY - no reach was accepted)");
                return;
            }

            var mainStems = 0;
            var tributaries = 0;
            var withMouth = 0;
            var totalLength = 0f;
            var highest = float.NegativeInfinity;
            var deepestInland = 0f;
            for (var i = 0; i < rivers.Length; i++)
            {
                var river = rivers[i];
                if (river?.PointsXZ == null || river.PointsXZ.Length < 2)
                    continue;
                if (river.Kind == RiverKind.MainStem)
                    mainStems++;
                else
                    tributaries++;
                if (river.HasOceanMouth)
                    withMouth++;

                for (var p = 0; p < river.PointsXZ.Length; p++)
                {
                    var point = river.PointsXZ[p];
                    var height = LandformFieldSampling.SampleBilinear(field, point.x, point.y);
                    if (!float.IsNaN(height) && height > highest)
                        highest = height;

                    WorldMapBoundaryUtility.TryGetNearestEdgeSide(point.x, point.y, bounds, out _, out var edge);
                    if (edge > deepestInland)
                        deepestInland = edge;
                }

                totalLength += RiverLength(river.PointsXZ);
            }

            var highestValue = float.IsNegativeInfinity(highest) ? 0f : highest;
            builder.AppendLine(
                "rivers=" + rivers.Length + " (mainStem=" + mainStems + " tributary=" + tributaries +
                " oceanMouth=" + withMouth + ")  totalLength=" +
                totalLength.ToString("F0", CultureInfo.InvariantCulture) + "m");
            AppendWidths(builder, rivers, profile);
            builder.AppendLine(
                "  highestRiverPoint=" + highestValue.ToString("F0", CultureInfo.InvariantCulture) +
                "m above sea vs ceiling=" + ceiling.ToString("F0", CultureInfo.InvariantCulture) +
                "m   deepestInlandReach=" + deepestInland.ToString("F0", CultureInfo.InvariantCulture) +
                "m from the nearest map edge");
            builder.AppendLine("  VERDICT: " + DescribeCeilingVerdict(highestValue, ceiling));
        }

        /// <summary>
        ///     Says which of the two possible limits stopped the network. A river that reaches the ceiling was
        ///     cut off by the authored gate; one that ends well below it was limited by terrain or flow, and
        ///     raising the ceiling would change nothing.
        /// </summary>
        /// <summary>
        ///     Wet water width against the width of the trench carved around it.
        ///     <para>
        ///     This is the ratio that decides whether a river READS as a river. The water is
        ///     <c>WidthMeters</c> across, but the carve and the classification span
        ///     <c>WidthMeters + 2*(shoulder + shoreBlend)</c>. Water far narrower than its own trench looks
        ///     like an empty ditch with a thread of water in it, and at map scale a 4 m channel on a 12 km
        ///     world is sub-pixel however correct the geometry is.
        ///     </para>
        /// </summary>
        private static void AppendWidths(StringBuilder builder, RiverPolyline[] rivers, HydrologyProfile profile)
        {
            var min = float.MaxValue;
            var max = float.MinValue;
            var sum = 0f;
            var count = 0;
            for (var r = 0; r < rivers.Length; r++)
            {
                var widths = rivers[r]?.WidthMeters;
                if (widths == null)
                    continue;
                for (var i = 0; i < widths.Length; i++)
                {
                    var w = widths[i];
                    if (w < min) min = w;
                    if (w > max) max = w;
                    sum += w;
                    count++;
                }
            }

            if (count == 0)
                return;

            var mean = sum / count;
            var swath = profile == null
                ? 0f
                : 2f * (profile.CarveShoulderWidthMeters + profile.ShoreBlendWidthMeters);
            builder.AppendLine(
                "  waterWidth min=" + min.ToString("F1", CultureInfo.InvariantCulture) +
                " mean=" + mean.ToString("F1", CultureInfo.InvariantCulture) +
                " max=" + max.ToString("F1", CultureInfo.InvariantCulture) + "m" +
                "   trenchExtra=" + swath.ToString("F0", CultureInfo.InvariantCulture) +
                "m across   trench/water(mean)=" +
                (swath <= 0f ? 0f : (mean + swath) / Mathf.Max(0.1f, mean))
                    .ToString("F1", CultureInfo.InvariantCulture) + "x");
        }

        private static string DescribeCeilingVerdict(float highestRiverPoint, float ceiling)
        {
            // Within one landform cell (16 m) of the ceiling counts as "reached it".
            if (highestRiverPoint >= ceiling - 16f)
            {
                return "the trace reached the CEILING - the authored " +
                       ceiling.ToString("F0", CultureInfo.InvariantCulture) +
                       "m gate is what ended the network. Raising it is the lever.";
            }

            return "the trace ended " +
                   (ceiling - highestRiverPoint).ToString("F0", CultureInfo.InvariantCulture) +
                   "m BELOW the ceiling - the drainage itself ended it, so raising the ceiling alone " +
                   "would change nothing. The live levers are the branch and tributary caps " +
                   "(maxVisibleRivers, maxTributariesPerSystem) and the tributary length and flow " +
                   "minimums.";
        }

        private static void AppendLandBands(
            StringBuilder builder,
            HydrologyPlan plan,
            LandformField field,
            float seaLevel,
            float ceiling)
        {
            var heights = field.WorldHeights;
            if (heights == null || heights.Length == 0)
                return;

            var counts = new int[LandBands.Length];
            var land = 0;
            var aboveCeiling = 0;
            var riverCells = 0;
            var riverCellsAboveCeiling = 0;
            var waterClass = plan.WaterClass;
            var limit = Mathf.Min(heights.Length, waterClass?.Length ?? 0);
            for (var i = 0; i < heights.Length; i++)
            {
                var aboveSea = heights[i] - seaLevel;
                if (aboveSea <= 0f)
                    continue;

                land++;
                if (aboveSea > ceiling)
                    aboveCeiling++;
                counts[BandIndex(aboveSea)]++;

                if (i < limit && waterClass[i] == WorldWaterClass.River)
                {
                    riverCells++;
                    if (aboveSea > ceiling)
                        riverCellsAboveCeiling++;
                }
            }

            if (land == 0)
                return;

            var parts = new List<string>(LandBands.Length);
            for (var b = 0; b < LandBands.Length; b++)
            {
                var label = b == LandBands.Length - 1
                    ? ">= " + LandBands[b].ToString("F0", CultureInfo.InvariantCulture)
                    : LandBands[b].ToString("F0", CultureInfo.InvariantCulture) + "-" +
                      LandBands[b + 1].ToString("F0", CultureInfo.InvariantCulture) + "m";
                parts.Add(label + "=" + (100f * counts[b] / land).ToString("F1", CultureInfo.InvariantCulture) + "%");
            }

            builder.AppendLine("landElevationBands: " + string.Join("  ", parts));
            builder.AppendLine(
                "landAboveCeiling=" + (100f * aboveCeiling / land).ToString("F1", CultureInfo.InvariantCulture) +
                "% of land   riverCells=" + riverCells +
                " riverCellsAboveCeiling=" + riverCellsAboveCeiling);
            if (riverCellsAboveCeiling > 0)
            {
                builder.AppendLine(
                    "  WARNING: " + riverCellsAboveCeiling +
                    " river cells are classified as water ABOVE the carve ceiling, where the carver refuses to " +
                    "dig. Those render as flat water planes over undug ground.");
            }
        }

        private static int BandIndex(float aboveSea)
        {
            for (var b = LandBands.Length - 1; b >= 0; b--)
            {
                if (aboveSea >= LandBands[b])
                    return b;
            }

            return 0;
        }

        private static float RiverLength(Vector2[] points)
        {
            var length = 0f;
            for (var p = 1; p < points.Length; p++)
                length += Vector2.Distance(points[p - 1], points[p]);
            return length;
        }
    }
}
