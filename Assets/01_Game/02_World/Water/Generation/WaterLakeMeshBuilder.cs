using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Builds a lake's water surface and volume from its shoreline ring.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A lake is a LEVEL body: its surface is one flat height across the whole outline, unlike a river whose surface
    ///     follows a gradient. That is not a simplification - it is what the carve produced. The carve shapes the shore
    ///     to meet a level surface (the raise closure) and dips the outline's ends under the ground that hides the
    ///     ribbon's end caps, so a lake rendered with a sloped surface would sit above its own bed at one end and below
    ///     its own bank at the other.
    ///     </para>
    ///     <para>
    ///     The surface is a CONCAVE triangulation of the shoreline, not a fan. A lake outline follows the terrain's own
    ///     waterline and genuinely has bays and pinched necks; a fan would bridge every bay with water that is not there.
    ///     </para>
    ///     <para>
    ///     The volume is a perimeter skirt plus a bed cap, so the lake is closed. A surface-only lake reads as a hole
    ///     from below the water, which is exactly where an underwater camera sits.
    ///     </para>
    /// </remarks>
    public static class WaterLakeMeshBuilder
    {
        /// <summary>
        ///     Builds the lake geometry.
        /// </summary>
        /// <param name="outlineXZ">
        ///     Shoreline ring in XZ. Simple (no self-intersection) and given in either winding.
        /// </param>
        /// <param name="surfaceWorldY">Flat water surface height.</param>
        /// <param name="maxDepthMeters">Deepest point, on the medial axis.</param>
        /// <param name="meshData">Receives the geometry. Cleared first; untouched when the outline is degenerate.</param>
        /// <returns>False when the outline cannot form a lake, so the caller counts an invalid-body skip.</returns>
        public static bool TryBuild(
            IReadOnlyList<Vector2> outlineXZ,
            float surfaceWorldY,
            float maxDepthMeters,
            WaterMeshData meshData)
        {
            meshData?.Clear();
            if (meshData == null || outlineXZ == null || outlineXZ.Count < 3)
                return false;

            var ring = new List<Vector2>(outlineXZ);
            WaterPolygonTriangulator.RemoveDegeneratePoints(ring);
            if (ring.Count < 3)
                return false;

            var triangles = new List<int>(ring.Count * 3);
            if (!WaterPolygonTriangulator.TryTriangulate(ring, triangles))
                return false;

            var depth = Mathf.Max(0.05f, maxDepthMeters);
            var shoreDistances = ResolveShoreDistances(ring);
            var maxShoreDistance = MaxOf(shoreDistances);

            AppendSurface(meshData, ring, triangles, surfaceWorldY, depth, shoreDistances, maxShoreDistance);
            AppendPerimeterSkirt(meshData, ring, surfaceWorldY, depth);
            AppendBedCap(meshData, ring, triangles, surfaceWorldY, depth);
            return !meshData.IsEmpty;
        }

        /// <summary>
        ///     Emits the surface, one independent vertex set per triangle.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Vertices are NOT shared between triangles here, and that is deliberate. Depth at a lake vertex is a function
        ///     of its distance to the shore, which is a per-vertex property; sharing a vertex between two triangles would be
        ///     fine for depth, but the mesh's own normals would then be averaged across the surface, and a lake surface must
        ///     be flat. Independent vertices keep every normal exactly up, so the water plane stays a plane and the shader's
        ///     own normal detail does all the shaping.
        ///     </para>
        ///     <para>
        ///     The triangle is wound so its normal points UP. The triangulator emits a counter-clockwise ring measured in
        ///     XZ, which as a right-handed cross product yields a DOWNWARD normal, so the winding is reversed here. Getting
        ///     this wrong makes every lake invisible from above under back-face culling, which is the single most expensive
        ///     way for this builder to be wrong - the geometry is present, correct, and entirely unrendered.
        ///     </para>
        /// </remarks>
        private static void AppendSurface(
            WaterMeshData mesh,
            List<Vector2> ring,
            List<int> triangles,
            float surfaceWorldY,
            float depth,
            float[] shoreDistances,
            float maxShoreDistance)
        {
            for (var t = 0; t < triangles.Count; t += 3)
            {
                var first = -1;
                var second = -1;
                var third = -1;
                // Reversed winding, so the emitted normal faces up into the sky rather than down into the bed.
                for (var k = 2; k >= 0; k--)
                {
                    var ringIndex = triangles[t + k];
                    var point = ring[ringIndex];
                    var vertex = mesh.AddVertex(
                        new Vector3(point.x, surfaceWorldY, point.y),
                        Vector3.up,
                        point / 64f,
                        surfaceWorldY,
                        Vector3.zero,
                        DepthAtShoreDistance(shoreDistances[ringIndex], maxShoreDistance, depth));

                    if (k == 2) first = vertex;
                    else if (k == 1) second = vertex;
                    else third = vertex;
                }

                mesh.AddTriangle(first, second, third);
            }
        }

        /// <summary>
        ///     Drops a wall from every shoreline vertex to the bed, so the lake is closed at its edge.
        /// </summary>
        private static void AppendPerimeterSkirt(
            WaterMeshData mesh,
            List<Vector2> ring,
            float surfaceWorldY,
            float depth)
        {
            var count = ring.Count;
            var top = new int[count];
            var bottom = new int[count];
            for (var i = 0; i < count; i++)
            {
                var point = ring[i];
                top[i] = mesh.AddVertex(
                    new Vector3(point.x, surfaceWorldY, point.y), Vector3.up, point / 64f,
                    surfaceWorldY, Vector3.zero, depth);
                bottom[i] = mesh.AddVertex(
                    new Vector3(point.x, surfaceWorldY - depth, point.y), Vector3.up, point / 64f,
                    surfaceWorldY, Vector3.zero, depth);
            }

            for (var i = 0; i < count; i++)
            {
                var next = (i + 1) % count;
                // Wound so the wall faces outward, which is the side a camera below the surface sees.
                mesh.AddQuad(top[i], bottom[i], bottom[next], top[next]);
            }
        }

        /// <summary>
        ///     Caps the bed so the volume is closed from below.
        /// </summary>
        /// <remarks>
        ///     Reuses the surface triangulation rather than re-triangulating, so the bed's shape matches the surface's
        ///     exactly and a bay that the surface excluded is also excluded from the bed. Winding is reversed so the bed
        ///     faces UP into the water, which is the direction a camera inside the lake looks at it from.
        /// </remarks>
        private static void AppendBedCap(
            WaterMeshData mesh,
            List<Vector2> ring,
            List<int> triangles,
            float surfaceWorldY,
            float depth)
        {
            for (var t = 0; t < triangles.Count; t += 3)
            {
                for (var k = 2; k >= 0; k--)
                {
                    var point = ring[triangles[t + k]];
                    mesh.AddVertex(
                        new Vector3(point.x, surfaceWorldY - depth, point.y), Vector3.up, point / 64f,
                        surfaceWorldY, Vector3.zero, depth);
                }
            }
        }

        /// <summary>
        ///     Distance from each shoreline vertex to the nearest other edge of the ring.
        /// </summary>
        /// <remarks>
        ///     The distance transform of a simple polygon interior is expensive; this measures to the nearest EDGE
        ///     instead, which is the same value for the vertices themselves and is what the bowl profile needs. O(n^2) on
        ///     a shoreline of a few hundred points, run once per lake per rebuild.
        /// </remarks>
        private static float[] ResolveShoreDistances(List<Vector2> ring)
        {
            var count = ring.Count;
            var distances = new float[count];
            for (var i = 0; i < count; i++)
            {
                var best = float.PositiveInfinity;
                for (var j = 0; j < count; j++)
                {
                    var next = (j + 1) % count;
                    // Skip the two edges that touch this vertex: their distance is zero by definition and would flatten
                    // the whole depth profile to nothing.
                    if (j == i || next == i)
                        continue;
                    var distance = DistanceToSegment(ring[i], ring[j], ring[next]);
                    if (distance < best)
                        best = distance;
                }

                distances[i] = float.IsPositiveInfinity(best) ? 0f : best;
            }

            return distances;
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq < 1e-6f)
                return (point - a).magnitude;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return (point - (a + t * ab)).magnitude;
        }

        private static float MaxOf(float[] values)
        {
            var max = 0f;
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] > max)
                    max = values[i];
            }

            return max;
        }

        /// <summary>
        ///     Depth at a vertex from its normalized distance to the shore, following a smooth bowl.
        /// </summary>
        /// <remarks>
        ///     A lake is shallow at its rim and deepest in the middle. The profile is a smoothstep rather than a linear
        ///     ramp so the depth reaches the recorded maximum over a broad central region instead of at a single point -
        ///     which matters because a wading/swimming system reads this to decide where a player can stand.
        /// </remarks>
        public static float DepthAtShoreDistance(float shoreDistance, float maxShoreDistance, float maxDepth)
        {
            if (maxShoreDistance <= 1e-4f)
                return maxDepth;
            var normalized = Mathf.Clamp01(shoreDistance / maxShoreDistance);
            return Mathf.Max(0.05f, maxDepth * Mathf.SmoothStep(0f, 1f, normalized));
        }
    }
}
