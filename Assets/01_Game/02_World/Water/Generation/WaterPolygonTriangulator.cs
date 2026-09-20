using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Ear-clipping triangulation of a simple polygon in the XZ plane.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Written rather than taken from a package because the project has no triangulation dependency and adding one
    ///     for a few hundred lake outlines is not worth the supply-chain cost. The input is a lake shoreline from
    ///     <c>LakeRecord.OutlineXZ</c>, which the hydrology solver already guarantees is a single simple ring - no
    ///     holes, no self-intersection - so the full general case (holes, self-intersection repair) is not needed.
    ///     </para>
    ///     <para>
    ///     CONCAVITY IS THE POINT. A lake outline is not convex: it follows the terrain's own waterline, which produces
    ///     inlets, bays and pinched necks. A fan triangulation would fill every concave bay with water that is not
    ///     there and would leave the bed exposed elsewhere, so the algorithm has to cope with reflex vertices - which
    ///     is exactly what <c>WaterLakeTriangulationTests</c> pins with an L-shaped and a bay-indented outline.
    ///     </para>
    ///     <para>
    ///     The output is a triangle index list into the INPUT ring. Callers that want independent vertices with
    ///     per-triangle UVs should expand it themselves; the compact form is what the topology tests assert against.
    ///     </para>
    /// </remarks>
    public static class WaterPolygonTriangulator
    {
        /// <summary>
        ///     Smallest enclosed area, in square metres, a polygon may have and still be triangulated.
        /// </summary>
        /// <remarks>
        ///     One thousandth of a square metre: far below any real lake or puddle, and comfortably above the floating-point
        ///     noise a nearly-collinear raster-derived shoreline can carry. Its job is to turn "this ring is a line" into a
        ///     refusal rather than a mesh of zero-area triangles.
        /// </remarks>
        public const float MinPolygonAreaSquareMeters = 0.001f;

        /// <summary>
        ///     Triangulates <paramref name="polygonXZ"/>. Returns false (and an empty list) when the ring is
        ///     degenerate - fewer than three points, zero area, or so malformed that clipping exhausts without
        ///     consuming the ring. A false here is a rejected body, never a partial mesh.
        /// </summary>
        /// <param name="polygonXZ">Simple ring in XZ. Winding may be either; it is normalized internally.</param>
        /// <param name="triangles">Indices into <paramref name="polygonXZ"/>, three per triangle.</param>
        public static bool TryTriangulate(IReadOnlyList<Vector2> polygonXZ, List<int> triangles)
        {
            triangles?.Clear();
            if (triangles == null || polygonXZ == null || polygonXZ.Count < 3)
                return false;

            // A ring with no enclosed area - three collinear points, or a zero-width sliver - has a triangulation that is
            // itself degenerate. Rejecting it here means the builders never emit zero-area water, and it is the reason
            // TryTriangulate cannot "succeed" on a line.
            if (Mathf.Abs(SignedArea(polygonXZ)) < MinPolygonAreaSquareMeters)
                return false;

            var count = polygonXZ.Count;
            var indices = new List<int>(count);
            for (var i = 0; i < count; i++)
                indices.Add(i);

            // Ear clipping assumes counter-clockwise winding for its convexity test, so flip the index order when the
            // authored ring runs clockwise. Doing this on the index list rather than on the source array means the
            // caller's array is never mutated.
            if (SignedArea(polygonXZ, indices) < 0f)
                indices.Reverse();

            var guard = count * count;
            var clipped = 0;
            while (indices.Count > 3 && guard-- > 0)
            {
                if (!TryClipOneEar(polygonXZ, indices, triangles))
                    break;
                clipped++;
            }

            if (indices.Count != 3)
                return false;

            triangles.Add(indices[0]);
            triangles.Add(indices[1]);
            triangles.Add(indices[2]);
            return triangles.Count >= 3 && clipped + 1 == count - 2;
        }

        /// <summary>
        ///     Finds and removes the first clippable ear, appending its triangle. Returns false when no vertex of the
        ///     current ring is an ear, which means the ring is not simple (self-intersecting or collinear beyond
        ///     recovery) and the caller must abandon the body rather than emit a wrong mesh.
        /// </summary>
        private static bool TryClipOneEar(IReadOnlyList<Vector2> polygon, List<int> indices, List<int> triangles)
        {
            var n = indices.Count;
            for (var i = 0; i < n; i++)
            {
                var prev = indices[(i - 1 + n) % n];
                var curr = indices[i];
                var next = indices[(i + 1) % n];
                if (!IsConvex(polygon[prev], polygon[curr], polygon[next]))
                    continue;
                if (AnyPointInside(polygon, indices, prev, curr, next))
                    continue;

                triangles.Add(prev);
                triangles.Add(curr);
                triangles.Add(next);
                indices.RemoveAt(i);
                return true;
            }

            return false;
        }

        /// <summary>True when the turn at <paramref name="b"/> is a left turn, i.e. a convex vertex of a CCW ring.</summary>
        private static bool IsConvex(Vector2 a, Vector2 b, Vector2 c) =>
            Cross(b - a, c - b) > 0f;

        /// <summary>
        ///     True when any other ring vertex lies strictly inside the candidate ear. Reflex vertices sitting exactly
        ///     on an ear edge are tolerated (a strict test), because the hydrology outline can contain collinear
        ///     runs along a straight shoreline and rejecting those ears stalls the clip on a valid polygon.
        /// </summary>
        private static bool AnyPointInside(IReadOnlyList<Vector2> polygon, List<int> indices, int a, int b, int c)
        {
            var pa = polygon[a];
            var pb = polygon[b];
            var pc = polygon[c];
            for (var j = 0; j < indices.Count; j++)
            {
                var index = indices[j];
                if (index == a || index == b || index == c)
                    continue;
                if (PointInTriangle(polygon[index], pa, pb, pc))
                    return true;
            }

            return false;
        }

        private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            var d1 = Cross(p - a, b - a);
            var d2 = Cross(p - b, c - b);
            var d3 = Cross(p - c, a - c);
            var hasNegative = d1 < 0f || d2 < 0f || d3 < 0f;
            var hasPositive = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(hasNegative && hasPositive);
        }

        /// <summary>Twice the signed area of the ring as ordered by <paramref name="indices"/>.</summary>
        private static float SignedArea(IReadOnlyList<Vector2> polygon, List<int> indices)
        {
            var area = 0f;
            for (var i = 0; i < indices.Count; i++)
            {
                var p = polygon[indices[i]];
                var q = polygon[indices[(i + 1) % indices.Count]];
                area += p.x * q.y - q.x * p.y;
            }

            return area * 0.5f;
        }

        private static float Cross(Vector2 lhs, Vector2 rhs) => lhs.x * rhs.y - lhs.y * rhs.x;

        /// <summary>
        ///     Point-in-polygon by crossing number, for the volume registry's lake containment test. Handles concave
        ///     rings, which is why the ray is cast along +X and every crossing counted rather than using a
        ///     bounding-box or convex-hull shortcut.
        /// </summary>
        public static bool ContainsPoint(IReadOnlyList<Vector2> polygonXZ, Vector2 point)
        {
            if (polygonXZ == null || polygonXZ.Count < 3)
                return false;

            // A point exactly ON the shoreline counts as water. The crossing-number test below is exact, so a point on an
            // edge can land either side of it depending on which way the ray leaves - which would make a player standing
            // on the shoreline flicker between wet and dry. Testing the boundary explicitly first makes the edge case a
            // decision rather than a coincidence.
            if (IsOnBoundary(polygonXZ, point, BoundaryEpsilonMeters))
                return true;

            var inside = false;
            for (int i = 0, j = polygonXZ.Count - 1; i < polygonXZ.Count; j = i++)
            {
                var pi = polygonXZ[i];
                var pj = polygonXZ[j];
                // Half-open comparison on Y so a ray through a shared vertex counts once, not twice.
                if (pi.y > point.y == pj.y > point.y)
                    continue;

                var t = (point.y - pi.y) / (pj.y - pi.y);
                if (point.x < pi.x + t * (pj.x - pi.x))
                    inside = !inside;
            }

            return inside;
        }

        /// <summary>Distance from the shoreline, in metres, at which a query counts as on the boundary.</summary>
        /// <remarks>
        ///     A millimetre: far below any shoreline feature the raster can express, and far below the precision a
        ///     gameplay query cares about, while comfortably above the arithmetic error of the crossing test.
        /// </remarks>
        public const float BoundaryEpsilonMeters = 0.001f;

        /// <summary>True when <paramref name="point"/> lies on any edge of the ring, within <paramref name="epsilon"/>.</summary>
        private static bool IsOnBoundary(IReadOnlyList<Vector2> polygonXZ, Vector2 point, float epsilon)
        {
            var epsilonSq = epsilon * epsilon;
            for (int i = 0, j = polygonXZ.Count - 1; i < polygonXZ.Count; j = i++)
            {
                if (DistanceToSegmentSquared(point, polygonXZ[j], polygonXZ[i]) <= epsilonSq)
                    return true;
            }

            return false;
        }

        /// <summary>Squared distance from a point to a closed segment, so the boundary test needs no square root.</summary>
        private static float DistanceToSegmentSquared(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq < 1e-9f)
                return (point - a).sqrMagnitude;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return (point - (a + t * ab)).sqrMagnitude;
        }

        /// <summary>Signed area of a ring in XZ; negative means clockwise.</summary>
        public static float SignedArea(IReadOnlyList<Vector2> polygonXZ)
        {
            if (polygonXZ == null || polygonXZ.Count < 3)
                return 0f;

            var area = 0f;
            for (var i = 0; i < polygonXZ.Count; i++)
            {
                var p = polygonXZ[i];
                var q = polygonXZ[(i + 1) % polygonXZ.Count];
                area += p.x * q.y - q.x * p.y;
            }

            return area * 0.5f;
        }

        /// <summary>
        ///     Removes consecutive duplicate and collinear points, which is what makes a raster-derived shoreline
        ///     clip cleanly. Returns the count removed.
        /// </summary>
        public static int RemoveDegeneratePoints(List<Vector2> polygonXZ, float epsilonMeters = 0.01f)
        {
            if (polygonXZ == null || polygonXZ.Count < 3)
                return 0;

            var epsilonSq = epsilonMeters * epsilonMeters;
            var removed = 0;
            for (var i = polygonXZ.Count - 1; i >= 0 && polygonXZ.Count > 3; i--)
            {
                var next = polygonXZ[(i + 1) % polygonXZ.Count];
                if ((polygonXZ[i] - next).sqrMagnitude > epsilonSq)
                    continue;
                polygonXZ.RemoveAt(i);
                removed++;
            }

            return removed;
        }
    }
}
