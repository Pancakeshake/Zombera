#if UNITY_EDITOR
// BandSplineFitProbe.Splines.cs
// The hand-drawn half of BandSplineFitProbe: every reference spline a human has drawn in the bench
// scene, split into the runs a builder can be held to — a straight run at a constant offset from one
// road, or a circular arc with a centre and a radius.
//
// Split from BandSplineFitProbe.cs so no one file carries the whole job.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Compares the four ring corners and the hand-drawn sidewalk reference splines.</summary>
    public static partial class BandSplineFitProbe
    {
        /// <summary>
        ///     Every SplineContainer in the scene, with each spline split into the runs a builder can be held
        ///     to: a straight run has a constant offset from one road, an arc has a centre and a radius.
        /// </summary>
        private static void AppendReferenceSplines(StringBuilder sb, UnityEngine.SceneManagement.Scene scene)
        {
            var roads = ResolveRoads(scene);
            sb.AppendLine("=== REFERENCE SPLINES ===");
            sb.AppendLine("  road polylines = " + (roads?.Count ?? 0) + "  (curb = 5.0 from a ring centre)");
            sb.AppendLine();

            foreach (var root in scene.GetRootGameObjects())
                AppendContainers(sb, root.transform, roads);

            sb.AppendLine();
        }

        private static void AppendContainers(StringBuilder sb, Transform transform, IReadOnlyList<RoadPolyline> roads)
        {
            var container = transform.GetComponent<UnityEngine.Splines.SplineContainer>();
            if (container != null)
            {
                sb.AppendLine("--- '" + transform.name + "' at (" + Pad(transform.position.x) + ", " +
                              Pad(transform.position.z) + ")  splines=" + container.Splines.Count);

                for (var s = 0; s < container.Splines.Count; s++)
                {
                    var spline = container.Splines[s];
                    if (spline == null || spline.Count == 0)
                        continue;

                    var world = new List<Vector2>(spline.Count);
                    for (var k = 0; k < spline.Count; k++)
                    {
                        var p = transform.position + (Vector3)spline[k].Position;
                        world.Add(new Vector2(p.x, p.z));
                    }

                    AppendSplineClassification(sb, s, world, roads);
                }

                sb.AppendLine();
            }

            for (var i = 0; i < transform.childCount; i++)
                AppendContainers(sb, transform.GetChild(i), roads);
        }

        private static void AppendSplineClassification(StringBuilder sb, int index, List<Vector2> world,
            IReadOnlyList<RoadPolyline> roads)
        {
            sb.AppendLine("  spline " + index + "  knots=" + world.Count);

            var maxTurnDegrees = 0f;
            for (var i = 0; i < world.Count; i++)
            {
                sb.AppendLine("    [" + i.ToString("D2", CultureInfo.InvariantCulture) + "] (" +
                              Pad(world[i].x) + ", " + Pad(world[i].y) + ")   roadDist " +
                              Pad(NearestRoadDistance(world[i], roads)));

                if (TryTurnDegrees(world, i, out var turn))
                    maxTurnDegrees = Mathf.Max(maxTurnDegrees, Mathf.Abs(turn));
            }

            sb.AppendLine("    max turn between adjacent segments = " + Pad(maxTurnDegrees) +
                          " deg  (a straight trace stays near 0; 90/8 = 11.25 for an 8-segment corner)");

            if (TryFitLongestArc(world, out var arcStart, out var arcEnd, out var centre, out var radius,
                    out var deviation))
            {
                sb.AppendLine("    longest arc   : knots " + arcStart + ".." + arcEnd + "   centre (" +
                              Pad(centre.x) + ", " + Pad(centre.y) + ")   radius " + Pad(radius) +
                              "   maxDev " + Pad(deviation));
                sb.AppendLine("    implied road offset = " + Pad(RingCornerRadius) + " - R = " +
                              Pad(RingCornerRadius - radius) + "   (5.0 = curb, 0.0 = road centre)");
            }
            else
            {
                sb.AppendLine("    longest arc   : none (this trace is straight)");
            }

            var sum = 0f;
            var min = float.MaxValue;
            var max = 0f;
            for (var i = 0; i < world.Count; i++)
            {
                var d = NearestRoadDistance(world[i], roads);
                sum += d;
                min = Mathf.Min(min, d);
                max = Mathf.Max(max, d);
            }

            sb.AppendLine("    road distance : min " + Pad(min) + "  mean " + Pad(sum / world.Count) +
                          "  max " + Pad(max));
        }

        private static bool TryTurnDegrees(List<Vector2> world, int index, out float turn)
        {
            turn = 0f;
            if (index <= 0 || index >= world.Count - 1)
                return false;

            var incoming = world[index] - world[index - 1];
            var outgoing = world[index + 1] - world[index];
            if (incoming.sqrMagnitude < 0.0001f || outgoing.sqrMagnitude < 0.0001f)
                return false;

            turn = Vector2.SignedAngle(incoming, outgoing);
            return true;
        }

        /// <summary>
        ///     Longest contiguous run whose points sit on one circle. A corner trace built the way the builder
        ///     builds it (straight lead, arc, straight lead) puts its arc here, and the radius then says which
        ///     line the trace is following.
        /// </summary>
        private static bool TryFitLongestArc(List<Vector2> world, out int bestStart, out int bestEnd,
            out Vector2 bestCentre, out float bestRadius, out float bestDeviation)
        {
            bestStart = -1;
            bestEnd = -1;
            bestCentre = Vector2.zero;
            bestRadius = 0f;
            bestDeviation = 0f;
            var bestCount = 0;

            for (var start = 0; start < world.Count - 2; start++)
            {
                for (var end = start + 2; end < world.Count; end++)
                {
                    var count = end - start + 1;
                    if (count <= bestCount)
                        continue;

                    if (!FitCircle(world, start, end, out var centre, out var radius, out var deviation))
                        continue;
                    if (deviation > 0.5f)
                        continue;

                    bestStart = start;
                    bestEnd = end;
                    bestCentre = centre;
                    bestRadius = radius;
                    bestDeviation = deviation;
                    bestCount = count;
                }
            }

            return bestStart >= 0;
        }

        private static bool FitCircle(List<Vector2> points, int start, int end, out Vector2 centre,
            out float radius, out float deviation)
        {
            centre = Vector2.zero;
            radius = 0f;
            deviation = float.MaxValue;

            if (!CircleThrough(points[start], points[(start + end) / 2], points[end], out centre, out radius))
                return false;

            var worst = 0f;
            for (var i = start; i <= end; i++)
                worst = Mathf.Max(worst, Mathf.Abs(Vector2.Distance(points[i], centre) - radius));

            deviation = worst;
            return true;
        }

        private static bool CircleThrough(Vector2 p1, Vector2 p2, Vector2 p3, out Vector2 centre, out float radius)
        {
            centre = Vector2.zero;
            radius = 0f;

            double ax = p1.x, ay = p1.y, bx = p2.x, by = p2.y, cx = p3.x, cy = p3.y;
            var d = 2d * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
            if (System.Math.Abs(d) < 1e-9)
                return false;

            var ux = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay) +
                      (cx * cx + cy * cy) * (ay - by)) / d;
            var uy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx) +
                      (cx * cx + cy * cy) * (bx - ax)) / d;

            centre = new Vector2((float)ux, (float)uy);
            radius = Vector2.Distance(p1, centre);
            return radius > 0.01f && radius < 5000f;
        }
    }
}
#endif
