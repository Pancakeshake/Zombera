#if UNITY_EDITOR
// UmaFitAcceptance.Coverage.cs
// The coverage metric: does the garment actually put cloth OVER the body, or is there a hole in it?
//
// A hole is not a shading artefact and not a colour: it is body surface with nothing in front of it. So the test walks
// the BODY's own vertices and asks, for each one, whether cloth stands over it. Two details decide whether the answer
// means anything:
//
// 1. THE CLOTH IS QUERIED AS TRIANGLES, NOT AS VERTICES. The first version of this test compared body points against
//    the nearest cloth VERTEX inside a 15 mm cylinder. Measured on the real garment: 469 of 2327 body points "covered",
//    which is a property of the sampling, not of the shirt - the cloth's median edge is 20.5 mm, so cloth vertices are
//    further apart than the cylinder is wide and most points fall between them. Nearest-point-on-a-TRIANGLE has no
//    spacing assumption at all, which is why it is what this uses.
//
// 2. THE DOMAIN EXCLUDES RIMS. A short-sleeve shirt's hem, collar and cuffs are openings by design, and the body
//    underneath them is legitimately uncovered - along with everything below the hem, which sits inside the garment's
//    bounding box. Judged naively those read as a 150 mm "hole" at the waist. So a body point whose nearest cloth is a
//    rim position is at an opening, not under a hole, and is not counted. Rims are found from the mesh itself: an edge
//    used by exactly one triangle, over welded positions.
//
// What is left is the failure this metric is for: body surface in the middle of the garment with no cloth in front of
// it. For such a point, the distance to the nearest cloth is the radius of the opening it sits in - reported as "widest
// opening" in millimetres, which is the number to watch when working on the armhole.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaFitAcceptance
    {
        /// <summary>How far from a rim position a cloth point still counts as being AT the rim.</summary>
        private const float RimInfluenceMetres = 0.02f;

        private static void CoveragePass(
            Vector3[] garmentVertices, int[] garmentTriangles, UmaBodyReference body, UmaBodySurfaceQuery bodyQuery,
            Limits limits, Result result)
        {
            if (garmentTriangles == null || garmentTriangles.Length < 3 || body.Vertices.Length == 0) return;

            var cloth = UmaBodySurfaceQuery.Build(garmentVertices, garmentTriangles, PositionsBounds(garmentVertices));
            if (cloth == null) return;

            var rim = RimPositions(garmentVertices, garmentTriangles);
            result.RimPositions = rim.Length;

            // The garment's own bounds, widened by the stand-off a garment can plausibly have. A body point outside this
            // has no cloth near it, so it is outside the domain and must not be queried at all: the first version asked
            // the cloth query about EVERY body vertex, including the feet and the head which sit a metre away - the
            // expensive far path of the grid walk, repeated thousands of times.
            var domain = Grow(PositionsBounds(garmentVertices), limits.CoverageReachMetres);

            for (var b = 0; b < body.Vertices.Length; b++)
            {
                var point = body.Vertices[b];
                if (!domain.Contains(point)) continue;

                if (!bodyQuery.TryClosest(point, out var skin)) continue;
                if (skin.Normal.sqrMagnitude < 1e-8f) continue;

                if (!cloth.TryClosest(point, out var fabric)) continue;

                // DOMAIN = within the stand-off a garment can plausibly have. Measured with a wider domain (150 mm):
                // 387 of 435 "uncovered" points were body surface 80-150 mm from any cloth - the abdomen under the
                // hem and the neck above the collar - which is not a hole, it is the edge of the garment.
                if (fabric.Distance > limits.CoverageReachMetres) continue; // outside the garment's domain

                if (NearRim(rim, fabric.Point))
                {
                    result.RimSamples++;
                    continue;
                }

                result.CoverageSamples++;

                // Covered means: cloth standing on the outward side of the body point and facing the way the body does.
                // A collar that curls over, or cloth that has sunk inside the body, fails one of the two rather than
                // counting as coverage.
                var outward = Vector3.Dot(fabric.Point - point, skin.Normal);
                var facing = Vector3.Dot(fabric.Normal, skin.Normal);

                if (outward <= 0.002f)
                {
                    result.RejectedBehind++;
                }
                else if (facing <= 0.2f)
                {
                    result.RejectedFacing++;
                }
                else
                {
                    result.CoveredSamples++;
                    continue;
                }

                result.UncoveredSamples++;
                if (fabric.Distance > result.WorstUncoveredGapMetres)
                {
                    result.WorstUncoveredGapMetres = fabric.Distance;
                    result.WorstUncoveredPoint = point;
                }

                if (fabric.Distance > limits.CoverageGapMetres) result.UncoveredBeyondGap++;

                result.UncoveredBoundsMin = Vector3.Min(result.UncoveredBoundsMin, point);
                result.UncoveredBoundsMax = Vector3.Max(result.UncoveredBoundsMax, point);
            }
        }

        private static bool NearRim(Vector3[] rim, Vector3 point)
        {
            var squared = RimInfluenceMetres * RimInfluenceMetres;
            for (var i = 0; i < rim.Length; i++)
                if ((rim[i] - point).sqrMagnitude <= squared)
                    return true;
            return false;
        }

        /// <summary>
        ///     Positions on an open boundary: an edge used by exactly one triangle. Computed over WELDED positions
        ///     because the garment is split per UV corner - on raw indices every edge would look open.
        /// </summary>
        private static Vector3[] RimPositions(Vector3[] vertices, int[] triangles)
        {
            var groups = UmaPositionGroups.Build(
                vertices, UmaPositionGroups.DefaultToleranceMetres, out var groupCount, out _);
            if (groupCount <= 0) return System.Array.Empty<Vector3>();

            var edges = new Dictionary<long, int>(triangles.Length);

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                CountEdge(edges, groups, triangles[t], triangles[t + 1]);
                CountEdge(edges, groups, triangles[t + 1], triangles[t + 2]);
                CountEdge(edges, groups, triangles[t + 2], triangles[t]);
            }

            var rim = new bool[groupCount];
            foreach (var pair in edges)
                if (pair.Value == 1) MarkEdge(rim, pair.Key);

            var first = new Vector3[groupCount];
            var seen = new bool[groupCount];
            for (var v = 0; v < vertices.Length; v++)
            {
                var group = groups[v];
                if (group < 0 || group >= groupCount || seen[group]) continue;
                seen[group] = true;
                first[group] = vertices[v];
            }

            var positions = new List<Vector3>(groupCount);
            for (var g = 0; g < groupCount; g++)
                if (rim[g] && seen[g])
                    positions.Add(first[g]);

            return positions.ToArray();
        }

        private static void CountEdge(Dictionary<long, int> edges, int[] groups, int from, int to)
        {
            var a = groups[from];
            var b = groups[to];
            if (a == b || a < 0 || b < 0) return; // a welded crease, not a boundary

            var key = a < b ? EdgeKey(a, b) : EdgeKey(b, a);
            edges.TryGetValue(key, out var count);
            edges[key] = count + 1;
        }

        private static void MarkEdge(bool[] rim, long key)
        {
            var a = (int)(key >> 32);
            var b = (int)(key & 0xFFFFFFFF);
            if (a >= 0 && a < rim.Length) rim[a] = true;
            if (b >= 0 && b < rim.Length) rim[b] = true;
        }

        private static long EdgeKey(int low, int high) => ((long)low << 32) | (uint)high;

        private static Bounds PositionsBounds(Vector3[] positions)
        {
            var bounds = new Bounds(positions[0], Vector3.zero);
            for (var i = 1; i < positions.Length; i++) bounds.Encapsulate(positions[i]);
            return bounds;
        }

        private static Bounds Grow(Bounds bounds, float metres) =>
            new Bounds(bounds.center, bounds.size + Vector3.one * (2f * metres));
    }
}
#endif
