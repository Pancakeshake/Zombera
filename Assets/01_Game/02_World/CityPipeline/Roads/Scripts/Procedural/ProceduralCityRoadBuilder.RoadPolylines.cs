using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Polyline preparation for a road strip: arc-length trimming, overlap extension, and the cuts that
    ///     stop two crossing roads being swept through each other.
    /// </summary>
    /// <remarks>
    ///     Split out of <c>ProceduralCityRoadBuilder.Asphalt.cs</c>, which had grown past the 500-line limit.
    ///     These all operate on the ORDERED centreline before any edge offsetting is derived from it, which
    ///     is the property that makes a cut safe: everything downstream sees an ordinary road that simply
    ///     stops short, rather than a discontinuity in an already-offset run.
    /// </remarks>
    public static partial class ProceduralCityRoadBuilder
    {        private static List<List<Vector2>> BuildRoadPolylines(
            IReadOnlyList<Vector2> sourcePoints,
            ProceduralCityRoadBuildOptions options,
            float trimStartMeters,
            float trimEndMeters,
            IReadOnlyList<RoadPolyline> roads,
            int roadIndex)
        {
            List<List<Vector2>> built;
            if (options.ClipRect.HasValue)
            {
                built = RoadMeshBuilder.ExtractOverlappingSubPolylines(sourcePoints, options.ClipRect.Value);
                for (var i = 0; i < built.Count; i++)
                    ExtendPolylineEnds(built[i], options.JunctionOverlapMeters);
            }
            else
            {
                var polyline = CopyPolyline(sourcePoints);
                ExtendPolylineEnds(polyline, options.JunctionOverlapMeters);
                built = new List<List<Vector2>> { polyline };
            }

            // The junction trim is applied AFTER the overlap extension so the two do not compound: the
            // extension closes the small first/last-segment gap, and the trim then cuts the arm back to
            // the junction edge. Trimming first would leave the extension poking back into the junction.
            if (trimStartMeters > 0f || trimEndMeters > 0f)
            {
                // The turnaround chord is measured from the source endpoint, before overlap padding.
                if (roads[roadIndex].turnaroundRadiusMeters > 0f && !options.ClipRect.HasValue)
                    trimEndMeters += options.JunctionOverlapMeters;

                for (var i = 0; i < built.Count; i++)
                {
                    var trimmed = TrimPolylineEndsBy(built[i], trimStartMeters, trimEndMeters);
                    if (trimmed != null)
                        built[i] = trimmed;
                }
            }

            // Crossings are cut LAST, on an already-endpoint-trimmed centreline. A road that passes THROUGH
            // a junction has no end to trim - its trim is zero on both sides - so without this both strips
            // sweep straight through each other and land exactly coplanar. Measured at three X junctions:
            // y = 0.1300 m with a spread of 0.0000 m, so the two surfaces cannot be depth-resolved, and each
            // one's painted edge line runs through the crossing. A junction fill cannot hide that because it
            // is coplanar with them too.
            return CutAtCrossings(built, roads, roadIndex, options.JunctionPlan);
        }

        /// <summary>
        ///     Removes the part of each polyline that lies inside a junction it merely passes through.
        /// </summary>
        /// <remarks>
        ///     Endpoint-trimmed arms are unaffected: their junction no longer overlaps them, so the cutter
        ///     finds no crossing and returns the piece unchanged.
        /// </remarks>
        private static List<List<Vector2>> CutAtCrossings(
            List<List<Vector2>> built,
            IReadOnlyList<RoadPolyline> roads,
            int roadIndex,
            RoadJunctionPlan plan)
        {
            if (roads == null || roads.Count < 2)
                return built;

            var fills = plan != null ? plan.Fills : null;
            var result = new List<List<Vector2>>(built.Count);
            for (var i = 0; i < built.Count; i++)
            {
                var pieces = RoadCrossingCutter.SplitAtCrossings(built[i], roads, roadIndex, fills);
                if (pieces.Count == 0)
                {
                    result.Add(built[i]);
                    continue;
                }

                result.AddRange(pieces);
            }

            return result;
        }

        /// <summary>
        ///     Shortens a polyline from each end by an independent distance, keeping its interior
        ///     vertices. Returns null when there is nothing to cut or the cut would consume the line.
        /// </summary>
        /// <remarks>
        ///     Interior points are preserved rather than resampled so the UV1 along-metre channel stays
        ///     continuous with the untrimmed case: only the ends move, so wheel tracks and markings do
        ///     not shift along the road when a junction appears at one end of it.
        /// </remarks>
        private static List<Vector2> TrimPolylineEndsBy(
            List<Vector2> points,
            float trimStartMeters,
            float trimEndMeters)
        {
            if (points == null || points.Count < 2)
                return null;
            if (trimStartMeters <= 0f && trimEndMeters <= 0f)
                return null;

            var total = 0f;
            for (var i = 1; i < points.Count; i++)
                total += Vector2.Distance(points[i - 1], points[i]);

            // Both cuts come out of the same line, so together they must leave something behind.
            if (trimStartMeters + trimEndMeters >= total - 0.05f)
                return null;

            var result = new List<Vector2>(points.Count + 2);
            AppendSampleAtDistance(points, trimStartMeters, result);
            AppendInteriorPoints(points, trimStartMeters, total - trimEndMeters, result);
            AppendSampleAtDistance(points, total - trimEndMeters, result);

            return result.Count >= 2 ? result : null;
        }

        private static void AppendInteriorPoints(
            List<Vector2> points,
            float fromDistance,
            float toDistance,
            List<Vector2> result)
        {
            var travelled = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                travelled += Vector2.Distance(points[i - 1], points[i]);
                if (travelled <= fromDistance + 0.01f || travelled >= toDistance - 0.01f)
                    continue;

                if (result.Count > 0 && (result[^1] - points[i]).sqrMagnitude < 0.0001f)
                    continue;

                result.Add(points[i]);
            }
        }

        private static void AppendSampleAtDistance(
            List<Vector2> points,
            float distance,
            List<Vector2> result)
        {
            var travelled = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var segment = Vector2.Distance(points[i - 1], points[i]);
                if (travelled + segment < distance)
                {
                    travelled += segment;
                    continue;
                }

                var t = segment <= 0.0001f ? 0f : Mathf.Clamp01((distance - travelled) / segment);
                var sample = Vector2.Lerp(points[i - 1], points[i], t);
                if (result.Count == 0 || (result[^1] - sample).sqrMagnitude > 0.0001f)
                    result.Add(sample);
                return;
            }

            // Past the end: fall back to the final vertex.
            if (result.Count == 0 || (result[^1] - points[^1]).sqrMagnitude > 0.0001f)
                result.Add(points[^1]);
        }

        private static void ExtendPolylineEnds(List<Vector2> pts, float pad)
        {
            if (pts == null || pts.Count < 2 || pad <= 0f)
                return;

            var a0 = pts[0];
            var a1 = pts[1];
            var dirA = a0 - a1;
            if (dirA.sqrMagnitude > 0.0001f)
                pts[0] = a0 + dirA.normalized * pad;

            var b0 = pts[^1];
            var b1 = pts[^2];
            var dirB = b0 - b1;
            if (dirB.sqrMagnitude > 0.0001f)
                pts[^1] = b0 + dirB.normalized * pad;
        }    }
}
