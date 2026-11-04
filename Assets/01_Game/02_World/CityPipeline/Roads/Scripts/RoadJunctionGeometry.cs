using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     The paved polygon at a road junction, and how far each arm is trimmed back to meet it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHAT WAS ALREADY HERE. Junction DETECTION is not this class's job and was not written here:
    ///         <see cref="JunctionRegistry.Detect"/> clusters road endpoints, deduplicates directions,
    ///         classifies Corner/T/X, appends mid-span axis-aligned crossings, and resolves each junction's
    ///         road width. <see cref="JunctionApproachUtility.TryGetApproaches"/> turns one of those records
    ///         into arm directions and half-widths, and the street-sign and traffic-light placers already
    ///         consume both. Only the polygon and the trim were missing, so only those live here.
    ///     </para>
    ///     <para>
    ///         WHY CUT RATHER THAN OVERLAY. Roads are swept from whole polylines, so where two cross they are
    ///         laid on top of each other. Measured on the built world: two crossing strips differed in Y by
    ///         0.0000 m - exactly coplanar - so they z-fight, and each one's painted centre line runs
    ///         straight through the intersection. A patch drawn over the top would be a THIRD coplanar
    ///         surface hiding a fight that is still there, and it would need a lift to avoid joining it,
    ///         which is a visible step at every junction. Trimming the arms and filling the hole removes the
    ///         overlap instead of covering it, and the markings stop at the trim line by construction.
    ///     </para>
    ///     <para>
    ///         WHY A CONVEX HULL AND NOT EDGE-LINE INTERSECTIONS. The textbook construction - intersect arm
    ///         i's edge line with arm i+1's - degenerates on a T junction, where the through road's two arms
    ///         are collinear and their shared "corner" is at infinity. The hull of the arm corridors has no
    ///         such case: it exists for every arm count and angle, and it fills the corner notches between
    ///         arms, which is where a real junction is paved anyway.
    ///     </para>
    /// </remarks>
    public static class RoadJunctionGeometry
    {
        /// <summary>Fewer arms than this is a bend or a dead end, not a junction.</summary>
        public const int MinimumArms = 3;

        /// <summary>Corners closer together than this are merged, so a hull cannot gain slivers.</summary>
        private const float WeldMeters = 0.05f;

        /// <summary>
        ///     The widest arm's half-width - how far each corridor is taken out before hulling. A corridor is
        ///     a half-infinite slab and a hull needs bounded points; sizing the reach to the widest arm makes
        ///     a junction about as large as the widest road meeting it.
        /// </summary>
        public static float ResolveReach(IReadOnlyList<JunctionApproach> approaches)
        {
            var reach = 0f;
            if (approaches == null)
                return reach;

            for (var i = 0; i < approaches.Count; i++)
                reach = Mathf.Max(reach, approaches[i].RoadHalfWidth);

            return reach;
        }

        /// <summary>
        ///     The junction polygon: the convex hull of every arm's corridor corners. Null when there are too
        ///     few arms to be a junction, or the arms produce no area.
        /// </summary>
        public static List<Vector2> TryBuildPolygon(Vector2 centre, IReadOnlyList<JunctionApproach> approaches)
        {
            if (approaches == null || approaches.Count < MinimumArms)
                return null;

            var reach = ResolveReach(approaches);
            if (reach <= 0f)
                return null;

            var points = new List<Vector2>(approaches.Count * 2);
            for (var i = 0; i < approaches.Count; i++)
            {
                var approach = approaches[i];
                // ApproachDir points INTO the junction, so a corridor built from it lands on the far
                // side of the junction from its arm. Records that ask for ReachAlongOutward (the
                // weld-bend fill) need the corridor on the arm's own side instead, which is what puts
                // both corners of that arm's mouth on the hull. Trim resolution is unaffected: it
                // still measures along -ApproachDir, i.e. out along the arm.
                var direction = approach.ReachAlongOutward ? -approach.ApproachDir : approach.ApproachDir;
                if (direction.sqrMagnitude < 1e-6f)
                    continue;

                direction.Normalize();
                var tip = centre + direction * (approach.ReachMeters > 0.01f ? approach.ReachMeters : reach);
                var normal = new Vector2(-direction.y, direction.x) * approach.RoadHalfWidth;
                AddWeld(points, tip + normal);
                AddWeld(points, tip - normal);
            }

            return points.Count < 3 ? null : ConvexHull(points);
        }

        /// <summary>
        ///     How far along <paramref name="approachIndex"/> the junction reaches. An arm is trimmed back by
        ///     this, so its mesh ends exactly where the junction polygon begins.
        /// </summary>
        /// <remarks>
        ///     This is where the arm's own ray EXITS the polygon, not the polygon's extent along that
        ///     direction. The two differ whenever the extreme point is a corner off the arm's axis: on an
        ///     oblique X the extent along +x is 6.41 m, attained at the corner (6.4, 3.0), while the ray at
        ///     y = 0 leaves the hull at 5.88 m. Trimming by the extent left the arm end 0.52 m outside its
        ///     own junction and opened a gap; measured, and the reason this is a ray cast.
        /// </remarks>
        public static float ResolveTrimDistance(
            Vector2 centre,
            IReadOnlyList<JunctionApproach> approaches,
            int approachIndex,
            IReadOnlyList<Vector2> polygon)
        {
            if (approaches == null || polygon == null || polygon.Count < 3 ||
                approachIndex < 0 || approachIndex >= approaches.Count)
                return 0f;

            var direction = approaches[approachIndex].ApproachDir;
            if (direction.sqrMagnitude < 1e-6f)
                return 0f;

            direction.Normalize();
            var exit = RayExitDistance(centre, direction, polygon);

            // A ray that crossed nothing means the endpoint is already outside the polygon - the arm
            // needs no cut, and reporting the half-width would cut it for no reason.
            if (exit <= 0f)
                return 0f;

            // NO FLOOR HERE, and this is a correction. The previous code returned
            // Mathf.Max(exit, halfWidth) with a comment claiming it stopped the trim "leaving the arm
            // overlapping the junction". It did the OPPOSITE. exit is the distance from the arm's
            // endpoint to the FIRST polygon crossing, so when exit < halfWidth the polygon edge is
            // nearer than the arm is wide; the floor then clamped the cut DOWN to halfWidth, which is
            // SHORTER than the distance to the boundary, and the arm end landed INSIDE the polygon.
            // Measured on the real network before this change: T junctions 24 of 40 arm ends inside,
            // worst case 5.0000 m - exactly halfWidth, which is the floor's signature. X junctions
            // measured 0 of 64, i.e. the floor only ever fired on skewed junctions.
            //
            // upperBound keeps the failure mode safe: if the ray over-reports, the arm is left
            // untouched (which is the pre-existing behaviour) rather than trimmed to nothing.
            var upperBound = Mathf.Max(approaches[approachIndex].RoadHalfWidth * 4f, 1f);
            return Mathf.Min(exit, upperBound);
        }

        /// <summary>
        ///     How far a joined highway terminal is cut back to the junction's paved outline. The terminal
        ///     can already sit INSIDE the mouth (the A2 join is 2 m from an X), so the normal arm formula -
        ///     which measures from the junction centre - would over-cut it by that offset. This measures
        ///     from the terminal itself, back along the highway, to the outline.
        /// </summary>
        public static float ResolveTerminalTrimDistance(
            Vector2 endpoint,
            Vector2 outward,
            IReadOnlyList<Vector2> polygon)
        {
            if (polygon == null || polygon.Count < 3 || outward.sqrMagnitude < 1e-6f)
                return 0f;
            if (!PointInPolygon(endpoint, polygon))
                return 0f;                                     // outside the mouth: no overlap to remove

            outward.Normalize();
            var exit = RayExitDistance(endpoint, outward, polygon);
            return exit <= 0f ? 0f : exit;
        }

        /// <summary>Distance from <paramref name="origin"/> to where the ray leaves a convex polygon.</summary>
        private static float RayExitDistance(Vector2 origin, Vector2 direction, IReadOnlyList<Vector2> polygon)
        {
            var nearest = float.MaxValue;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                var edge = b - a;
                var denominator = direction.x * edge.y - direction.y * edge.x;
                if (Mathf.Abs(denominator) < 1e-6f)
                    continue;                                  // parallel: no crossing to find

                var w = a - origin;
                var t = (w.x * edge.y - w.y * edge.x) / denominator;
                if (t < 0f)
                    continue;                                  // behind the ray

                var u = (w.x * direction.y - w.y * direction.x) / denominator;
                if (u < 0f || u > 1f)
                    continue;                                  // beyond the segment

                nearest = Mathf.Min(nearest, t);
            }

            return nearest == float.MaxValue ? 0f : nearest;
        }

        /// <summary>Andrew's monotone chain. Counter-clockwise, collinear points dropped.</summary>
        private static List<Vector2> ConvexHull(List<Vector2> points)
        {
            points.Sort((a, b) => a.x == b.x ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));

            var hull = new List<Vector2>(points.Count * 2);
            for (var pass = 0; pass < 2; pass++)
            {
                var start = hull.Count;
                for (var i = 0; i < points.Count; i++)
                {
                    var p = pass == 0 ? points[i] : points[points.Count - 1 - i];
                    while (hull.Count >= start + 2 &&
                           Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0f)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(p);
                }

                // The last point of a pass is the first of the next, so drop the duplicate.
                hull.RemoveAt(hull.Count - 1);
            }

            return hull.Count >= 3 ? hull : null;
        }

        private static float Cross(Vector2 origin, Vector2 a, Vector2 b) =>
            (a.x - origin.x) * (b.y - origin.y) - (a.y - origin.y) * (b.x - origin.x);

        private static bool PointInPolygon(Vector2 point, IReadOnlyList<Vector2> polygon)
        {
            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }

        private static void AddWeld(List<Vector2> points, Vector2 candidate)
        {
            for (var i = 0; i < points.Count; i++)
                if ((points[i] - candidate).sqrMagnitude < WeldMeters * WeldMeters)
                    return;

            points.Add(candidate);
        }
    }
}
