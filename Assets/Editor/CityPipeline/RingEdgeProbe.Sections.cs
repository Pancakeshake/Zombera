#if UNITY_EDITOR
// RingEdgeProbe.Sections.cs
// Cross-sections, edge profiles and band queries for RingEdgeProbe. A second partial because the
// measurement half alone would still exceed the project's 500-line file limit.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    public static partial class RingEdgeProbe
    {
        private static void AppendRoadProfile(StringBuilder sb, UnityEngine.SceneManagement.Scene scene,
            IReadOnlyList<RoadPolyline> roads, string label, Vector2 from, Vector2 to)
        {
            var along = (to - from).normalized;
            var side = new Vector2(-along.y, along.x);
            var length = Vector2.Distance(from, to);

            sb.AppendLine("ROAD PROFILE " + label);
            sb.AppendLine("   station   leftSide   rightSide   (nearest band vertex on each side)");

            const int samples = 10;
            for (var s = 0; s <= samples; s++)
            {
                var t = s / (float)samples;
                var at = Vector2.Lerp(from, to, t);
                var left = NearestBandOffset(scene, at, side);
                var right = NearestBandOffset(scene, at, -side);
                sb.AppendLine("   " + (t * length).ToString("F1", CultureInfo.InvariantCulture).PadLeft(8) + "   " +
                              (left < 0f ? "      -" : left.ToString("F3", CultureInfo.InvariantCulture).PadLeft(7)) +
                              "   " +
                              (right < 0f ? "      -" : right.ToString("F3", CultureInfo.InvariantCulture).PadLeft(7)));
            }

            sb.AppendLine("   (band edges sit at 5.0 from this centreline if it forms one; a road only");
            sb.AppendLine("    CHAMFERING the corner will have the block band further off than that)");
            sb.AppendLine();
        }

        /// <summary>Distance to the nearest band vertex on one side of a point, or -1 when there is none.</summary>
        private static float NearestBandOffset(UnityEngine.SceneManagement.Scene scene, Vector2 at,
            Vector2 direction)
        {
            var band = CollectBandNear(scene, at, 30f);
            var best = float.MaxValue;
            for (var i = 0; i < band.Count; i++)
            {
                var offset = Vector2.Dot(band[i] - at, direction);
                if (offset <= 0.01f)
                    continue;
                if (offset < best)
                    best = offset;
            }

            return best < float.MaxValue ? best : -1f;
        }

        /// <summary>
        ///     A true cross-section: sweeps a narrow corridor outwards from a point on a road centreline
        ///     along one axis and reports how many band vertices sit in each 25 cm slice.
        /// </summary>
        /// <remarks>
        ///     A nearest-vertex query cannot do this job. Both a band on the block side and a band across a
        ///     neighbouring road lie within a few metres of the sample point, so "distance to nearest" reports
        ///     whichever happens to be closer and hides which SIDE it is on - which is exactly the distinction
        ///     that decides whether the band is on the road or in the block.
        /// </remarks>
        private static void AppendCrossSection(StringBuilder sb, UnityEngine.SceneManagement.Scene scene,
            string label, Vector2 origin, Vector2 axis, float halfWidth = 1.5f)
        {
            var perpendicular = new Vector2(-axis.y, axis.x);
            sb.AppendLine("CROSS-SECTION " + label);
            sb.AppendLine("  signed offset along (" + F(axis.x) + ", " + F(axis.y) + ") from (" +
                          F(origin.x) + ", " + F(origin.y) + "); corridor half-width " + F(halfWidth) + " m");

            var band = CollectBandNear(scene, origin, 40f);
            var buckets = new SortedDictionary<int, int>();
            for (var i = 0; i < band.Count; i++)
            {
                // Only count vertices inside the narrow corridor, so the reading is a real slice.
                if (Mathf.Abs(Vector2.Dot(band[i] - origin, perpendicular)) > halfWidth)
                    continue;

                var along = Vector2.Dot(band[i] - origin, axis);
                var bucket = Mathf.FloorToInt(along * 4f);
                buckets.TryGetValue(bucket, out var count);
                buckets[bucket] = count + 1;
            }

            if (buckets.Count == 0)
            {
                sb.AppendLine("  (no band vertices in this corridor)");
                sb.AppendLine();
                return;
            }

            foreach (var pair in buckets)
            {
                var offset = pair.Key * 0.25f;
                var bar = new string('#', Mathf.Clamp(pair.Value / 2, 1, 60));
                sb.AppendLine("  " + offset.ToString("F2", CultureInfo.InvariantCulture).PadLeft(8) + " m " +
                              pair.Value.ToString(CultureInfo.InvariantCulture).PadLeft(6) + "   " + bar);
            }

            sb.AppendLine();
        }

        /// <summary>
        ///     Samples the band's edges at intervals along a long straight road run and reports the distance
        ///     from the centreline to the nearest band vertex on the block side and on the carriageway side.
        ///     This is the measurement that compares a TOP edge against a BOTTOM one directly: if the two
        ///     report different numbers, the difference is in the band, and if they agree, it is not.
        /// </summary>
        private static void AppendEdgeProfile(StringBuilder sb, UnityEngine.SceneManagement.Scene scene,
            string label, Vector2 from, Vector2 to, Vector2 toBlock)
        {
            sb.AppendLine(label);
            sb.AppendLine("   station   onBlockSide  onRoadSide");

            const int samples = 9;
            for (var s = 0; s <= samples; s++)
            {
                var t = s / (float)samples;
                var at = Vector2.Lerp(from, to, t);

                var blockSide = NearestBandDistance(scene, at, toBlock);
                var roadSide = NearestBandDistance(scene, at, -toBlock);
                sb.AppendLine("   " + F(Vector2.Distance(from, at)).PadLeft(8) + "   " +
                              (blockSide < 0f ? "     -" : F(blockSide).PadLeft(9)) + "   " +
                              (roadSide < 0f ? "     -" : F(roadSide).PadLeft(9)));
            }

            sb.AppendLine("   (expect 5.0 on the road side = the carriageway edge, and 7.4 on the block side)");
            sb.AppendLine();
        }

        /// <summary>
        ///     Distance from a point to the nearest band vertex in the given half-plane, or -1 when the band
        ///     has no vertex on that side at all.
        /// </summary>
        private static float NearestBandDistance(UnityEngine.SceneManagement.Scene scene, Vector2 at,
            Vector2 direction)
        {
            var band = CollectBandNear(scene, at, 14f);
            var best = float.MaxValue;
            for (var i = 0; i < band.Count; i++)
            {
                var offset = Vector2.Dot(band[i] - at, direction);
                if (offset <= 0.01f)
                    continue;
                if (offset < best)
                    best = offset;
            }

            return best < float.MaxValue ? best : -1f;
        }

        /// <summary>
        ///     For one slice position, reports the nearest band vertex in each of the four axis directions,
        ///     which is what tells an offset apart from a width error: an offset moves BOTH edges the same
        ///     way, a width error moves them apart.
        /// </summary>
        private static void AppendSection(StringBuilder sb, UnityEngine.SceneManagement.Scene scene,
            IReadOnlyList<RoadPolyline> roads, string label, Vector2 at)
        {
            sb.AppendLine(label + "  at (" + F(at.x) + ", " + F(at.y) + ")");

            var roadDistance = roads != null ? NearestRoadDistance(at, roads) : float.NaN;
            sb.AppendLine("  distance to nearest road centreline = " + F(roadDistance));

            var band = CollectBandNear(scene, at, 40f);
            if (band.Count == 0)
            {
                sb.AppendLine("  no band vertices within 40 m");
                sb.AppendLine();
                return;
            }

            // Signed offsets along each axis, so "north of the road" and "south of it" are distinguishable.
            ReportSide(sb, band, at, Vector2.up, "north");
            ReportSide(sb, band, at, Vector2.down, "south");
            ReportSide(sb, band, at, Vector2.right, "east");
            ReportSide(sb, band, at, Vector2.left, "west");
            sb.AppendLine();
        }

        private static void ReportSide(StringBuilder sb, List<Vector2> band, Vector2 at, Vector2 direction,
            string name)
        {
            var best = float.MaxValue;
            var bestPoint = Vector2.zero;
            for (var i = 0; i < band.Count; i++)
            {
                var offset = Vector2.Dot(band[i] - at, direction);
                if (offset <= 0.01f)
                    continue;
                if (offset < best)
                {
                    best = offset;
                    bestPoint = band[i];
                }
            }

            if (best == float.MaxValue)
                return;

            sb.AppendLine("  " + name.PadRight(5) + " " + F(best).PadLeft(8) + " m   at (" +
                          F(bestPoint.x) + ", " + F(bestPoint.y) + ")");
        }

        /// <summary>
        ///     Radius histogram of band vertices about a corner's arc centre, split by which 90-degree
        ///     quadrant they sit in. The road's own arc is radius R (28 m) and its edge is R - 5 = 23 m, so a
        ///     correct band shows its two edges at 20.6 and 23.0 in the quadrant the arc occupies. A ramp
        ///     across 5..23 means the band is chamfering the corner instead of following the arc.
        /// </summary>
        private static void AppendCornerRadii(StringBuilder sb, UnityEngine.SceneManagement.Scene scene,
            string label, Vector2 arcCentre)
        {
            sb.AppendLine(label + " corner radii about arc centre (" + F(arcCentre.x) + ", " +
                          F(arcCentre.y) + ")");
            sb.AppendLine("  road arc radius = 28.0, road EDGE = 23.0, lot line = 20.6");

            var band = CollectBandNear(scene, arcCentre, 60f);
            if (band.Count == 0)
            {
                sb.AppendLine("  no band vertices");
                sb.AppendLine();
                return;
            }

            var quadrants = new Dictionary<int, SortedDictionary<int, int>>();
            for (var i = 0; i < band.Count; i++)
            {
                var toPoint = band[i] - arcCentre;
                var radius = toPoint.magnitude;
                if (radius < 15f || radius > 34f)
                    continue;

                var quadrant = Quadrant(toPoint);
                if (!quadrants.TryGetValue(quadrant, out var buckets))
                {
                    buckets = new SortedDictionary<int, int>();
                    quadrants[quadrant] = buckets;
                }

                var bucket = Mathf.FloorToInt(radius);
                buckets.TryGetValue(bucket, out var count);
                buckets[bucket] = count + 1;
            }

            foreach (var pair in quadrants)
            {
                sb.AppendLine("  quadrant " + pair.Key + " (dir " + QuadrantName(pair.Key) + "):");
                foreach (var bucket in pair.Value)
                {
                    var bar = new string('#', Mathf.Clamp(bucket.Value / 8, 1, 50));
                    sb.AppendLine("    " + bucket.Key.ToString(CultureInfo.InvariantCulture).PadLeft(3) +
                                  " m " + bucket.Value.ToString(CultureInfo.InvariantCulture).PadLeft(6) +
                                  "   " + bar);
                }
            }

            sb.AppendLine();
        }

        private static int Quadrant(Vector2 offset)
        {
            if (offset.x >= 0f)
                return offset.y >= 0f ? 1 : 4;
            return offset.y >= 0f ? 2 : 3;
        }

        private static string QuadrantName(int quadrant) => quadrant switch
        {
            1 => "+X +Z",
            2 => "-X +Z",
            3 => "-X -Z",
            _ => "+X -Z"
        };

        /// <summary>
        ///     One line per road polyline: class, width, point count, endpoints, and — decisively — whether
        ///     the path is a straight line or a curve. The two bottom corners show a diagonal chamfer that the
        ///     two top corners do not, and this is the readout that says which polyline draws it and whether
        ///     it is a corner curve or some other road entirely.
        /// </summary>
        public static void AppendRoadShapes(StringBuilder sb, IReadOnlyList<RoadPolyline> roads)
        {
            sb.AppendLine("ROAD POLYLINE SHAPES");
            if (roads == null || roads.Count == 0)
            {
                sb.AppendLine("  (no roads)");
                sb.AppendLine();
                return;
            }

            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                var pts = road?.pointsXZ;
                if (pts == null || pts.Count == 0)
                    continue;

                var straight = IsStraight(pts);
                var length = PolylineLength(pts);
                sb.AppendLine("  road " + road.id.ToString("D2") + " " + road.roadClass.ToString().PadRight(8) +
                              " w=" + F(road.widthMeters).PadLeft(6) +
                              " pts=" + pts.Count.ToString().PadLeft(4) +
                              " len=" + F(length).PadLeft(9) +
                              (straight ? "  STRAIGHT" : "  CURVED  ") +
                              "  from (" + F(pts[0].x) + ", " + F(pts[0].y) + ") to (" +
                              F(pts[pts.Count - 1].x) + ", " + F(pts[pts.Count - 1].y) + ")");
            }

            sb.AppendLine();
        }

        /// <summary>
        ///     True when every interior point lies within a small tolerance of the chord between the ends,
        ///     which is what distinguishes a straight segment (including a 45-degree chamfer) from an arc.
        /// </summary>
        private static bool IsStraight(IReadOnlyList<Vector2> points)
        {
            if (points.Count < 3)
                return true;

            var a = points[0];
            var b = points[points.Count - 1];
            var delta = b - a;
            var length = delta.magnitude;
            if (length < 0.01f)
                return false;

            var direction = delta / length;
            for (var i = 1; i < points.Count - 1; i++)
            {
                var offset = points[i] - a;
                var perpendicular = Mathf.Abs(offset.x * direction.y - offset.y * direction.x);
                if (perpendicular > 0.25f)
                    return false;
            }

            return true;
        }

        private static float PolylineLength(IReadOnlyList<Vector2> points)
        {
            var total = 0f;
            for (var i = 1; i < points.Count; i++)
                total += Vector2.Distance(points[i - 1], points[i]);
            return total;
        }

        /// <summary>
        ///     Fits a circle to each CURVED road polyline and reports its centre and radius, next to the
        ///     straight-line chord between its endpoints.
        /// </summary>
        /// <remarks>
        ///     This is the measurement that shows the four corner curves are NOT the same shape. A fillet of
        ///     radius R between two perpendicular roads cuts the corner with a sagitta of
        ///     <c>R * (sqrt(2) - 1)</c>; a near-straight chamfer has a sagitta near zero. Fitting each corner
        ///     separately, rather than assuming they match, is what separates "one corner is drawn wrong"
        ///     from "the corners are four different shapes".
        /// </remarks>
        public static void AppendCornerCurveFits(StringBuilder sb, IReadOnlyList<RoadPolyline> roads)
        {
            sb.AppendLine("CORNER CURVE FITS (every CURVED arterial polyline)");
            if (roads == null || roads.Count == 0)
            {
                sb.AppendLine("  (no roads)");
                sb.AppendLine();
                return;
            }

            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                var pts = road?.pointsXZ;
                if (pts == null || pts.Count < 5 || road.roadClass != RoadClass.Arterial)
                    continue;
                if (IsStraight(pts))
                    continue;

                var a = pts[0];
                var b = pts[pts.Count - 1];
                var chord = Vector2.Distance(a, b);

                // Sagitta: furthest point from the chord, which sizes the corner cut directly.
                var direction = (b - a) / Mathf.Max(0.001f, chord);
                var sagitta = 0f;
                for (var p = 0; p < pts.Count; p++)
                {
                    var offset = pts[p] - a;
                    sagitta = Mathf.Max(sagitta,
                        Mathf.Abs(offset.x * direction.y - offset.y * direction.x));
                }

                sb.AppendLine("  road " + road.id.ToString("D4") + "  (" + F(a.x) + ", " + F(a.y) + ") -> (" +
                              F(b.x) + ", " + F(b.y) + ")");
                sb.AppendLine("     chord " + F(chord) + "   sagitta " + F(sagitta) +
                              "   (a 28 m fillet gives " + F(28f * (Mathf.Sqrt(2f) - 1f)) + ")");

                if (TryFitCircle(pts, out var centre, out var radius, out var deviation))
                {
                    sb.AppendLine("     fitted centre (" + F(centre.x) + ", " + F(centre.y) + ")  radius " +
                                  F(radius) + "  max deviation " + F(deviation));
                }
                else
                {
                    sb.AppendLine("     (not a circular arc)");
                }
            }

            sb.AppendLine();
        }

        private static bool TryFitCircle(IReadOnlyList<Vector2> points, out Vector2 centre, out float radius,
            out float deviation)
        {
            centre = Vector2.zero;
            radius = 0f;
            deviation = 0f;

            var a = points[0];
            var mid = points[points.Count / 2];
            var b = points[points.Count - 1];

            double ax = a.x, ay = a.y, bx = mid.x, by = mid.y, cx = b.x, cy = b.y;
            var d = 2d * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
            if (Math.Abs(d) < 1e-9)
                return false;

            var ux = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay) +
                      (cx * cx + cy * cy) * (ay - by)) / d;
            var uy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx) +
                      (cx * cx + cy * cy) * (bx - ax)) / d;

            centre = new Vector2((float)ux, (float)uy);
            radius = Vector2.Distance(a, centre);
            if (radius < 0.01f)
                return false;

            var worst = 0f;
            for (var i = 0; i < points.Count; i++)
                worst = Mathf.Max(worst, Mathf.Abs(Vector2.Distance(points[i], centre) - radius));
            deviation = worst;
            return true;
        }

        private static string F(float value) => value.ToString("F3", CultureInfo.InvariantCulture);
    }
}
#endif
